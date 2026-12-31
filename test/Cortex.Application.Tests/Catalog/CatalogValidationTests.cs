using System.Net;
using System.Text.Json;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Catalog.Validators;
using Cortex.Domain.Enums;

namespace Cortex.Application.Tests.Catalog;

public sealed class CatalogValidationTests
{
    private readonly CatalogIntegrationValidator _validator = new(new());
    private static CatalogIntegrationRequest Valid => new()
    {
        Name = "Store",
        BaseUrl = "https://shop.example",
        ProductsPath = "/catalog",
        Mapping = new() { Price = "pricing.amount", DefaultCurrency = "USD" }
    };

    [Fact]
    public void CatalogEntityTypeIsOptionalAndAcceptsOnlyKnownValues()
    {
        Assert.True(_validator.Validate(Valid).IsValid);
        var mapping = JsonSerializer.Deserialize<ProductMapping>(
            """{"entityType":"course","price":"price","defaultCurrency":"USD"}""", JsonSerializerOptions.Web)!;
        Assert.Equal(CatalogEntityType.Course, mapping.EntityType);
        Assert.True(_validator.Validate(Valid with { Mapping = mapping }).IsValid);
        var invalid = Valid with { Mapping = mapping with { EntityType = (CatalogEntityType)999 } };
        Assert.Contains(_validator.Validate(invalid).Errors, error => error.PropertyName == "Mapping.EntityType");
    }

    [Theory]
    [InlineData("http://shop.example")]
    [InlineData("https://localhost:7249")]
    [InlineData("https://sub.localhost")]
    [InlineData("https://foo.internal")]
    [InlineData("https://metadata.google.internal")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://2130706433")]
    [InlineData("https://0x7f000001")]
    [InlineData("https://[::1]")]
    [InlineData("https://[::ffff:127.0.0.1]")]
    [InlineData("https://169.254.169.254")]
    [InlineData("https://100.100.100.200")]
    [InlineData("https://168.63.129.16")]
    [InlineData("https://10.0.0.1")]
    [InlineData("https://192.168.1.1")]
    [InlineData("https://172.16.1.1")]
    [InlineData("https://user:password@shop.example")]
    [InlineData("https://shop.example/products")]
    [InlineData("https://shop.example/?secret=value")]
    [InlineData("https://shop.example/#hash")]
    [InlineData("https://shop.example\\@evil.example")]
    public void UnsafeOriginsAreRejected(string url) =>
        Assert.False(_validator.Validate(Valid with { BaseUrl = url }).IsValid);

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("100.64.0.1")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::ffff:192.168.0.1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::2")]
    [InlineData("fd00:ec2::254")]
    [InlineData("64:ff9b::7f00:1")]
    [InlineData("2002:7f00:1::")]
    [InlineData("2001:db8::1")]
    [InlineData("ff02::1")]
    public void NonpublicResolvedAddressesAreRejected(string address) =>
        Assert.False(MerchantEndpoint.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("https://store.example")]
    [InlineData("https://example.com:8443/")]
    [InlineData("https://8.8.8.8")]
    [InlineData("https://[2606:4700:4700::1111]")]
    public void PublicOriginsAreAllowed(string url) =>
        Assert.True(_validator.Validate(Valid with { BaseUrl = url }).IsValid);

    [Theory]
    [InlineData("https://elsewhere.example")]
    [InlineData("//evil.example/path")]
    [InlineData("/catalog?key=secret")]
    [InlineData("/path#fragment")]
    [InlineData("/%2e%2e/unsafe")]
    [InlineData("/catalog/../secret")]
    [InlineData("/\\evil.example")]
    [InlineData("/\r\nhost")]
    public void PathsCannotOverrideTheOriginOrInjectParameters(string path) =>
        Assert.False(_validator.Validate(Valid with { ProductsPath = path }).IsValid);

    [Theory]
    [InlineData("Host")]
    [InlineData("Authorization")]
    [InlineData("X-Forwarded-Host")]
    [InlineData("Cookie")]
    [InlineData("Content-Length")]
    [InlineData("X-HTTP-Method-Override")]
    [InlineData("X-Api-Key\r\nInjected: yes")]
    public void HeaderRestrictionsRejectTransportHeaders(string header) =>
        Assert.False(_validator.Validate(Valid with
        {
            Authentication = new() { Type = CatalogAuthenticationType.ApiKey, HeaderName = header, Value = "secret" }
        }).IsValid);

    [Fact]
    public void CursorTokensCanUseConventionalNamesButNeverAccessCredentials()
    {
        var pagination = new CatalogPagination
        {
            Type = CatalogPaginationType.Cursor,
            CursorParameter = "page_token",
            NextCursorPath = "nextPageToken"
        };
        Assert.True(_validator.Validate(Valid with { Pagination = pagination }).IsValid);
        Assert.False(_validator.Validate(Valid with { Pagination = pagination with { CursorParameter = "access_token" } }).IsValid);
    }

    [Fact]
    public void InvalidConfigurationReportsFieldNamesWithoutValues()
    {
        var result = _validator.Validate(Valid with
        {
            ProductDetailPath = "/details",
            SyncIntervalMinutes = 4,
            Authentication = new() { Type = CatalogAuthenticationType.Bearer, Value = "my-secret\r\n" },
            Pagination = new() { Type = CatalogPaginationType.Cursor, PageSize = 0 },
            QueryParameters = new() { Search = "cursor", Category = "api_key", Brand = "hello&other=1" },
            Mapping = new() { Price = "data[?]", DefaultCurrency = "AB", Variant = new() { ExternalId = "" } }
        });
        var fields = result.Errors.Select(e => e.PropertyName).ToList();
        foreach (var name in new[] { "ProductDetailPath", "SyncIntervalMinutes", "Authentication.Value",
            "Pagination.NextCursorPath", "Pagination.PageSize", "QueryParameters.Search", "QueryParameters.Category",
            "QueryParameters.Brand", "Mapping.Price", "Mapping.DefaultCurrency", "Mapping.VariantsPath", "Mapping.Variant.ExternalId" })
            Assert.Contains(name, fields);
        Assert.DoesNotContain("my-secret", result.ToString());
    }

    [Fact]
    public void ReadPathsHandleIndicesAndMissingValuesWithoutEvaluatingExpressions()
    {
        var root = JsonSerializer.Deserialize<JsonElement>("""{"items":[{"images":[{"url":"photo"}]}]}""");
        Assert.Equal("photo", CatalogJsonPath.Read(root, "items[0].images[0].url").GetString());
        Assert.Equal(JsonValueKind.Undefined, CatalogJsonPath.Read(root, "items[1].name").ValueKind);
        Assert.False(CatalogJsonPath.IsValid("items[*].name"));
        Assert.False(CatalogJsonPath.IsValid("items[-1].name"));
        Assert.False(CatalogJsonPath.IsValid("..name"));
    }

    [Fact]
    public void VerificationAndFilterBoundsAreEnforced()
    {
        var validator = new VerifyCatalogValidator();
        Assert.False(validator.Validate(new VerifyCatalogRequest([])).IsValid);
        Assert.False(validator.Validate(new VerifyCatalogRequest([new(Guid.Empty)])).IsValid);
        Assert.False(validator.Validate(new VerifyCatalogRequest(Enumerable.Repeat(new VerifyCatalogItem(Guid.NewGuid()), 6).ToList())).IsValid);
        Assert.False(new CatalogSearchValidator().Validate(new CatalogSearch { MinPrice = 100, MaxPrice = 20, PageSize = 101 }).IsValid);
    }
}
