using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Cortex.Application.Subscriptions;

public class EntitlementService
{
    private readonly IOrganizationSubscriptionRepository _subscriptions;
    private readonly IUsageRepository _usage;
    private readonly TimeProvider _clock;
    private readonly ILogger<EntitlementService> _logger;

    public EntitlementService(
        IOrganizationSubscriptionRepository subscriptions,
        IUsageRepository usage,
        TimeProvider clock,
        ILogger<EntitlementService> logger)
    {
        _logger = logger;
        _subscriptions = subscriptions;
        _usage = usage;
        _clock = clock;
    }

    public async Task<Result> CheckIngestionAsync(Guid organizationId, CancellationToken ct = default)
    {
        var access = await FindPaidAsync(organizationId, "knowledge ingestion", ct);
        return access.IsFailure ? access.Error : Result.Success();
    }

    public async Task<Result> TryReserveUploadAsync(Guid organizationId, long bytes, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);

        var access = await FindPaidAsync(organizationId, "document upload", ct);
        if (access.IsFailure)
            return access.Error;

        var plan = access.Value.Plan;
        if (await _usage.TryReserveStorageAsync(organizationId, bytes, plan.MaxDocuments, plan.MaxStorageBytes, ct))
            return Result.Success();

        var used = await _usage.GetStorageAsync(organizationId, ct);
        if (used.DocumentCount >= plan.MaxDocuments)
        {
            _logger.QuotaExceeded(organizationId, "document upload", "document");
            return SubscriptionErrors.DocumentQuotaExceeded;
        }

        _logger.QuotaExceeded(organizationId, "document upload", "storage");
        return SubscriptionErrors.StorageQuotaExceeded;
    }

    // Deleting knowledge is never gated, so this works without a subscription.
    public Task ReleaseUploadAsync(Guid organizationId, long bytes, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        return _usage.ReleaseStorageAsync(organizationId, bytes, ct);
    }

    internal async Task<Result<T>> GenerateAiAnswerAsync<T>(Guid organizationId, Func<Task<Result<T>>> generate,
        CancellationToken ct)
    {
        var charge = await TryConsumeAiAnswerAsync(organizationId, ct);
        if (charge.IsFailure) return charge.Error;
        var completed = false;
        try
        {
            var result = await generate();
            completed = result.IsSuccess;
            return result;
        }
        finally
        {
            if (!completed) await RefundAiAnswerAsync(organizationId, CancellationToken.None);
        }
    }

    // Reserve before generating, then call RefundAiAnswerAsync if no answer was completed.
    public async Task<Result> TryConsumeAiAnswerAsync(Guid organizationId, CancellationToken ct = default)
    {
        var access = await FindPaidAsync(organizationId, "AI answer", ct);
        if (access.IsFailure)
            return access.Error;

        var subscription = access.Value;
        var (periodStart, periodEnd) = UsagePeriod(subscription);

        if (await _usage.TryConsumeAiAnswerAsync(
            organizationId, periodStart, periodEnd, subscription.Plan.AiAnswersPerPeriod, ct))
        {
            return Result.Success();
        }

        _logger.QuotaExceeded(organizationId, "AI answer", "AI answer");
        return SubscriptionErrors.AiAnswerQuotaExceeded;
    }

    public async Task RefundAiAnswerAsync(Guid organizationId, CancellationToken ct = default)
    {
        var subscription = await _subscriptions.FindByOrganizationAsync(organizationId, ct);
        if (subscription is null)
            return;

        await _usage.RefundAiAnswerAsync(organizationId, UsagePeriod(subscription).Start, ct);
    }

    internal static (DateTime Start, DateTime End) UsagePeriod(OrganizationSubscription subscription)
    {
        var start = subscription.CurrentPeriodStart ?? subscription.CreatedAt;
        return (start, subscription.CurrentPeriodEnd ?? start.AddMonths(1));
    }

    private async Task<Result<OrganizationSubscription>> FindPaidAsync(
        Guid organizationId, string feature, CancellationToken ct)
    {
        var subscription = await _subscriptions.FindByOrganizationAsync(organizationId, ct);
        if (subscription is null || !subscription.HasPaidAccess(_clock.GetUtcNow().UtcDateTime))
        {
            _logger.SubscriptionRequired(organizationId, feature);
            return SubscriptionErrors.SubscriptionRequired;
        }

        return subscription;
    }
}
