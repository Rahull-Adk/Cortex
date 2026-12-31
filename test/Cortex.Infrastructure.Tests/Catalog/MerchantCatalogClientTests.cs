using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Cortex.Infrastructure.Catalog;
using EphemeralDataProtectionProvider = Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Cortex.Infrastructure.Tests.Catalog.Merchants;

namespace Cortex.Infrastructure.Tests.Catalog;

public sealed class MerchantCatalogClientTests : IDisposable
{
    private readonly MerchantHandler _handler = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly CatalogCredentialProtector _protector = new(new EphemeralDataProtectionProvider());
    private readonly HttpClient _http;
    private readonly Guid _organization = Guid.NewGuid();

    public MerchantCatalogClientTests() => _http = new(_handler);
    public void Dispose()
    {
        _cache.Dispose();
        _http.Dispose();
    }

    private MerchantCatalogClient Client(CatalogOptions? options = null)
    {
        options ??= new CatalogOptions { TransientRetries = 0 };
        return new(_http, _protector, new(options), options, _cache, TimeProvider.System);
    }

    private CatalogIntegration Integration(CatalogIntegrationRequest request)
    {
        var auth = request.Authentication;
        var config = new CatalogConfiguration(auth?.HeaderName, request.Pagination ?? new(),
            request.QueryParameters ?? new(), request.Mapping);
        return new()
        {
            OrganizationId = _organization,
            Name = request.Name,
            BaseUrl = request.BaseUrl,
            ProductsPath = request.ProductsPath,
            ProductDetailPath = request.ProductDetailPath,
            IsEnabled = request.IsEnabled,
            SourceType = request.SourceType,
            AuthenticationType = auth?.Type ?? CatalogAuthenticationType.None,
            EncryptedCredentials = auth?.Value == null ? null : _protector.Protect(_organization, request.BaseUrl, auth.Value).Value,
            Configuration = config.ToJson()
        };
    }

    [Fact]
    public async Task ExistingCourseMappingInfersCourseOnListAndDetailAndAllowsExplicitOverride()
    {
        const string course = """{"_id":"42","title":"Vegetarian Nutrition","price":12}""";
        var mapping = new ProductMapping
        {
            ItemsPath = "courses", DetailPath = "course", ExternalId = "_id", Name = "title",
            ProductUrl = "/course/{id}", Price = "price", DefaultCurrency = "USD"
        };
        var client = Client();
        var store = Integration(A with { Mapping = mapping });
        _handler.Respond = _ => Json($$"""{"courses":[{{course}}]}""");
        var page = await client.GetProductsAsync(store, new(0, null, 5), default);
        Assert.Equal("""{"entity_type":"course"}""", Assert.Single(page.Value.Products).Attributes);

        _handler.Respond = _ => Json($$"""{"course":{{course}} }""");
        var detail = await client.GetProductAsync(store, "42", default);
        Assert.Equal("""{"entity_type":"course"}""", detail.Value.Attributes);
        var explicitType = Integration(A with { Mapping = mapping with { EntityType = CatalogEntityType.Product } });
        var overridden = await client.GetProductAsync(explicitType, "42", default);
        Assert.Equal("""{"entity_type":"product"}""", overridden.Value.Attributes);
    }

    [Fact]
    public async Task CatalogTypeIsTheFallbackForMixedFeeds()
    {
        var mapping = A.Mapping with
        {
            EntityType = CatalogEntityType.Course, Attributes = new() { ["entity_type"] = "kind" }
        };
        _handler.Respond = _ => Json(APage(
            """{"id":1,"name":"Consultation","price":40,"kind":"service","url":"https://shop.example/consult"}""",
            """{"id":2,"name":"Nutrition","price":25,"url":"https://shop.example/nutrition"}"""));
        var page = await Client().GetProductsAsync(Integration(A with { Mapping = mapping }), new(0, null, 5), default);
        Assert.Equal("""{"entity_type":"service"}""", page.Value.Products[0].Attributes);
        Assert.Equal("""{"entity_type":"course"}""", page.Value.Products[1].Attributes);
    }

    [Fact]
    public async Task StorefrontPathBuildsLinksFromMappedIdsForListsAndLiveDetails()
    {
        const string course = """{"_id":"spring 26","name":"Course","price":12}""";
        var store = Integration(A with { Mapping = A.Mapping with { ExternalId = "_id", ProductUrl = "/courses/{id}" } });
        var client = Client();
        _handler.Respond = _ => Json(APage(course));
        var page = await client.GetProductsAsync(store, new(0, null, 5), default);
        var listed = Assert.Single(page.Value.Products);

        _handler.Respond = _ => Json(ADetail(course));
        var detail = await client.GetProductAsync(store, listed.ExternalId, default);
        Assert.Equal("https://shop.example/courses/spring%2026", listed.ProductUrl);
        Assert.Equal(listed.ProductUrl, detail.Value.ProductUrl);
    }

    [Fact]
    public async Task TwoMerchantShapesNormalizeToConsistentProductsAndUnknownStockStaysUnknown()
    {
        _handler.Respond = request =>
        {
            if (request.RequestUri!.Host == "shop.example")
            {
                Assert.Equal(Secret, Assert.Single(request.Headers.GetValues("X-API-Key")));
                Assert.Equal("?page=1&limit=2", request.RequestUri.Query);
                return Json(APage(AProduct, ASecond));
            }
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("X-API-Key"));
            return Json(BPage);
        };
        var client = Client();
        var a = (await client.GetProductsAsync(Integration(A), new(0, null, 5), default)).Value;
        var b = (await client.GetProductsAsync(Integration(B), new(0, null, 5), default)).Value;
        var first = a.Products[0];
        var second = Assert.Single(b.Products);
        Assert.Equal((first.ExternalId, first.Name, first.Price, first.Currency, first.ProductUrl, first.IsAvailable),
            (second.ExternalId, second.Name, second.Price, second.Currency, second.ProductUrl, second.IsAvailable));
        Assert.Equal("USD", first.Currency);
        Assert.Equal(120m, first.Price);
        Assert.True(first.IsAvailable);
        Assert.Equal(8, first.StockQuantity);
        Assert.Null(second.StockQuantity);
        Assert.Null(a.Products[1].IsAvailable);
        Assert.Equal("https://shop.example/red.jpg", first.ImageUrl);
        Assert.Equal("page=2&x=1", b.NextCursor);
        Assert.Equal(2, first.Variants.Count);
        Assert.False(first.Variants[1].IsAvailable);
        Assert.Equal("42", JsonSerializer.Deserialize<Dictionary<string, string>>(first.Variants[0].Attributes)!["size"]);
    }

    [Fact]
    public async Task DetailAndSearchEncodeIdentifiersAndValuesOnTheConfiguredOrigin()
    {
        var client = Client();
        _handler.Respond = _ => Json(ADetail(AProduct));
        var mismatched = await client.GetProductAsync(Integration(A), "other/?a=1#frag", default);
        Assert.Equal(CatalogErrors.InvalidResponse, mismatched.Error);
        Assert.Equal("https://shop.example/products/other%2F%3Fa%3D1%23frag", _handler.Requests.Single().AbsoluteUri);
        var detail = await client.GetProductAsync(Integration(A), "101", default);
        Assert.True(detail.IsSuccess);
        _handler.Respond = _ => Json(APage(AProduct));
        var page = await client.GetProductsAsync(Integration(A), new(1, null, 5,
            new() { Search = "red & q=shoes", MaxPrice = 12.50m, Attributes = new() { ["color"] = "a+b" } }), default);
        Assert.True(page.IsSuccess);
        var query = _handler.Requests.Last().Query;
        Assert.Contains("search=red%20%26%20q%3Dshoes", query);
        Assert.Contains("max_price=12.50", query);
        Assert.Contains("colour=a%2Bb", query);
        Assert.DoesNotContain(Secret, query);
        _handler.Respond = _ => Json(BLast);
        await client.GetProductsAsync(Integration(B), new(0, "x?1&n=3", 1), default);
        Assert.Contains("cursor=x%3F1%26n%3D3", _handler.Requests.Last().Query);
    }

    [Fact]
    public async Task BearerFeedSupportsVariantOnlyPricingAndRejectsInvalidRecordsIndividually()
    {
        var request = Feed with
        {
            Authentication = new() { Type = CatalogAuthenticationType.Bearer, Value = Secret },
            Mapping = new() { VariantsPath = "offers", Variant = new() { ExternalId = "sku", Price = "amount" }, DefaultCurrency = "CAD" }
        };
        _handler.Respond = message =>
        {
            Assert.Equal("Bearer " + Secret, message.Headers.Authorization!.ToString());
            Assert.Empty(message.RequestUri!.Query);
            return Json("""
                [
                  {"id":"x","name":"Coat","url":"https://feed.example/coat","offers":[{"sku":"s","amount":"19.5"}]},
                  {"id":"bad","name":"Coat","url":"javascript:alert(1)"},
                  {"id":"y","name":"Gloves","url":"https://feed.example/gloves","offers":[{"sku":"z","amount":-1}]},
                  {"name":"No ID","url":"https://feed.example/item"},
                  {"id":"z","name":"Hat","url":"https://feed.example/hat","offers":[]}
                ]
                """);
        };
        var page = (await Client().GetProductsAsync(Integration(request), new(0, null, 10), default)).Value;
        Assert.Equal(4, page.Rejected);
        var product = Assert.Single(page.Products);
        Assert.Null(product.Price);
        var variant = Assert.Single(product.Variants);
        Assert.Equal(19.5m, variant.Price);
        Assert.Equal("CAD", variant.Currency);
        Assert.Null(variant.IsAvailable);
        Assert.Equal(["productUrl", "variant.price", "externalId", "price"], page.Errors.Select(e => e.Field));
    }

    [Fact]
    public async Task TestSampleIsBoundedAndNeverReflectsCredentialsOrArbitraryStrings()
    {
        var sensitive = JsonSerializer.Serialize(new
        {
            api_key = Secret,
            note = "Merchant private value",
            password = Secret,
            nested = new { token = Secret },
            products = Enumerable.Repeat(new { images = new[] { new { url = Secret } } }, 500)
        });
        _handler.Respond = _ => Json(sensitive);
        var client = Client();
        var result = (await client.TestAsync(Integration(A), default)).Value;
        var output = JsonSerializer.Serialize(result);
        Assert.True(result.Truncated);
        Assert.True(output.Length < 4096);
        Assert.Contains("products[0].images[0].url", result.FieldPaths);
        Assert.DoesNotContain("api_key", output);
        Assert.DoesNotContain("Merchant private value", output);
        Assert.DoesNotContain(Secret, output);
        Assert.Equal(CatalogErrors.InvalidResponse,
            (await client.GetProductsAsync(Integration(A), new(0, null, 5), default)).Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsOversizedResponsesEvenWithoutAContentLength(bool knownLength)
    {
        _handler.Respond = _ =>
        {
            var response = Json(new string('x', 1024));
            if (!knownLength) response.Content = new StreamContent(new NonSeekableStream(new byte[1024]));
            return response;
        };
        var result = await Client(new() { MaxResponseBytes = 100 }).TestAsync(Integration(B), default);
        Assert.Equal(CatalogErrors.TooLarge, result.Error);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task InvalidAndDisabledDestinationsMakeNoRequestsAndProductionNeverAllowsTheSimulator()
    {
        var client = Client();
        foreach (var request in new[]
        {
            A with { BaseUrl = "https://[::1]" }, A with { ProductsPath = "//evil.example" },
            A with { BaseUrl = MerchantEndpoint.SimulatorOrigin }, A with { IsEnabled = false }
        })
            Assert.True((await client.TestAsync(Integration(request), default)).IsFailure);
        Assert.Empty(_handler.Requests);
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Catalog:DevelopmentSimulator"] = "true",
            ["Catalog:EnableDevelopmentSimulator"] = "true"
        }).Build());
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<CatalogOptions>();
        Assert.False(options.DevelopmentSimulator);
        Assert.True(provider.GetRequiredService<ICatalogCredentialProtector>().Protect(_organization, A.BaseUrl, Secret).IsFailure);
        using var transport = MerchantTransport.Create(options);
        Assert.False(transport.AllowAutoRedirect);
        Assert.False(transport.UseCookies);
        Assert.False(transport.UseProxy);
        Assert.NotNull(transport.ConnectCallback);
    }

    [Fact]
    public async Task RespectsRetryAfterAcrossCallsAndDoesNotReturnRawMerchantErrors()
    {
        _handler.Respond = _ =>
        {
            var response = Json(Secret, HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
            return response;
        };
        var client = Client(new());
        for (var attempt = 0; attempt < 2; attempt++)
            Assert.Equal(CatalogErrors.RateLimited, (await client.TestAsync(Integration(A), default)).Error);
        Assert.Single(_handler.Requests);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(301)]
    [InlineData(206)]
    [InlineData(200)]
    public async Task NeverRetriesAuthenticationFailuresRedirectsOrInvalidResponses(int status)
    {
        _handler.Respond = _ => Json(Secret, (HttpStatusCode)status);
        var result = await Client(new()).TestAsync(Integration(A), default);
        Assert.True(result.IsFailure);
        Assert.DoesNotContain(Secret, result.Error.Message);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task RetriesTransientFailuresAndPropagatesCallerCancellation()
    {
        _handler.Respond = _ => _handler.Requests.Count < 3
            ? Json(Secret, HttpStatusCode.ServiceUnavailable) : Json(BPage);
        var client = Client(new());
        Assert.True((await client.TestAsync(Integration(B), default)).IsSuccess);
        Assert.Equal(3, _handler.Requests.Count);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.TestAsync(Integration(B), new CancellationToken(true)));
        _handler.RespondAsync = (_, _) => throw new TaskCanceledException();
        Assert.Equal(CatalogErrors.Timeout, (await Client().TestAsync(Integration(B), default)).Error);
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
