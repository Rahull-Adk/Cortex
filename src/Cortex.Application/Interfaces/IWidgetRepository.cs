using Cortex.Domain.Entities;

namespace Cortex.Application.Interfaces;

public interface IWidgetRepository
{
    Task<Widget?> FindByOrganizationAsync(Guid organizationId, CancellationToken ct = default);
    Task<Widget?> FindActiveByPublicIdAsync(string publicId, CancellationToken ct = default);
    void Add(Widget widget);
}