using System.Text.Json;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Application.Websites;
using Microsoft.Extensions.DependencyInjection;
using static Cortex.Infrastructure.Tests.Catalog.Merchants;

namespace Cortex.Infrastructure.Tests.Catalog;

public sealed partial class CatalogPersistenceTests
{
    private readonly WebsiteHandler _websites = new();
    private WebsiteService Websites => _scope.ServiceProvider.GetRequiredService<WebsiteService>();

    [Fact]
    public async Task WebsiteIngestionRequiresPaidManagerAndScopesEveryOperation()
    {
        const string url = "https://courses.example/";
        Assert.Equal(ErrorType.Forbidden, (await Websites.IngestAsync(_member.Id, _organization, url, default)).Error!.Type);
        Assert.Equal(ErrorType.PaymentRequired, (await Websites.IngestAsync(_owner.Id, _organization, url, default)).Error!.Type);
        await ActivateSubscriptionAsync();
        foreach (var invalid in new[] { "https://127.0.0.1", "file:///secret", "https://user:pass@courses.example/" })
            Assert.Equal(ErrorType.Validation, (await Websites.IngestAsync(_owner.Id, _organization, invalid, default)).Error!.Type);
        Assert.True((await Websites.RefreshAsync(_owner.Id, _organization, "../jobs", default)).IsFailure);
        Assert.Empty(_websites.Tenants);

        var submitted = (await Websites.IngestAsync(_admin.Id, _organization, url, default)).Value;
        Assert.Equal("courses-123", submitted.WebsiteId);
        Assert.Equal("job_1", submitted.JobId);
        Assert.Equal("pending", (await Websites.JobAsync(_member.Id, _organization, submitted.JobId, false, default)).Value.Status);
        Assert.Equal(ErrorType.Forbidden, (await Websites.JobAsync(_member.Id, _organization, submitted.JobId, true, default)).Error!.Type);
        Assert.Equal("cancelled", (await Websites.JobAsync(_owner.Id, _organization, submitted.JobId, true, default)).Value.Status);
        Assert.Equal(submitted.WebsiteId, (await Websites.RefreshAsync(_admin.Id, _organization, submitted.WebsiteId, default)).Value.WebsiteId);
        var status = (await Websites.StatusAsync(_member.Id, _organization, submitted.WebsiteId, default)).Value;
        Assert.True(status.RecommendationsReady);
        Assert.True(status.PolicyReady);
        Assert.Equal(2, status.Entities);
        Assert.Single((await Websites.ListAsync(_member.Id, _organization, default)).Value);
        Assert.All(_websites.Tenants, tenant => Assert.Equal(_organization, tenant));
    }

    [Fact]
    public async Task WebsiteRecommendationsVerifyOwnershipBeforeQueryAndRefundFailures()
    {
        var start = await ActivateSubscriptionAsync();
        _websites.WrongTenant = true;
        var denied = await Websites.PreviewAsync(_owner.Id, _organization, "courses-123", new("Strength"), default);
        Assert.True(denied.IsFailure);
        Assert.Equal(0, _websites.Queries);
        _websites.WrongTenant = false;
        _websites.Ready = false;
        var pending = await Websites.PreviewAsync(_owner.Id, _organization, "courses-123", new("Strength"), default);
        Assert.Equal(ErrorType.Conflict, pending.Error!.Type);
        Assert.Equal(0, _websites.Queries);

        _websites.Ready = true;
        var result = await Websites.PreviewAsync(_owner.Id, _organization, "courses-123", new("Strength"), default);
        var item = Assert.Single(result.Value.Items);
        Assert.Equal("course", item.EntityType);
        Assert.Equal(49m, item.Price);
        Assert.Null(item.ImageUrl);
        Assert.Equal("https://courses.example/beginner", item.SourceUrl);
        _websites.WrongSite = true;
        Assert.True((await Websites.PreviewAsync(_owner.Id, _organization, "courses-123", new("Strength"), default)).IsFailure);
        Assert.Equal(1, await _scope.ServiceProvider.GetRequiredService<IUsageRepository>()
            .GetAiAnswersUsedAsync(_organization, start));
    }

    [Fact]
    public async Task WidgetUsesSingleWebsiteOrExactOriginAndNeverTrustsUnmatchedSites()
    {
        var reply = await Recommendations.TryAnswerAsync(_organization, "Strength", [], default, "http://localhost:3000");
        Assert.Contains("Strength 101 — 49 USD", reply!.Value.Text);
        var offer = Assert.Single(reply.Value.Recommendations!);
        Assert.Equal("https://courses.example/beginner", offer.Url);
        Assert.Equal("Strength 101", offer.Name);
        Assert.Null(offer.ImageUrl);
        _websites.Multiple = true;
        Assert.Null(await Recommendations.TryAnswerAsync(_organization, "Strength", [], default, "https://elsewhere.example"));
        Assert.NotNull(await Recommendations.TryAnswerAsync(_organization, "Strength", [], default, "https://courses.example"));
        Assert.Equal(2, _websites.Queries);
        _ai.Intent = "policy";
        Assert.Null(await Recommendations.TryAnswerAsync(_organization, "Refunds", [], default, "https://courses.example"));
        Assert.Equal(2, _websites.Queries);
    }

    private sealed class WebsiteHandler : HttpMessageHandler
    {
        public readonly List<Guid> Tenants = [];
        public int Queries;
        public bool Multiple;
        public bool WrongTenant;
        public bool WrongSite;
        public bool Ready = true;
        public bool Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var tenant = Guid.Parse(Assert.Single(request.Headers.GetValues("X-Tenant-Id")));
            Tenants.Add(tenant);
            var path = request.RequestUri!.AbsolutePath;
            const string site = "courses-123";
            const string url = "https://courses.example/";
            var body = request.Content == null ? default :
                JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsStringAsync(ct));
            HttpResponseMessage Reply(object value) => Json(JsonSerializer.Serialize(value));
            switch (path)
            {
                case "/documents":
                    Assert.Equal($"?organization_id={tenant}", request.RequestUri.Query);
                    var sites = new List<object>();
                    if (!Empty) sites.Add(new { website_id = site, root_url = url, status = "ready" });
                    if (Multiple) sites.Add(new { website_id = "shop", root_url = "https://other.example", status = "ready" });
                    return Reply(new { organization_id = tenant, websites = sites });
                case "/api/v1/websites/ingest":
                    Assert.Equal(tenant, body.GetProperty("organization_id").GetGuid());
                    Assert.Equal(url, body.GetProperty("url").GetString());
                    Assert.False(body.TryGetProperty("website_id", out _));
                    goto case "/api/v1/websites/courses-123/refresh";
                case "/api/v1/websites/courses-123/refresh":
                    Assert.Equal(HttpMethod.Post, request.Method);
                    return Reply(new { website_id = site, job_id = "job_1", status = "pending" });
                case "/api/v1/jobs/job_1":
                case "/api/v1/jobs/job_1/cancel":
                    return Reply(new { website_id = site, job_id = "job_1", tenant_id = tenant,
                        status = request.Method == HttpMethod.Post ? "cancelled" : "pending" });
                case "/api/v1/websites/courses-123/status":
                    return Reply(new { website_id = site, root_url = url, tenant_id = WrongTenant ? Guid.NewGuid() : tenant,
                        status = "ready", capabilities = new { recommendation = new { ready = Ready, entities = 2 },
                            policy_question = new { ready = true, documents = 1, chunks = 4 } } });
                case "/api/v1/recommendations/query":
                    Queries++;
                    Assert.Equal(site, body.GetProperty("website_id").GetString());
                    return Reply(new { website_id = site, recommendations = new[] { new
                    {
                        website_id = WrongSite ? "other" : site, entity_id = site + ":course:x1",
                        name = "Strength 101", entity_type = "course", price = new { amount = 49, currency = "USD" },
                        source_url = url + "beginner", image_url = "javascript:alert(1)", explanation = "For beginners."
                    } } });
                default: throw new InvalidOperationException(path);
            }
        }
    }
}
