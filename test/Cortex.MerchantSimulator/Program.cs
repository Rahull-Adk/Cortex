using System.Net;

var builder = WebApplication.CreateBuilder(args);
if (!builder.Environment.IsDevelopment())
    throw new InvalidOperationException("This simulator only runs in Development.");

builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 7249, endpoint => endpoint.UseHttps()));
var app = builder.Build();
var merchant = app.Configuration.GetSection("Merchant");

app.Use(async (context, next) =>
{
    if (merchant.GetValue<bool>("Offline"))
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return;
    }
    var headers = context.Request.Headers;
    var credential = merchant["Credential"];
    var allowed = merchant["Authentication"] switch
    {
        "None" => true,
        "ApiKey" => !string.IsNullOrEmpty(credential) && headers["X-API-Key"] == credential,
        "Bearer" => !string.IsNullOrEmpty(credential) && headers.Authorization == "Bearer " + credential,
        _ => false
    };
    if (!allowed) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    else await next();
});

Product[] Products() => merchant.GetSection("Products").Get<Product[]>() ?? [];

app.MapGet("/products", (string? q, string? category, string? color, decimal? maxPrice, int page = 1, int limit = 100) =>
{
    if (page is < 1 or > 100_000 || limit is < 1 or > 1000) return Results.BadRequest();
    var products = Products().Where(p =>
        (q == null || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) &&
        (category == null || p.Category.Equals(category, StringComparison.OrdinalIgnoreCase)) &&
        (color == null || p.Variants.Any(v => v.Color == color)) &&
        (maxPrice == null || p.Price <= maxPrice)).Skip((page - 1) * limit).Take(limit);
    return Results.Ok(new { products });
});

app.MapGet("/products/{id}", (string id) => Products().FirstOrDefault(p => p.Id == id) is { } product
    ? Results.Ok(new { product }) : Results.NotFound());
app.MapGet("/feed.json", () => Products());
app.Run();

internal sealed class Product
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Url { get; init; } = "";
    public decimal Price { get; init; }
    public string Currency { get; init; } = "USD";
    public int? Stock { get; init; }
    public string Category { get; init; } = "";
    public string Brand { get; init; } = "";
    public Variant[] Variants { get; init; } = [];
}

internal sealed record Variant(string Id, string Sku, string Color, string Size, int? Stock);
