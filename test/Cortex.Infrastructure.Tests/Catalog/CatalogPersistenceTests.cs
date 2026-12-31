using System.Net;
using System.Text.Json;
using Cortex.Application;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Cortex.Infrastructure.Catalog;
using Cortex.Infrastructure.Persistence;
using Cortex.Infrastructure.Repositories;
using Cortex.Infrastructure.Tests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Cortex.Infrastructure.Tests.Catalog.Merchants;

namespace Cortex.Infrastructure.Tests.Catalog;

public sealed partial class CatalogPersistenceTests : IAsyncLifetime
{
    private readonly TestPostgres _postgres = new();
    private readonly MerchantHandler _merchant = new();
    private readonly AiHandler _ai = new();
    private RecommendationIndexer Indexer => _scope.ServiceProvider.GetRequiredService<RecommendationIndexer>();
    private CatalogRecommendationService Recommendations => _scope.ServiceProvider.GetRequiredService<CatalogRecommendationService>();
    private readonly TestClock _clock = new();
    private readonly User _owner = User.Create("Owner", "owner@example.test");
    private readonly User _admin = User.Create("Admin", "admin@example.test");
    private readonly User _member = User.Create("Member", "member@example.test");
    private ServiceProvider _provider = null!;
    private AsyncServiceScope _scope;
    private Guid _organization;
    private Guid _other;
    private CortexDbContext Db => _scope.ServiceProvider.GetRequiredService<CortexDbContext>();
    private CatalogIntegrationService Integrations => _scope.ServiceProvider.GetRequiredService<CatalogIntegrationService>();
    private CatalogSyncService Sync => _scope.ServiceProvider.GetRequiredService<CatalogSyncService>();
    private CatalogProductService Products => _scope.ServiceProvider.GetRequiredService<CatalogProductService>();
    private ICatalogRepository Repository => _scope.ServiceProvider.GetRequiredService<ICatalogRepository>();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddApplication();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = _postgres.GetConnectionString(),
            ["Catalog:BatchSize"] = "1",
            ["Catalog:TransientRetries"] = "0",
            ["Catalog:MaxPagesPerRun"] = "4",
            ["Catalog:MaxProductsPerRun"] = "6"
        }).Build());
        services.AddSingleton<ICatalogCredentialProtector>(
            new CatalogCredentialProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
        services.AddHttpClient(nameof(IMerchantCatalogClient)).ConfigurePrimaryHttpMessageHandler(() => _merchant);
        services.AddHttpClient(nameof(RecommendationClient)).ConfigurePrimaryHttpMessageHandler(() => _ai);
        services.AddHttpClient(nameof(Application.Websites.IWebsiteClient)).ConfigurePrimaryHttpMessageHandler(() => _websites);
        _provider = services.BuildServiceProvider(validateScopes: true);
        _scope = _provider.CreateAsyncScope();
        await Db.Database.MigrateAsync();

        var first = Organization.Create("First", "first", _owner.Id);
        var second = Organization.Create("Other", "other", _admin.Id);
        _organization = first.Id;
        _other = second.Id;
        Db.AddRange(_owner, _admin, _member, first, second,
            OrganizationMembership.Create(first.Id, _admin.Id, OrganizationRole.Admin),
            OrganizationMembership.Create(first.Id, _member.Id, OrganizationRole.Member));
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        _merchant.Respond = req => Json(req.RequestUri!.Query.Contains("page=2") ? APage() : APage(AProduct, ASecond));
    }

    public async Task DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private async Task<CatalogIntegrationDto> Connect(CatalogIntegrationRequest request)
    {
        var result = await Integrations.SaveAsync(_owner.Id, _organization, request, true);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }

    private async Task<CatalogSyncRunDto> Run(bool manual = false)
    {
        if (manual) Assert.True((await Sync.TriggerAsync(_admin.Id, _organization)).IsSuccess);
        Assert.True(await Sync.RunNextAsync(default));
        return (await Sync.StatusAsync(_owner.Id, _organization)).Value.Latest!;
    }

    private async Task<CatalogProductDto> Shoes() =>
        Assert.Single((await Products.SearchProductsAsync(_member.Id, _organization, new() { Search = "shoes" })).Value.Items);

    [Fact]
    public async Task PreviewNeedsNoSavedIntegrationAndCredentialsNeverRoundTrip()
    {
        var sample = (await Integrations.TestAsync(_owner.Id, _organization, A)).Value;
        Assert.Contains("products[0].id", sample.FieldPaths);
        _merchant.Respond = _ => Json(APage("{}", AProduct, ASecond, AProduct, ASecond, AProduct));
        var preview = (await Integrations.PreviewAsync(_admin.Id, _organization, A)).Value;
        Assert.Equal(4, preview.Products.Count);
        Assert.Equal("externalId", Assert.Single(preview.Errors).Field);
        Assert.Empty(await Db.CatalogIntegrations.ToArrayAsync());
        var created = await Connect(A);
        Assert.True(created.Authentication.HasCredentials);
        Assert.True(created.Capabilities.LiveVerification);
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(created));
        var saved = (await Repository.FindAsync(_organization, default))!;
        Assert.DoesNotContain(Secret, saved.Configuration);
        Assert.NotNull(saved.EncryptedCredentials);
        Assert.DoesNotContain(Secret, saved.EncryptedCredentials);
        Assert.Equal(ErrorType.Conflict, (await Integrations.SaveAsync(_owner.Id, _organization, A, true)).Error!.Type);

        var unchanged = A with { Authentication = null, Name = "Renamed" };
        Assert.True((await Integrations.SaveAsync(_owner.Id, _organization, unchanged, false)).IsSuccess);
        Assert.Equal(saved.EncryptedCredentials, (await Repository.FindAsync(_organization, default))!.EncryptedCredentials);
        var changed = unchanged with { BaseUrl = "https://another.example" };
        Assert.Equal(ErrorType.Validation, (await Integrations.SaveAsync(_owner.Id, _organization, changed, false)).Error!.Type);
        var replacement = changed with { Authentication = A.Authentication };
        Assert.True((await Integrations.SaveAsync(_owner.Id, _organization, replacement, false)).IsSuccess);
        Assert.NotEqual(saved.EncryptedCredentials, (await Repository.FindAsync(_organization, default))!.EncryptedCredentials);
        var cleared = replacement with { Authentication = new() { Type = CatalogAuthenticationType.None } };
        Assert.True((await Integrations.SaveAsync(_owner.Id, _organization, cleared, false)).IsSuccess);
        Assert.Null((await Repository.FindAsync(_organization, default))!.EncryptedCredentials);
    }

    [Fact]
    public async Task InitialManualAndScheduledRunsPreserveIdentitiesAndDeactivateOnlyAfterCompleteSnapshots()
    {
        await Connect(A);
        var pending = (await Sync.StatusAsync(_owner.Id, _organization)).Value.Latest!;
        Assert.Equal(CatalogSyncStatus.Pending, pending.Status);
        Assert.Equal(CatalogSyncTrigger.Initial, pending.Trigger);
        Assert.Equal(pending.Id, (await Sync.TriggerAsync(_admin.Id, _organization)).Value.Id);
        var first = await Run();
        Assert.Equal(CatalogSyncStatus.Completed, first.Status);
        Assert.Equal(2, first.Imported);
        Assert.Equal(2, _merchant.Requests.Count);
        var shoes = await Shoes();
        Assert.Equal("synced", shoes.Freshness);
        Assert.False(await Sync.RunNextAsync(default));

        _clock.Advance(1);
        var repeated = await Run(true);
        Assert.Equal(CatalogSyncTrigger.Manual, repeated.Trigger);
        Assert.Equal(0, repeated.Imported);
        Assert.Equal(0, repeated.Updated);
        Assert.Equal(2, await Db.CatalogProducts.CountAsync());

        _clock.Advance(31);
        Assert.Equal("stale", (await Shoes()).Freshness);
        _merchant.Respond = _ => Json(APage(AProduct.Replace("120", "95")));
        var scheduled = await Run();
        Assert.Equal(CatalogSyncTrigger.Scheduled, scheduled.Trigger);
        Assert.Equal(1, scheduled.Deactivated);
        Assert.Equal(1, scheduled.Updated);
        Assert.Equal(95m, (await Shoes()).Price);
        Assert.Single(await Db.CatalogProducts.Where(p => p.IsActive).ToListAsync());
        _merchant.Respond = _ => Json(APage(ASecond));
        _clock.Advance(1);
        Assert.Equal(1, (await Run(true)).Deactivated);
        Assert.False(await Db.CatalogProductVariants.AnyAsync(v => v.IsActive));
        Assert.Equal(ErrorType.NotFound, (await Products.GetProductAsync(_owner.Id, _organization, shoes.Id!.Value)).Error!.Type);

        _clock.Advance(1);
        _merchant.Respond = _ => Json(APage(AProduct));
        var reactivated = await Run(true);
        Assert.Equal(0, reactivated.Imported);
        Assert.Equal(1, reactivated.Updated);
        Assert.Equal(shoes.Id, (await Shoes()).Id);
        Assert.Equal(shoes.Variants.Select(v => v.Id), (await Shoes()).Variants.Select(v => v.Id));
        Assert.Equal(2, await Db.CatalogProductVariants.CountAsync());
        var history = (await Sync.HistoryAsync(_admin.Id, _organization, 2, 2)).Value;
        Assert.Equal(5, history.Total);
        Assert.Equal(2, history.Items.Count);
        Assert.True((await Integrations.DeleteAsync(_owner.Id, _organization)).IsSuccess);
        Assert.False(await Db.CatalogProducts.AnyAsync());
        Assert.False(await Db.CatalogProductVariants.AnyAsync());
        Assert.False(await Db.CatalogSyncRuns.AnyAsync());
    }

    [Fact]
    public async Task SearchRequiresOneMatchingVariantAndIsolatesOrganizationsAndRoles()
    {
        await Connect(A);
        Assert.Equal(CatalogSyncStatus.Completed, (await Run()).Status);
        var query = new CatalogSearch
        {
            Search = "running shoes",
            Category = "shoes",
            Brand = "run",
            MaxPrice = 150,
            Currency = "usd",
            InStock = true,
            Attributes = new() { ["color"] = "red", ["size"] = "42", ["material"] = "mesh" }
        };
        async Task<CatalogPage<CatalogProductDto>> Search(CatalogSearch filter) =>
            (await Products.SearchProductsAsync(_member.Id, _organization, filter)).Value;
        var shoes = Assert.Single((await Search(query)).Items);
        Assert.Empty((await Search(query with { MaxPrice = 100 })).Items);
        Assert.Empty((await Search(query with { Search = "SH-B41" })).Items);
        Assert.Single((await Search(query with { Search = "SH-R42" })).Items);
        Assert.Empty((await Search(query with { Attributes = new() { ["color"] = "red", ["size"] = "41" } })).Items);
        Assert.Empty((await Search(query with { Attributes = new() { ["color"] = "blue" } })).Items);
        Assert.Empty((await Search(new() { InStock = false, Search = "hat" })).Items);
        Assert.Equal(2, (await Search(new() { PageSize = 1, Page = 2 })).Total);
        var id = shoes.Id!.Value;
        Assert.True((await Products.GetProductAsync(_member.Id, _organization, id)).IsSuccess);
        Assert.Equal(ErrorType.Forbidden, (await Integrations.GetAsync(_member.Id, _organization)).Error!.Type);
        Assert.Equal(ErrorType.Forbidden, (await Integrations.TestAsync(_member.Id, _organization, A)).Error!.Type);
        Assert.Equal(ErrorType.Forbidden, (await Sync.TriggerAsync(_member.Id, _organization)).Error!.Type);
        Assert.Equal(ErrorType.Forbidden, (await Products.GetLiveProductAsync(_member.Id, _organization, id)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await Products.GetProductAsync(_owner.Id, _other, id)).Error!.Type);
        Assert.True((await Integrations.SaveAsync(_admin.Id, _other, A, true)).IsSuccess);
        var requests = _merchant.Requests.Count;
        Assert.Equal(ErrorType.NotFound, (await Products.GetProductAsync(_admin.Id, _other, id)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await Products.GetLiveProductAsync(_admin.Id, _other, id)).Error!.Type);
        var unknown = (await Products.VerifyProductsAsync(_owner.Id, _organization, new([new(id, Guid.NewGuid())]))).Value;
        Assert.Equal("unavailable", Assert.Single(unknown).Freshness);
        Assert.Equal(requests, _merchant.Requests.Count);
    }

    [Fact]
    public async Task PartialMalformedOrInterruptedImportsDoNotRemoveMissingProducts()
    {
        await Connect(A);
        await Run();
        var first = (await Sync.StatusAsync(_owner.Id, _organization)).Value.LastSuccessfulSyncAt;
        _clock.Advance(1);
        _merchant.Respond = _ => Json(APage("""{"id":"broken","price":-2}"""));
        var partial = await Run(true);
        Assert.Equal(CatalogSyncStatus.Partial, partial.Status);
        Assert.Equal(1, partial.Rejected);
        Assert.Contains("name", partial.ErrorSummary);
        Assert.Equal(2, await Db.CatalogProducts.CountAsync(p => p.IsActive));

        _clock.Advance(1);
        _merchant.Respond = req => req.RequestUri!.Query.Contains("page=2")
            ? Json(Secret, HttpStatusCode.BadGateway) : Json(APage(AProduct.Replace("120", "10"), ASecond));
        var interrupted = await Run(true);
        Assert.Equal(CatalogSyncStatus.Partial, interrupted.Status);
        Assert.DoesNotContain(Secret, interrupted.ErrorSummary!);
        Assert.Equal(120m, (await Shoes()).Price);
        _clock.Advance(1);
        _merchant.Respond = _ => Json("""{"unexpected":[]}""");
        Assert.Equal(CatalogSyncStatus.Failed, (await Run(true)).Status);
        Assert.Equal(first, (await Sync.StatusAsync(_owner.Id, _organization)).Value.LastSuccessfulSyncAt);
        Assert.Equal(2, await Db.CatalogProducts.CountAsync(p => p.IsActive));
    }

    [Fact]
    public async Task CursorLoopAndOversizedFeedAreBoundedAndFeedCapabilitiesAreExplicit()
    {
        await Connect(B);
        _merchant.Respond = request => Json(request.RequestUri!.Query.Contains("cursor=") ? BLast : BPage);
        Assert.Equal(2, (await Run()).Imported);
        Assert.Contains("page%3D2%26x%3D1", _merchant.Requests.Last().Query);
        _clock.Advance(1);
        _merchant.Respond = req => Json(req.RequestUri!.Query.Contains("cursor=")
            ? BPage.Replace("101", "103") : BPage);
        var repeated = await Run(true);
        Assert.Equal(CatalogSyncStatus.Partial, repeated.Status);
        Assert.Contains("cursor", repeated.ErrorSummary);
        Assert.Equal(4, _merchant.Requests.Count);
        _merchant.Respond = _ => Json(BPage.Replace("\"next\"", "\"unexpected\""));
        Assert.Equal(CatalogSyncStatus.Failed, (await Run(true)).Status);
        var preview = (await Integrations.PreviewAsync(_owner.Id, _organization, B)).Value;
        Assert.Equal("pagination.nextCursorPath", Assert.Single(preview.Errors).Field);
        Assert.Equal(2, await Db.CatalogProducts.CountAsync(p => p.IsActive));
        var feed = (await Integrations.SaveAsync(_owner.Id, _organization, Feed, false)).Value;
        Assert.False(feed.Capabilities.LiveSearch);
        Assert.False(feed.Capabilities.LiveVerification);
        _merchant.Respond = _ => Json("[" + string.Join(',', Enumerable.Repeat(ASecond, 7)) + "]");
        Assert.Equal(CatalogSyncStatus.Failed, (await Run()).Status);
        Assert.Equal(2, await Db.CatalogProducts.CountAsync(p => p.IsActive));
        Assert.Equal(CatalogErrors.Unsupported, (await Products.GetLiveProductAsync(_owner.Id, _organization, Guid.NewGuid())).Error);
        Assert.Equal(CatalogErrors.Unsupported, (await Products.SearchLiveProductsAsync(_owner.Id, _organization, new())).Error);
        _merchant.Respond = _ => Json("[" + ASecond + "]");
        Assert.Equal(CatalogSyncStatus.Completed, (await Run(true)).Status);
        Assert.Equal("EUR", (await Db.CatalogProducts.SingleAsync(p => p.IsActive)).Currency);
    }

    [Fact]
    public async Task LiveChangesDoNotMutateTheSnapshotAndEachShortlistItemHasItsOwnOutcome()
    {
        await Connect(A);
        await Run();
        var shoes = await Shoes();
        var id = shoes.Id!.Value;
        var variant = shoes.Variants.Single(v => v.ExternalId == "R42").Id;
        var hat = await Db.CatalogProducts.AsNoTracking().SingleAsync(p => p.ExternalId == "102");
        var changed = AProduct.Replace("120", "95").Replace("\"stock\":8", "\"stock\":0");
        _merchant.Requests.Clear();
        _merchant.Respond = request => request.RequestUri!.AbsolutePath switch
        {
            "/products/101" => Json(ADetail(changed)),
            "/products/102" => throw new TaskCanceledException("timeout"),
            _ => Json(APage(changed))
        };
        var verified = (await Products.VerifyProductsAsync(_admin.Id, _organization,
            new([new(id, variant), new(hat.Id), new(id), new(Guid.NewGuid())]))).Value;
        Assert.Equal(["live", "stale", "live", "unavailable"], verified.Select(v => v.Freshness));
        Assert.Equal(95m, verified[0].Variant!.Price);
        Assert.False(verified[0].Variant!.IsAvailable);
        Assert.NotNull(verified[0].Product!.VerifiedAt);
        Assert.Null(verified[1].Product!.VerifiedAt);
        Assert.Null(verified[3].Product);
        Assert.Equal(2, _merchant.Requests.Count);
        var live = (await Products.SearchLiveProductsAsync(_owner.Id, _organization, new() { Search = "running" })).Value;
        Assert.Equal(95m, Assert.Single(live.Items).Price);
        Assert.Equal(shoes.Id, live.Items[0].Id);
        Assert.Equal(120m, (await Shoes()).Price);
        _clock.Advance(1);
        await Run(true);
        Assert.Equal(95m, (await Shoes()).Price);
        _merchant.Respond = _ => Json(ADetail(ASecond));
        Assert.Equal("stale", (await Products.GetLiveProductAsync(_owner.Id, _organization, id)).Value.Freshness);
    }

    [Fact]
    public async Task WorkersShareOneOperationAndAbandonedClaimsCannotPublish()
    {
        await Connect(A);
        await Run();
        async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> action)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await action(scope.ServiceProvider);
        }

        var ids = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => InScope(async sp =>
            (await sp.GetRequiredService<CatalogSyncService>().TriggerAsync(_admin.Id, _organization)).Value.Id)));
        Assert.Single(ids.Distinct());
        var claims = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            InScope(sp => sp.GetRequiredService<ICatalogRepository>().ClaimAsync(default))));
        var first = Assert.Single(claims.OfType<CatalogClaim>());
        Assert.Equal(ids[0], first.Run.Id);
        Assert.Equal(first.Run.Id, (await Sync.TriggerAsync(_owner.Id, _organization)).Value.Id);
        _clock.Advance(3);
        var second = await Repository.ClaimAsync(default);
        Assert.NotNull(second);
        Assert.Equal(first.Run.Id, second.Run.Id);
        Assert.NotEqual(first.Run.LeaseId, second.Run.LeaseId);
        Assert.False(await Repository.RenewAsync(first, default));
        Assert.False(await Repository.PublishAsync(first, new(CatalogSyncStatus.Completed, []), default));
        Assert.Equal(2, await Db.CatalogProducts.CountAsync(p => p.IsActive));
        Assert.True(await Repository.PublishAsync(second, new(CatalogSyncStatus.Completed, []), default));
        Assert.Equal(0, await Db.CatalogProducts.CountAsync(p => p.IsActive));
        Assert.Null(await Repository.ClaimAsync(default));
    }

    [Fact]
    public async Task ConfigurationChangesFenceOldWorkersAndDisableLiveTraffic()
    {
        await Connect(A);
        await Run();
        var shoes = await Shoes();
        await Sync.TriggerAsync(_admin.Id, _organization);
        var claim = await Repository.ClaimAsync(default);
        Assert.NotNull(claim);
        _merchant.Requests.Clear();
        var disabled = A with { IsEnabled = false, Authentication = null };
        var result = await Integrations.SaveAsync(_owner.Id, _organization, disabled, false);
        Assert.Null(result.Value.NextSyncAt);
        Assert.False(result.Value.Capabilities.LiveVerification);
        Assert.False(await Repository.RenewAsync(claim, default));
        Assert.False(await Repository.PublishAsync(claim, new(CatalogSyncStatus.Completed, []), default));
        Assert.Equal(CatalogErrors.Disabled, (await Sync.TriggerAsync(_owner.Id, _organization)).Error);
        Assert.False(await Sync.RunNextAsync(default));
        Assert.Equal("stale", (await Shoes()).Freshness);
        Assert.Equal(CatalogErrors.Disabled,
            (await Products.GetLiveProductAsync(_owner.Id, _organization, shoes.Id!.Value)).Error);
        Assert.Empty(_merchant.Requests);
        await Integrations.SaveAsync(_owner.Id, _organization, A with { Authentication = null }, false);
        Assert.False(await Repository.PublishAsync(claim, new(CatalogSyncStatus.Completed, []), default));
        Assert.Equal(CatalogSyncStatus.Completed, (await Run()).Status);
        Assert.Equal(2, await Db.CatalogProducts.CountAsync(p => p.IsActive));
    }

    [Fact]
    public async Task DefaultLimitImportsTenThousandAcrossPagesAndRefusesAnIncompleteReplacement()
    {
        var limits = new CatalogOptions();
        var repository = new CatalogRepository(Db, _clock, limits);
        var worker = ActivatorUtilities.CreateInstance<CatalogSyncService>(_scope.ServiceProvider, repository, limits);
        await Connect(A with { Pagination = new() { Type = CatalogPaginationType.Page, PageSize = 100 } });
        var total = 10_000;
        _merchant.Respond = message =>
        {
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(message.RequestUri!.Query);
            var start = (int.Parse(query["page"].ToString()) - 1) * 100;
            var products = Enumerable.Range(start + 1, Math.Min(100, total - start)).Select(i =>
                new { id = i, name = $"Item {i:D5}", price = total == 10_000 ? 12 : 15, url = $"https://shop.example/{i}" });
            return Json(JsonSerializer.Serialize(new { products }));
        };
        Assert.True(await worker.RunNextAsync(default));
        var status = (await Sync.StatusAsync(_owner.Id, _organization)).Value.Latest!;
        Assert.Equal(CatalogSyncStatus.Completed, status.Status);
        Assert.Equal(10_000, status.Imported);
        Assert.Equal(101, _merchant.Requests.Count);
        var page = (await Products.SearchProductsAsync(_owner.Id, _organization, new() { PageSize = 100, Page = 100 })).Value;
        Assert.Equal(10_000, page.Total);
        Assert.Equal("10000", page.Items.Last().ExternalId);

        total++;
        await Sync.TriggerAsync(_owner.Id, _organization);
        Assert.True(await worker.RunNextAsync(default));
        Assert.Equal(CatalogSyncStatus.Partial, (await Sync.StatusAsync(_owner.Id, _organization)).Value.Latest!.Status);
        Assert.Equal(10_000, await Db.CatalogProducts.CountAsync(p => p.Price == 12 && p.IsActive));
    }

    [Fact]
    public async Task VerificationLimitsMerchantConcurrencyAndPreservesInputOrderAcrossFailures()
    {
        await Connect(Feed with { ProductDetailPath = "/detail/{id}" });
        var products = Enumerable.Range(1, 5).Select(i =>
            new { id = i, name = $"Item {i}", price = i, url = $"https://store.example/{i}" }).ToArray();
        _merchant.Respond = _ => Json(JsonSerializer.Serialize(products));
        Assert.Equal(5, (await Run()).Imported);
        var ids = await Db.CatalogProducts.AsNoTracking().OrderByDescending(p => p.ExternalId).Select(p => p.Id).ToListAsync();
        int active = 0, peak = 0;
        _merchant.RespondAsync = async (request, ct) =>
        {
            var index = int.Parse(request.RequestUri!.Segments.Last()) - 1;
            lock (_merchant) peak = Math.Max(peak, ++active);
            try
            {
                await Task.Delay(20, ct);
                return index == 1 ? Json("{}", HttpStatusCode.ServiceUnavailable) : Json(JsonSerializer.Serialize(products[index]));
            }
            finally { lock (_merchant) active--; }
        };
        var result = await Products.VerifyProductsAsync(_owner.Id, _organization,
            new(ids.Select(id => new VerifyCatalogItem(id)).ToList()));
        Assert.Equal(2, peak);
        Assert.Equal(ids, result.Value.Select(item => item.ProductId));
        Assert.Equal(["live", "live", "live", "stale", "live"], result.Value.Select(item => item.Freshness));
    }

    [Fact]
    public async Task LargeCatalogUsesOneScopeAcrossBatchesAndPreviewUsesTheStoredOffer()
    {
        var integration = await Connect(Feed);
        var claim = (await Repository.ClaimAsync(default))!;
        var products = Enumerable.Range(1, 501).Select(i => new CatalogProduct
        {
            Name = $"Item {i}", ExternalId = i.ToString(), ProductUrl = $"https://shop.example/{i}",
            Price = i, Currency = "EUR", Description = new string('A', 3200)
        }).ToArray();
        Assert.True(await Repository.PublishAsync(claim, new(CatalogSyncStatus.Completed, products), default));
        Assert.False((await Sync.StatusAsync(_owner.Id, _organization)).Value.RecommendationsReady);
        Assert.True(await Indexer.RunNextAsync(default));
        Assert.True((await Sync.StatusAsync(_owner.Id, _organization)).Value.RecommendationsReady);
        Assert.Single(_ai.Ingests.Select(x => x.GetProperty("website_id").GetGuid()).Distinct());
        Assert.All(_ai.Ingests, batch =>
        {
            Assert.False(batch.GetProperty("prune_missing").GetBoolean());
            Assert.InRange(batch.GetProperty("data").GetArrayLength(), 1, 500);
            Assert.Equal(3000, batch.GetProperty("data")[0].GetProperty("description").GetString()!.Length);
        });
        var ids = _ai.Ingests.SelectMany(x => x.GetProperty("data").EnumerateArray())
            .Select(x => x.GetProperty("id").GetGuid());
        Assert.Equal(501, ids.Distinct().Count());

        var start = await ActivateSubscriptionAsync();
        _ai.Results = [products[4].Id, products[2].Id];
        var preview = await Recommendations.PreviewAsync(_owner.Id, integration.OrganizationId, new("Items", 2), default);
        Assert.Equal([5m, 3m], preview.Value.Items.Select(x => x.Price));
        Assert.All(preview.Value.Items, item => Assert.Equal("synced", item.Freshness));
        _ai.WrongSite = true;
        Assert.True((await Recommendations.PreviewAsync(_owner.Id, _organization, new("Items"), default)).IsFailure);
        var usage = _scope.ServiceProvider.GetRequiredService<IUsageRepository>();
        Assert.Equal(1, await usage.GetAiAnswersUsedAsync(_organization, start));
    }

    [Fact]
    public async Task ChangingOnlyCatalogTypeReindexesTheSameProductsAsCourses()
    {
        await Connect(A);
        await Run();
        Assert.True(await Indexer.RunNextAsync(default));
        var original = Assert.Single(_ai.Ingests).GetProperty("data");
        Assert.All(original.EnumerateArray(), x => Assert.Equal("product", x.GetProperty("entity_type").GetString()));

        var request = A with { Mapping = A.Mapping with { EntityType = CatalogEntityType.Course } };
        Assert.True((await Integrations.SaveAsync(_owner.Id, _organization, request, false)).IsSuccess);
        Assert.Equal(CatalogEntityType.Course, (await Integrations.GetAsync(_owner.Id, _organization)).Value.Mapping.EntityType);
        Assert.Equal(2, (await Run()).Updated);
        // The worker also cleans up the retired index after a configuration change.
        Assert.True(await Indexer.RunNextAsync(default));
        Assert.True(await Indexer.RunNextAsync(default));
        var replacement = Assert.Single(_ai.Ingests.Skip(1), x => !x.GetProperty("prune_missing").GetBoolean());
        var data = replacement.GetProperty("data");
        Assert.Equal(original.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()),
            data.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()));
        Assert.All(data.EnumerateArray(), x =>
        {
            Assert.Equal("course", x.GetProperty("entity_type").GetString());
            Assert.False(x.GetProperty("attributes").TryGetProperty("entity_type", out _));
        });
    }

    [Fact]
    public async Task WidgetRecommendationsAreScopedRankedAndVerifiedAgainstTheMerchant()
    {
        await Connect(A);
        await Run();
        var shoes = await Shoes();
        Assert.True(await Indexer.RunNextAsync(default));
        Assert.False(await Indexer.RunNextAsync(default));
        var ingest = Assert.Single(_ai.Ingests);
        Assert.Equal(_organization, _ai.Tenant);
        Assert.DoesNotContain(Secret, ingest.ToString());
        Assert.DoesNotContain("authentication", ingest.ToString());
        var data = ingest.GetProperty("data").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == shoes.Id);
        Assert.Equal("red", data.GetProperty("attributes").GetProperty("color").GetString());
        Assert.Equal(120, data.GetProperty("price").GetDecimal());
        Assert.False(ingest.GetProperty("prune_missing").GetBoolean());
        var site = ingest.GetProperty("website_id").GetGuid();
        Assert.Equal(ErrorType.Forbidden,
            (await Recommendations.PreviewAsync(_member.Id, _organization, new("Shoes"), default)).Error!.Type);
        _websites.Empty = true;
        Assert.Null(await Recommendations.TryAnswerAsync(_other, "Shoes?", [], default));
        _ai.Intent = "policy";
        Assert.Null(await Recommendations.TryAnswerAsync(_organization, "Returns?", [], default));
        _ai.Intent = "recommendation";
        _ai.Results = [Guid.NewGuid(), shoes.Id!.Value, shoes.Id.Value];
        _merchant.Respond = _ => Json(ADetail(AProduct.Replace("120", "95")));
        var answer = await Recommendations.TryAnswerAsync(_organization, "Shoes?", [new("user", "Road")], default);
        Assert.Equal(_organization, _ai.Tenant);
        Assert.Equal(site, _ai.Query.GetProperty("website_id").GetGuid());
        Assert.Equal(3, _ai.Query.GetProperty("top_k").GetInt32());
        Assert.Equal("Road", _ai.Context.GetProperty("history")[0].GetProperty("content").GetString());
        Assert.Equal("1. Running Shoes — 95 USD\nhttps://shop.example/shoes", answer!.Value.Text);
        var offer = Assert.Single(answer.Value.Recommendations!);
        Assert.Equal(95m, offer.Price);
        Assert.Equal("https://shop.example/shoes", offer.Url);
        _merchant.Respond = _ => Json(ADetail(AProduct.Replace("\"stock\":8", "\"stock\":0")));
        var soldOut = await Recommendations.TryAnswerAsync(_organization, "Shoes?", [], default);
        Assert.DoesNotContain("Running Shoes", soldOut!.Value.Text);
        Assert.Null(soldOut.Value.Recommendations);
        _ai.WrongSite = true;
        var invalid = await Recommendations.TryAnswerAsync(_organization, "Shoes?", [], default);
        Assert.Equal(CatalogRecommendationService.Unavailable, invalid!.Error);
    }

    [Fact]
    public async Task FailedReplacementRetriesBeforePruningAndDisconnectCleansUp()
    {
        await Connect(A);
        await Run();
        var integration = (await Repository.FindAsync(_organization, default))!;
        Assert.True(await Indexer.RunNextAsync(default));
        var original = await Repository.ReadyIndexAsync(integration, default);
        Assert.NotNull(original);
        _merchant.Respond = _ => Json(APage(ASecond));
        Assert.Equal(CatalogSyncStatus.Completed, (await Run(true)).Status);
        _ai.Fail = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => Indexer.RunNextAsync(default));
        Assert.Equal(original, await Repository.ReadyIndexAsync(integration, default));
        Assert.False(await Indexer.RunNextAsync(default));
        _clock.Advance(4);
        _ai.Fail = false;
        Assert.True(await Indexer.RunNextAsync(default));
        var replacement = await Repository.ReadyIndexAsync(integration, default);
        Assert.NotEqual(original, replacement);
        Assert.True(await Indexer.RunNextAsync(default));
        Assert.Equal(original, _ai.Ingests.Last().GetProperty("website_id").GetGuid());
        Assert.True(_ai.Ingests.Last().GetProperty("prune_missing").GetBoolean());
        Assert.Equal(0, _ai.Ingests.Last().GetProperty("data").GetArrayLength());
        Assert.True((await Integrations.DeleteAsync(_owner.Id, _organization)).IsSuccess);
        Assert.True(await Indexer.RunNextAsync(default));
        Assert.Equal(replacement, _ai.Ingests.Last().GetProperty("website_id").GetGuid());
        Assert.True(_ai.Ingests.Last().GetProperty("prune_missing").GetBoolean());
        Assert.False(await Indexer.RunNextAsync(default));
    }

    private async Task<DateTime> ActivateSubscriptionAsync()
    {
        var plan = await Db.Plans.SingleAsync(x => x.Code == "starter");
        var subscription = OrganizationSubscription.Create(_organization, plan);
        var start = DateTime.UtcNow.Date;
        subscription.ApplyProviderState(plan, SubscriptionStatus.Active, "customer", "sub", start, start.AddMonths(1), false, null);
        Db.Add(subscription);
        await Db.SaveChangesAsync();
        return start;
    }

    private sealed class AiHandler : HttpMessageHandler
    {
        public Guid Tenant;
        public bool WrongSite;
        public bool Fail;
        public string Intent = "recommendation";
        public List<JsonElement> Ingests { get; } = [];
        public Guid[] Results = [];
        public JsonElement Context;
        public JsonElement Query;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Tenant = Guid.Parse(Assert.Single(request.Headers.GetValues("X-Tenant-Id")));
            var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(ct));
            var route = request.RequestUri!.AbsolutePath;
            if (route == "/api/v1/intent/classify")
            {
                Assert.Equal(Tenant, body.GetProperty("tenant_id").GetGuid());
                Context = body.GetProperty("context");
                return Json(JsonSerializer.Serialize(new { canonical_intent = Intent }));
            }
            var site = body.GetProperty("website_id").GetGuid();
            if (route == "/api/v1/recommendations/ingest")
            {
                Ingests.Add(body);
                if (Fail) return Json("{}", HttpStatusCode.ServiceUnavailable);
                return Json(JsonSerializer.Serialize(new { website_id = site, entities_received = body.GetProperty("data").GetArrayLength() }));
            }
            Assert.Equal("/api/v1/recommendations/query", route);
            Query = body;
            return Json(JsonSerializer.Serialize(new
            {
                website_id = site,
                recommendations = Results.Select(id => new
                {
                    website_id = WrongSite ? Guid.NewGuid() : site, entity_id = $"{site}:product:{id}",
                    name = "Untrusted", source_url = "https://not-the-store.example"
                })
            }));
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private TimeSpan _offset;
        public void Advance(int minutes) => _offset += TimeSpan.FromMinutes(minutes);
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + _offset;
    }
}
