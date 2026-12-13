using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cortex.Infrastructure.Repositories;

public sealed class WidgetRepository(CortexDbContext db) : IWidgetRepository
{
    public Task<Widget?> FindByOrganizationAsync(Guid organizationId, CancellationToken ct = default) =>
        db.Widgets.SingleOrDefaultAsync(x => x.OrganizationId == organizationId, ct);

    public Task<Widget?> FindActiveByPublicIdAsync(string publicId, CancellationToken ct = default) =>
        db.Widgets.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == publicId && x.IsEnabled &&
            db.Organizations.Any(o => o.Id == x.OrganizationId && o.IsActive), ct);

    public void Add(Widget widget) => db.Widgets.Add(widget);
}