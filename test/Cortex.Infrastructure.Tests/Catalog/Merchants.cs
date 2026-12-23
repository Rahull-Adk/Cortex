using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Cortex.Application.Catalog.Contracts;
using Cortex.Domain.Enums;

namespace Cortex.Infrastructure.Tests.Catalog;

internal static class Merchants
{
    public const string Secret = "read-only-demo-key";
    public const string AProduct = """
        {
          "id":101,"name":"Running Shoes","description":"Road shoes","category":"Shoes","brand":"Run",
          "url":"https://shop.example/shoes","images":[{"url":"https://shop.example/red.jpg"}],
          "price":"120.00","stock":8,"fabric":"mesh",
          "variants":[
            {"id":"R42","sku":"SH-R42","price":120,"stock":8,"color":"red","size":42},
            {"id":"B41","sku":"SH-B41","price":90,"stock":0,"color":"blue","size":41}
          ]
        }
        """;

    public const string ASecond = """
        {"id":102,"name":"Trail Hat","price":15,"url":"https://shop.example/hat","variants":[]}
        """;

    public static string APage(params string[] products) =>
        "{\"products\":[" + string.Join(",", products) + "]}";

    public static string ADetail(string product) => "{\"product\":" + product + "}";

    public static CatalogIntegrationRequest A => new()
    {
        Name = "Merchant A",
        BaseUrl = "https://shop.example",
        ProductsPath = "/products",
        ProductDetailPath = "/products/{id}",
        Authentication = new() { Type = CatalogAuthenticationType.ApiKey, HeaderName = "X-API-Key", Value = Secret },
        Pagination = new() { Type = CatalogPaginationType.Page, PageSize = 2 },
        QueryParameters = new() { Search = "search", MaxPrice = "max_price", Attributes = new() { ["color"] = "colour" } },
        Mapping = new()
        {
            ItemsPath = "products",
            DetailPath = "product",
            Price = "price",
            DefaultCurrency = "usd",
            Description = "description",
            ImageUrl = "images[0].url",
            Category = "category",
            Brand = "brand",
            StockQuantity = "stock",
            Attributes = new() { ["material"] = "fabric" },
            VariantsPath = "variants",
            Variant = new()
            {
                Sku = "sku",
                Price = "price",
                StockQuantity = "stock",
                Attributes = new() { ["color"] = "color", ["size"] = "size" }
            }
        }
    };

    public const string BPage = """
        {"data":{"items":[{"sku":"101","title":"Running Shoes","link":"https://shop.example/shoes",
          "pricing":{"amount":120,"currency":"USD"},"inventory":{"available":true}}],"next":"page=2&x=1"}}
        """;
    public const string BLast = """
        {"data":{"items":[{"sku":"102","title":"Trail Hat","link":"https://shop.example/hat",
          "pricing":{"amount":"15.00","currency":"usd"},"inventory":{"available":false}}],"next":null}}
        """;

    public static CatalogIntegrationRequest B => new()
    {
        Name = "Merchant B",
        BaseUrl = "https://public.example",
        ProductsPath = "/items",
        Pagination = new() { Type = CatalogPaginationType.Cursor, NextCursorPath = "data.next" },
        QueryParameters = new() { Search = "q" },
        Mapping = new()
        {
            ItemsPath = "data.items",
            ExternalId = "sku",
            Name = "title",
            ProductUrl = "link",
            Price = "pricing.amount",
            Currency = "pricing.currency",
            IsAvailable = "inventory.available"
        }
    };

    public static CatalogIntegrationRequest Feed => new()
    {
        Name = "Product export",
        SourceType = CatalogSourceType.JsonFeed,
        BaseUrl = "https://feed.example",
        ProductsPath = "/feed.json",
        Mapping = new() { Price = "price", DefaultCurrency = "EUR" }
    };

    public static HttpResponseMessage Json(string value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(value, Encoding.UTF8, "application/json") };
}

internal sealed class MerchantHandler : HttpMessageHandler
{
    public ConcurrentQueue<Uri> Requests { get; } = new();
    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => Merchants.Json("[]");
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? RespondAsync { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https", request.RequestUri!.Scheme);
        Requests.Enqueue(request.RequestUri);
        return RespondAsync?.Invoke(request, cancellationToken) ?? Task.FromResult(Respond(request));
    }
}
