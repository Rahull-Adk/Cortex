using System.Globalization;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;

namespace Cortex.Infrastructure.Catalog;

internal static class MerchantRequestUri
{
    public static Uri? Build(CatalogIntegration integration, CatalogConfiguration configuration,
        MerchantPageRequest? request, string? externalId, bool simulator)
    {
        if (!MerchantEndpoint.TryOrigin(integration.BaseUrl, simulator, out var origin)) return null;
        var path = integration.ProductsPath;
        if (externalId != null)
        {
            if (externalId is "" or "." or ".." || externalId.Length > 256 ||
                !MerchantEndpoint.ValidPath(integration.ProductDetailPath, true)) return null;
            path = integration.ProductDetailPath!.Replace("{id}", Uri.EscapeDataString(externalId), StringComparison.Ordinal);
        }
        else if (!MerchantEndpoint.ValidPath(path)) return null;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool Add(string? key, string? value)
        {
            if (value == null) return true;
            if (!MerchantEndpoint.ValidParameter(key) || value.Length > 1024 || value.Any(char.IsControl)) return false;
            return values.TryAdd(key!, value);
        }

        var pagination = configuration.Pagination;
        if (request != null)
        {
            if (request.Offset < 0 || request.Offset > 100_000) return null;
            if (pagination.Type == CatalogPaginationType.Page &&
                !Add(pagination.PageParameter, (pagination.FirstPage + request.Offset).ToString(CultureInfo.InvariantCulture))) return null;
            if (pagination.Type == CatalogPaginationType.Cursor && !Add(pagination.CursorParameter, request.Cursor)) return null;
            if (pagination.Type != CatalogPaginationType.None && pagination.PageSizeParameter != null &&
                !Add(pagination.PageSizeParameter, (request.Search?.PageSize ?? pagination.PageSize)?.ToString(CultureInfo.InvariantCulture)))
                return null;
        }

        if (request?.Search is { } s)
        {
            var q = configuration.QueryParameters;
            if (!Add(q.Search, s.Search) || !Add(q.Category, s.Category) || !Add(q.Brand, s.Brand) ||
                !Add(q.MinPrice, s.MinPrice?.ToString(CultureInfo.InvariantCulture)) ||
                !Add(q.MaxPrice, s.MaxPrice?.ToString(CultureInfo.InvariantCulture)) ||
                !Add(q.Currency, s.Currency) || !Add(q.InStock, s.InStock?.ToString().ToLowerInvariant())) return null;
            foreach (var (attribute, value) in s.Attributes)
            {
                var key = q.Attributes?.FirstOrDefault(pair => pair.Key.Equals(attribute, StringComparison.OrdinalIgnoreCase)).Value;
                if (!Add(key, value)) return null;
            }
        }

        var query = values.Count == 0 ? "" : "?" + string.Join('&', values.Select(pair =>
            pair.Key + "=" + Uri.EscapeDataString(pair.Value)));
        if (query.Length > 8192 || !Uri.TryCreate(origin + path + query, UriKind.Absolute, out var uri) ||
            uri.GetLeftPart(UriPartial.Authority) != origin || uri.Fragment.Length > 0) return null;
        return uri;
    }
}
