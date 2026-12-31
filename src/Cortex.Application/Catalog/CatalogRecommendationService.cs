using System.Text.Json;
using Cortex.Application.Authorization;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Application.Subscriptions;
using Cortex.Application.Websites;
using Cortex.Domain.Entities;

namespace Cortex.Application.Catalog;

public interface IWidgetRecommendations
{
    Task<Result<WidgetAnswer>?> TryAnswerAsync(Guid organizationId, string question, IReadOnlyList<ChatTurn> history,
        CancellationToken ct, string origin);
}

public sealed class CatalogRecommendationService(ICatalogRepository repository, IRecommendationClient client,
    CatalogProductService products, OrganizationAuthorizer authorizer, EntitlementService entitlements,
    WebsiteService websites) : IWidgetRecommendations
{
    public static readonly Error Unavailable = new(ErrorType.Unavailable,
        "Product recommendations are temporarily unavailable.", "recommendations_unavailable");

    public async Task<Result<CatalogRecommendations>> PreviewAsync(Guid userId, Guid organizationId,
        RecommendationRequest request, CancellationToken ct)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var integration = await repository.FindAsync(organizationId, ct);
        if (integration == null) return CatalogErrors.NotConnected;
        if (!integration.IsEnabled) return CatalogErrors.Disabled;
        if (!request.IsValid())
            return Error.Validation("Provide a question and a count between 1 and 5.");

        return await entitlements.GenerateAiAnswerAsync(organizationId,
            () => RecommendAsync(integration, request.Query.Trim(), request.Count, ct), ct);
    }

    // Widget callers have already resolved an allowed origin and reserved a single answer.
    public async Task<Result<WidgetAnswer>?> TryAnswerAsync(Guid organizationId, string question, IReadOnlyList<ChatTurn> history,
        CancellationToken ct, string origin = "")
    {
        if (!await client.WantsProductsAsync(organizationId, question, history, ct)) return null;
        var integration = await repository.FindAsync(organizationId, ct);
        if (integration is not { IsEnabled: true })
            return await websites.AnswerAsync(organizationId, origin, question, ct);

        var result = await RecommendAsync(integration, question, 3, ct);
        return result.IsFailure ? result.Error : Format(result.Value);
    }

    private static WidgetAnswer Format(CatalogRecommendations result)
    {
        if (result.Items.Count == 0) return new(result.Message!);
        var text = string.Join("\n\n", result.Items.Select((item, i) =>
        {
            var warning = item.Freshness == "stale" ? " (price and availability may have changed)" : "";
            return FormattableString.Invariant($"{i + 1}. {item.Name} — {item.Price:0.####} {item.Currency}{warning}\n{item.ProductUrl}");
        }));
        return new(text, result.Items.Select(item => new ChatRecommendation(item.Name, item.Price,
            item.Currency, item.ProductUrl, item.ImageUrl, Stale: item.Freshness == "stale")).ToArray());
    }

    private async Task<Result<CatalogRecommendations>> RecommendAsync(CatalogIntegration integration,
        string question, int count, CancellationToken ct)
    {
        if (!integration.IsEnabled) return CatalogErrors.Disabled;
        if (await repository.ReadyIndexAsync(integration, ct) is not Guid index) return Unavailable;
        RankedProducts ranked;
        try
        {
            ranked = await client.QueryAsync(integration.OrganizationId, index, question, count, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            return Unavailable;
        }

        // Only ranks cross the AI boundary. Resolve all public offer details from the owned catalog.
        IEnumerable<CatalogProductDto> matches;
        if (integration.ProductDetailPath != null && ranked.ProductIds.Count > 0)
        {
            var request = new VerifyCatalogRequest(ranked.ProductIds.Select(id => new VerifyCatalogItem(id)).ToList());
            var verified = await products.VerifyAsync(integration, request, ct);
            if (verified.IsFailure) return verified.Error;
            matches = verified.Value.Select(x => x.Product).OfType<CatalogProductDto>();
        }
        else
        {
            var stored = (await repository.FindProductsAsync(integration.Id, ranked.ProductIds.ToArray(), ct))
                .ToDictionary(p => p.Id);
            matches = ranked.ProductIds.Where(stored.ContainsKey).Select(id => products.Stored(integration, stored[id]));
        }
        if (!await repository.IsCurrentAsync(integration, ct) || await repository.ReadyIndexAsync(integration, ct) != index)
            return CatalogErrors.Changed;
        var offers = matches.Select(RecommendationOffer.From).OfType<RecommendationOffer>().ToList();
        var message = offers.Count > 0 ? null : string.IsNullOrWhiteSpace(ranked.Message)
            ? "I couldn't find any matching products available right now." : ranked.Message;
        return new CatalogRecommendations(offers, message);
    }
}
