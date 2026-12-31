using Cortex.Application.Catalog.Contracts;
using Cortex.Domain.Enums;
using FluentValidation;

namespace Cortex.Application.Catalog.Validators;

public sealed class CatalogConnectionValidator : AbstractValidator<CatalogConnectionRequest>
{
    public CatalogConnectionValidator(CatalogOptions options)
    {
        RuleFor(x => x.BaseUrl).Must(value => MerchantEndpoint.TryOrigin(value, options.DevelopmentSimulator, out _))
            .WithMessage("Enter a public HTTPS origin without a path, query or credentials.");
        RuleFor(x => x.ProductsPath).Must(path => MerchantEndpoint.ValidPath(path))
            .WithMessage("Use a path starting with / and configure query parameters separately.");
        RuleFor(x => x).Custom((request, context) =>
        {
            var auth = request.Authentication;
            if (auth is null) return;
            if (!Enum.IsDefined(auth.Type)) context.AddFailure("Authentication.Type", "Unknown authentication type.");
            if (auth.Type == CatalogAuthenticationType.ApiKey && (auth.Value != null || auth.HeaderName != null) &&
                !MerchantEndpoint.ValidHeader(auth.HeaderName))
                context.AddFailure("Authentication.HeaderName", "Use an API key header such as X-API-Key.");
            if (auth.Type != CatalogAuthenticationType.ApiKey && auth.HeaderName != null)
                context.AddFailure("Authentication.HeaderName", "Only API keys accept a custom header.");
            if (auth.Value != null && (auth.Type == CatalogAuthenticationType.None ||
                auth.Value.Length is < 1 or > 4096 || !auth.Value.All(c => c is >= '!' and <= '~')))
                context.AddFailure("Authentication.Value", "Supply a valid read-only credential or omit this field.");
        });
        When(x => x.Pagination != null, () =>
        {
            RuleFor(x => x.Pagination!.Type).IsInEnum();
            RuleFor(x => x.Pagination!.PageSize).InclusiveBetween(1, 1000);
            RuleFor(x => x.Pagination!.FirstPage).InclusiveBetween(0, 1);
            RuleFor(x => x.Pagination!.PageParameter).Must(MerchantEndpoint.ValidParameter)
                .When(x => x.Pagination!.Type != CatalogPaginationType.Page);
            RuleFor(x => x.Pagination!.CursorParameter).Must(MerchantEndpoint.ValidParameter)
                .When(x => x.Pagination!.Type != CatalogPaginationType.Cursor);
            RuleFor(x => x.Pagination!.PageSizeParameter).Must(value => value == null || MerchantEndpoint.ValidParameter(value))
                .When(x => x.Pagination!.Type == CatalogPaginationType.None);
            RuleFor(x => x.Pagination!.NextCursorPath).Must(CatalogJsonPath.IsValid)
                .When(x => x.Pagination!.Type == CatalogPaginationType.Cursor || x.Pagination.NextCursorPath != null)
                .WithMessage("Provide a valid JSON path to the next cursor.");
        });
        RuleFor(x => x).Custom((request, context) =>
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (field, name) in Parameters(request))
                if (!MerchantEndpoint.ValidParameter(name) || !names.Add(name!))
                    context.AddFailure(field, "Use a unique, non-sensitive query parameter name.");
        });
    }

    private static IEnumerable<(string Field, string? Value)> Parameters(CatalogConnectionRequest request)
    {
        if (request.Pagination is { Type: not CatalogPaginationType.None } pagination)
        {
            if (pagination.Type == CatalogPaginationType.Page)
                yield return ("Pagination.PageParameter", pagination.PageParameter);
            else yield return ("Pagination.CursorParameter", pagination.CursorParameter);
            if (pagination.PageSizeParameter != null)
                yield return ("Pagination.PageSizeParameter", pagination.PageSizeParameter);
        }
        if (request is not CatalogIntegrationRequest { QueryParameters: { } q }) yield break;
        if (q.Search != null) yield return ("QueryParameters.Search", q.Search);
        if (q.Category != null) yield return ("QueryParameters.Category", q.Category);
        if (q.Brand != null) yield return ("QueryParameters.Brand", q.Brand);
        if (q.MinPrice != null) yield return ("QueryParameters.MinPrice", q.MinPrice);
        if (q.MaxPrice != null) yield return ("QueryParameters.MaxPrice", q.MaxPrice);
        if (q.Currency != null) yield return ("QueryParameters.Currency", q.Currency);
        if (q.InStock != null) yield return ("QueryParameters.InStock", q.InStock);
        if (q.Attributes != null)
            foreach (var name in q.Attributes.Values) yield return ("QueryParameters.Attributes", name);
    }
}

public sealed class CatalogIntegrationValidator : AbstractValidator<CatalogIntegrationRequest>
{
    public CatalogIntegrationValidator(CatalogOptions options)
    {
        Include(new CatalogConnectionValidator(options));
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120).Must(s => s == null || !s.Any(char.IsControl));
        RuleFor(x => x.SourceType).IsInEnum();
        RuleFor(x => x.ProductDetailPath).Must(path => path == null || MerchantEndpoint.ValidPath(path, true))
            .WithMessage("Use a relative path with one {id} placeholder.");
        RuleFor(x => x.SyncIntervalMinutes).InclusiveBetween(options.MinimumSyncIntervalMinutes, 10080);
        RuleFor(x => x.Mapping).NotNull();
        RuleFor(x => x.Mapping.EntityType).IsInEnum().When(x => x.Mapping != null);
        RuleFor(x => x).Custom((request, context) =>
        {
            if (request.Mapping is not { } map) return;
            void Path(string field, string? value, bool required = false)
            {
                if ((required || value != null) && !CatalogJsonPath.IsValid(value))
                    context.AddFailure("Mapping." + field, "Use a JSON field path such as pricing.amount or images[0].url.");
            }

            void Offer(OfferMapping offer, string prefix)
            {
                Path(prefix + "ExternalId", offer.ExternalId, true);
                Path(prefix + "Price", offer.Price);
                Path(prefix + "Currency", offer.Currency);
                Path(prefix + "StockQuantity", offer.StockQuantity);
                Path(prefix + "IsAvailable", offer.IsAvailable);
                if (!ValidAttributeNames(offer.Attributes) ||
                    offer.Attributes?.Values.Any(path => !CatalogJsonPath.IsValid(path)) == true)
                    context.AddFailure("Mapping." + prefix + "Attributes", "Use up to 20 unique attribute names and valid paths.");
            }

            Offer(map, "");
            if (map.ItemsPath != "") Path("ItemsPath", map.ItemsPath);
            if (map.DetailPath != "") Path("DetailPath", map.DetailPath);
            Path("Name", map.Name, true);
            Path("Description", map.Description);
            if (!CatalogJsonPath.IsValid(map.ProductUrl) && !MerchantEndpoint.ValidPath(map.ProductUrl, detail: true))
                context.AddFailure("Mapping.ProductUrl", "Map a URL field or enter a storefront path such as /products/{id}.");
            Path("ImageUrl", map.ImageUrl);
            Path("Category", map.Category);
            Path("Brand", map.Brand);
            Path("VariantsPath", map.VariantsPath, map.Variant != null);
            if (map.Variant != null)
            {
                Offer(map.Variant, "Variant.");
                Path("Variant.Sku", map.Variant.Sku);
            }

            if (map.Price == null && map.Variant?.Price == null)
                context.AddFailure("Mapping.Price", "Map a product or variant price.");
            if (map.Currency == null && map.DefaultCurrency == null && map.Variant?.Currency == null)
                context.AddFailure("Mapping.Currency", "Map a currency or set a default currency.");
            if (map.DefaultCurrency != null && !ValidCurrency(map.DefaultCurrency))
                context.AddFailure("Mapping.DefaultCurrency", "Use a three-letter currency code.");
            if (!ValidAttributeNames(request.QueryParameters?.Attributes))
                context.AddFailure("QueryParameters.Attributes", "Use up to 20 unique attribute names.");
        });
    }

    public static bool ValidCurrency(string? value) => value?.Length == 3 && value.All(char.IsAsciiLetter);

    public static bool ValidAttributeNames(Dictionary<string, string>? attributes) =>
        attributes == null || (attributes.Count <= 20 &&
            attributes.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == attributes.Count &&
            attributes.Keys.All(key => key.Length is > 0 and <= 64 &&
                char.IsAsciiLetter(key[0]) && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')));
}

public sealed class CatalogSearchValidator : AbstractValidator<CatalogSearch>
{
    public CatalogSearchValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.MinPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MaxPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.MaxPrice).GreaterThanOrEqualTo(x => x.MinPrice)
            .When(x => x.MinPrice.HasValue && x.MaxPrice.HasValue);
        RuleFor(x => x.Currency).Must(s => s == null || CatalogIntegrationValidator.ValidCurrency(s))
            .WithMessage("Use a three-letter currency code.");
        RuleFor(x => x.Search).MaximumLength(256).Must(PlainText);
        RuleFor(x => x.Category).MaximumLength(256).Must(PlainText);
        RuleFor(x => x.Brand).MaximumLength(256).Must(PlainText);
        RuleFor(x => x.Attributes).Must(attributes => attributes != null &&
            CatalogIntegrationValidator.ValidAttributeNames(attributes) &&
            attributes.Values.All(v => !string.IsNullOrWhiteSpace(v) && v.Length <= 256 && !v.Any(char.IsControl)))
            .WithMessage("Use up to 20 attributes with values of 1 to 256 characters.");
    }

    private static bool PlainText(string? value) => value == null || !value.Any(char.IsControl);
}

public sealed class VerifyCatalogValidator : AbstractValidator<VerifyCatalogRequest>
{
    public VerifyCatalogValidator()
    {
        RuleFor(x => x.Items).Must(items => items?.Count is >= 1 and <= 5 &&
            items.All(i => i != null && i.ProductId != Guid.Empty && i.VariantId != Guid.Empty))
            .WithMessage("Select between one and five products or variants by their Cortex IDs.");
    }
}
