using System.Globalization;
using System.Text.Json;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Catalog.Validators;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using static Cortex.Application.Catalog.CatalogJsonPath;

namespace Cortex.Infrastructure.Catalog;

public sealed class ProductJsonMapper(CatalogOptions options)
{
    private static readonly VariantMapping DefaultVariant = new()
    {
        Sku = "sku",
        Price = "price",
        Currency = "currency",
        StockQuantity = "stockQuantity",
        IsAvailable = "isAvailable"
    };

    public Result<MerchantPage> MapPage(JsonElement root, CatalogConfiguration configuration, int limit, int bytes, string storeOrigin)
    {
        var map = configuration.Mapping;
        var items = string.IsNullOrEmpty(map.ItemsPath) ? root : Read(root, map.ItemsPath);
        if (items.ValueKind != JsonValueKind.Array) return CatalogErrors.Mapping;

        string? cursor = null;
        if (configuration.Pagination.Type == CatalogPaginationType.Cursor)
        {
            var value = Read(root, configuration.Pagination.NextCursorPath);
            // An absent field can mean the response contract changed. Only an explicit end marker is safe.
            if (value.ValueKind is not (JsonValueKind.Null or JsonValueKind.String or JsonValueKind.Number))
                return CatalogErrors.Cursor;
            cursor = Scalar(value);
            if (cursor is { Length: > 1024 } || cursor?.Any(char.IsControl) == true) return CatalogErrors.InvalidResponse;
            if (string.IsNullOrEmpty(cursor)) cursor = null;
        }

        var errors = new List<CatalogMappingError>();
        var products = new List<CatalogProduct>();
        int count = 0, variants = 0;
        foreach (var item in items.EnumerateArray())
        {
            if (count == limit) break;
            try
            {
                var product = MapProduct(item, map, storeOrigin);
                variants += product.Variants.Count;
                if (variants > options.MaxVariantsPerRun) return CatalogErrors.TooLarge;
                products.Add(product);
            }
            catch (MappingException ex)
            {
                if (errors.Count < 20) errors.Add(new(count, ex.Field, ex.Message));
            }
            count++;
        }

        return new MerchantPage(products, items.GetArrayLength(), count - products.Count, errors, cursor, bytes);
    }

    public Result<CatalogProduct> MapDetail(JsonElement root, ProductMapping mapping, string expectedId, string storeOrigin)
    {
        var item = string.IsNullOrEmpty(mapping.DetailPath) ? root : Read(root, mapping.DetailPath);
        try
        {
            var product = MapProduct(item, mapping, storeOrigin);
            return product.ExternalId == expectedId ? product : CatalogErrors.InvalidResponse;
        }
        catch (MappingException) { return CatalogErrors.InvalidResponse; }
    }

    private CatalogProduct MapProduct(JsonElement item, ProductMapping map, string storeOrigin)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new MappingException("itemsPath", "Expected a product object.");
        var id = Required(item, map.ExternalId, "externalId", 256);
        var name = Required(item, map.Name, "name", 500);
        var url = MerchantEndpoint.ValidPath(map.ProductUrl, detail: true)
            ? storeOrigin.TrimEnd('/') + map.ProductUrl.Replace("{id}", Uri.EscapeDataString(id), StringComparison.Ordinal)
            : Required(item, map.ProductUrl, "productUrl", 2048);
        if (url.Length > 2048 || !ValidUrl(url)) throw new MappingException("productUrl", "Expected an absolute HTTP or HTTPS product URL.");

        var price = Price(item, map.Price, "price");
        var currency = Currency(item, map.Currency, map.DefaultCurrency, "currency");
        if (price != null && currency == null) throw new MappingException("currency", "Missing product currency.");
        var (quantity, available) = Inventory(item, map, "");
        var variants = Variants(item, map, price, currency);
        if (price == null && variants.Count == 0)
            throw new MappingException("price", "Expected a usable product or variant price.");

        var image = Optional(item, map.ImageUrl, 2048);
        return new CatalogProduct
        {
            ExternalId = id,
            Name = name,
            ProductUrl = url,
            ImageUrl = ValidUrl(image) ? image : null,
            Description = Optional(item, map.Description, 8192),
            Category = Optional(item, map.Category, 256),
            Brand = Optional(item, map.Brand, 256),
            Price = price,
            Currency = currency,
            StockQuantity = quantity,
            IsAvailable = available,
            Attributes = Attributes(item, map),
            Variants = variants
        };
    }

    private List<CatalogProductVariant> Variants(JsonElement product, ProductMapping map, decimal? price, string? currency)
    {
        var items = Read(product, map.VariantsPath);
        if (Missing(items)) return [];
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > options.MaxVariantsPerProduct)
            throw new MappingException("variantsPath", "Expected a variant array within the configured size limit.");

        var mapping = map.Variant ?? DefaultVariant;
        var variants = new List<CatalogProductVariant>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items.EnumerateArray())
        {
            var id = Required(item, mapping.ExternalId, "variant.externalId", 256);
            if (!ids.Add(id)) throw new MappingException("variant.externalId", "Duplicate variant ID.");
            var ownPrice = Price(item, mapping.Price, "variant.price");
            var variantPrice = ownPrice ?? price;
            var variantCurrency = Currency(item, mapping.Currency, currency, "variant.currency");
            if (variantPrice == null || variantCurrency == null || ownPrice == null && currency != variantCurrency)
                throw new MappingException("variant.price", "Expected a variant price with currency.");
            var (quantity, available) = Inventory(item, mapping, "variant.");
            variants.Add(new CatalogProductVariant
            {
                ExternalId = id,
                Sku = Optional(item, mapping.Sku, 256),
                Price = variantPrice.Value,
                Currency = variantCurrency,
                StockQuantity = quantity,
                IsAvailable = available,
                Attributes = Attributes(item, mapping)
            });
        }
        return variants;
    }

    private static (int? Quantity, bool? Available) Inventory(JsonElement item, OfferMapping map, string prefix)
    {
        int? quantity = null;
        bool? available = null;
        var stock = Read(item, map.StockQuantity);
        if (!Missing(stock))
        {
            var text = Scalar(stock);
            if (bool.TryParse(text, out var boolean)) available = boolean;
            else if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0)
                quantity = value;
            else throw new MappingException(prefix + "stockQuantity", "Expected a non-negative stock quantity or boolean.");
        }
        var flag = Read(item, map.IsAvailable);
        if (!Missing(flag))
        {
            var text = Scalar(flag);
            if (bool.TryParse(text, out var value)) available = value;
            else if (text is "0" or "1") available = text == "1";
            else throw new MappingException(prefix + "isAvailable", "Expected a boolean availability flag.");
        }

        if (quantity.HasValue) available = quantity > 0 && available != false;
        return (quantity, available);
    }

    private static decimal? Price(JsonElement item, string? path, string field)
    {
        var raw = Read(item, path);
        if (Missing(raw)) return null;
        const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowExponent;
        if (!decimal.TryParse(Scalar(raw)?.Trim(), style, CultureInfo.InvariantCulture, out var value) ||
            value is < 0 or >= 1000000000000000m || decimal.Round(value, 4) != value)
            throw new MappingException(field, "Expected a non-negative price with up to four decimal places.");
        return value;
    }

    private static string? Currency(JsonElement item, string? path, string? fallback, string field)
    {
        var raw = Read(item, path);
        var value = Missing(raw) ? fallback : Scalar(raw)?.Trim();
        if (Missing(raw) && fallback == null) return null;
        if (!CatalogIntegrationValidator.ValidCurrency(value))
            throw new MappingException(field, "Expected a three-letter currency code.");
        return value!.ToUpperInvariant();
    }

    private static string Attributes(JsonElement item, OfferMapping mapping)
    {
        // Store the default on the product so a scheduled sync also reindexes existing course feeds.
        var defaultType = mapping switch
        {
            ProductMapping { EntityType: CatalogEntityType.Accommodation } => "hotel",
            ProductMapping { EntityType: { } type } => type.ToString().ToLowerInvariant(),
            ProductMapping { ItemsPath: "courses", DetailPath: "course" } => "course",
            _ => null
        };
        if (defaultType == null && mapping.Attributes is not { Count: > 0 }) return "{}";

        var attributes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (defaultType != null) attributes["entity_type"] = defaultType;
        // Per-item types take precedence in mixed catalogs.
        if (mapping.Attributes != null)
            foreach (var (key, path) in mapping.Attributes)
                if (Optional(item, path, 256) is { } value) attributes[key.ToLowerInvariant()] = value;
        return JsonSerializer.Serialize(attributes);
    }

    private static bool ValidUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.UserInfo.Length == 0 && !string.IsNullOrEmpty(uri.Host) && !value!.Any(char.IsControl);

    private static string Required(JsonElement item, string path, string field, int max)
    {
        var raw = Read(item, path);
        if (raw.ValueKind is not (JsonValueKind.String or JsonValueKind.Number) ||
            Scalar(raw)?.Trim() is not { Length: > 0 } value || value.Length > max || value.Any(char.IsControl) ||
            (field.EndsWith("externalId", StringComparison.Ordinal) && value is "." or ".."))
            throw new MappingException(field, $"Expected a non-empty value up to {max} characters.");
        return value;
    }

    private static string? Optional(JsonElement item, string? path, int max)
    {
        var value = Scalar(Read(item, path))?.Trim();
        return string.IsNullOrEmpty(value) || value.Length > max || value.Contains('\0') ? null : value;
    }

    private static string? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null
    };

    private static bool Missing(JsonElement value) => value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
    private sealed class MappingException(string fieldName, string message) : Exception(message)
    {
        public string Field => fieldName;
    }
}
