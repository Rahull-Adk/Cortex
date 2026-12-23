using System.Text.Json;
using Cortex.Application.Catalog.Contracts;
using Cortex.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Cortex.Infrastructure.Repositories;

public sealed partial class CatalogRepository
{
    private IQueryable<CatalogProduct> Products(Guid integrationId) =>
        db.CatalogProducts.AsNoTracking().Where(p => p.IntegrationId == integrationId && p.IsActive);

    public async Task<IReadOnlyList<CatalogProduct>> FindProductsAsync(Guid integrationId, Guid[] ids, CancellationToken ct) =>
        await Products(integrationId).Where(p => ids.Contains(p.Id))
            .Include(p => p.Variants.Where(v => v.IsActive)).AsSplitQuery().ToListAsync(ct);

    public async Task<IReadOnlyList<CatalogProduct>> MatchProductsAsync(Guid integrationId, string[] externalIds, CancellationToken ct) =>
        await Products(integrationId).Where(p => externalIds.Contains(p.ExternalId))
            .Include(p => p.Variants.Where(v => v.IsActive)).AsSplitQuery().ToListAsync(ct);

    public async Task<CatalogPage<CatalogProduct>> SearchAsync(Guid integrationId, CatalogSearch search, CancellationToken ct)
    {
        var products = Products(integrationId);
        if (!string.IsNullOrWhiteSpace(search.Category))
        {
            var category = Escape(search.Category.Trim());
            products = products.Where(p => EF.Functions.ILike(p.Category!, category));
        }
        if (!string.IsNullOrWhiteSpace(search.Brand))
        {
            var brand = Escape(search.Brand.Trim());
            products = products.Where(p => EF.Functions.ILike(p.Brand!, brand));
        }

        if (!string.IsNullOrWhiteSpace(search.Search) || search.MinPrice != null || search.MaxPrice != null || search.Currency != null ||
            search.InStock != null || search.Attributes.Count > 0)
        {
            // All offer predicates must hold on one row, even if several variants share a product.
            var currency = search.Currency?.ToUpperInvariant();
            var simple = Products(integrationId);
            var variants = db.CatalogProductVariants.Where(v => v.IsActive);
            if (!string.IsNullOrWhiteSpace(search.Search))
            {
                var pattern = "%" + Escape(search.Search.Trim()) + "%";
                var matchingText = simple.Where(p => EF.Functions.ILike(p.Name, pattern) ||
                    EF.Functions.ILike(p.Description!, pattern) || EF.Functions.ILike(p.ExternalId, pattern) ||
                    EF.Functions.ILike(p.Category!, pattern) || EF.Functions.ILike(p.Brand!, pattern));
                simple = matchingText;
                variants = variants.Where(v => EF.Functions.ILike(v.Sku!, pattern) || matchingText.Any(p => p.Id == v.ProductId));
            }
            simple = simple.Where(p =>
                (search.MinPrice == null || p.Price >= search.MinPrice) &&
                (search.MaxPrice == null || p.Price <= search.MaxPrice) &&
                (currency == null || p.Currency == currency) &&
                (search.InStock == null || p.IsAvailable == search.InStock));
            variants = variants.Where(v =>
                (search.MinPrice == null || v.Price >= search.MinPrice) &&
                (search.MaxPrice == null || v.Price <= search.MaxPrice) &&
                (currency == null || v.Currency == currency) &&
                (search.InStock == null || v.IsAvailable == search.InStock));

            foreach (var (name, value) in search.Attributes)
            {
                var key = name.ToLowerInvariant();
                var json = JsonSerializer.Serialize(new Dictionary<string, string> { [key] = value });
                simple = simple.Where(p => EF.Functions.JsonContains(p.Attributes, json));
                var parents = Products(integrationId).Where(p => EF.Functions.JsonContains(p.Attributes, json));
                variants = variants.Where(v => EF.Functions.JsonContains(v.Attributes, json) ||
                    !EF.Functions.JsonExists(v.Attributes, key) && parents.Any(p => p.Id == v.ProductId));
            }

            products = products.Where(p => variants.Any(v => v.ProductId == p.Id) ||
                !p.Variants.Any(v => v.IsActive) && simple.Any(s => s.Id == p.Id));
        }

        var count = await products.CountAsync(ct);
        var items = await products.OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Skip((search.Page - 1) * search.PageSize).Take(search.PageSize)
            .Include(p => p.Variants.Where(v => v.IsActive)).AsSplitQuery().ToListAsync(ct);
        return new(items, search.Page, search.PageSize, count);
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
