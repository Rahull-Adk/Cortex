using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Application.Subscriptions;

namespace Cortex.Application.Widgets;

public sealed class WidgetChatService(WidgetService widgets, EntitlementService entitlements, IWidgetAnswerProvider answers)
{
    public async Task<Result<string>> AnswerAsync(string publicId, string origin, string question, CancellationToken ct)
    {
        var access = await widgets.ResolvePublicAsync(publicId, origin, ct);
        if (access.IsFailure) return access.Error;
        var organizationId = access.Value.OrganizationId;
        var charge = await entitlements.TryConsumeAiAnswerAsync(organizationId, ct);
        if (charge.IsFailure) return charge.Error;
        try
        {
            return await answers.AnswerAsync(organizationId, question, ct);
        }
        catch
        {
            await entitlements.RefundAiAnswerAsync(organizationId, CancellationToken.None);
            throw;
        }
    }
}
