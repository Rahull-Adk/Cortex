using Cortex.Application.Authorization;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using FluentValidation;

namespace Cortex.Application.Widgets;

public sealed class WidgetService(IWidgetRepository widgets, IUnitOfWork unitOfWork,
    OrganizationAuthorizer authorizer, IValidator<SaveWidgetRequest> validator)
{
    private static readonly Error NotFound = Error.NotFound("Widget not found.");

    public async Task<Result<WidgetDto>> GetAsync(Guid userId, Guid organizationId, CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.WidgetsManage, ct);
        if (access.IsFailure) return access.Error;
        var widget = await widgets.FindByOrganizationAsync(organizationId, ct);
        return widget is null ? NotFound : Map(widget);
    }

    public async Task<Result<WidgetDto>> SaveAsync(Guid userId, Guid organizationId,
        SaveWidgetRequest request, bool create, CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.WidgetsManage, ct);
        if (access.IsFailure) return access.Error;
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Error.Validation(validation.Errors[0].ErrorMessage);

        var widget = await widgets.FindByOrganizationAsync(organizationId, ct);
        if (create && widget is not null) return Error.Conflict("This organization already has a widget.");
        if (!create && widget is null) return NotFound;
        if (widget is null)
        {
            widget = Widget.Create(organizationId, request.Name, request.Greeting, request.PrimaryColor,
                request.Position, request.AllowedOrigins);
            widgets.Add(widget);
        }
        widget.Update(request.Name, request.Greeting, request.PrimaryColor, request.Position,
            request.AllowedOrigins, request.IsEnabled);
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (UniqueConstraintException)
        {
            unitOfWork.DiscardChanges();
            return Error.Conflict("A widget was created concurrently. Reload and try again.");
        }
        return Map(widget);
    }

    public async Task<Result<WidgetDto>> RotateAsync(Guid userId, Guid organizationId, CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.WidgetsManage, ct);
        if (access.IsFailure) return access.Error;
        var widget = await widgets.FindByOrganizationAsync(organizationId, ct);
        if (widget is null) return NotFound;
        widget.RotatePublicId();
        await unitOfWork.SaveChangesAsync(ct);
        return Map(widget);
    }

    public async Task<Result<PublicWidgetConfig>> GetPublicConfigAsync(string publicId, string? origin,
        CancellationToken ct = default)
    {
        var result = await ResolvePublicAsync(publicId, origin, ct);
        if (result.IsFailure) return result.Error;
        var widget = result.Value;
        return new PublicWidgetConfig(widget.PublicId, widget.Name, widget.Greeting, widget.PrimaryColor, widget.Position);
    }

    internal async Task<Result<Widget>> ResolvePublicAsync(string publicId, string? origin, CancellationToken ct)
    {
        if (publicId.Length > 54) return NotFound;
        var widget = await widgets.FindActiveByPublicIdAsync(publicId, ct);
        if (widget is null) return NotFound;
        if (!WidgetOrigin.IsValid(origin) ||
            !widget.AllowedOrigins.Contains(WidgetOrigin.Normalize(origin!), StringComparer.OrdinalIgnoreCase))
            return Error.Forbidden("This website origin is not allowed to embed the widget.");
        return widget;
    }

    private static WidgetDto Map(Widget widget) => new(widget.Id, widget.PublicId, widget.Name,
        widget.Greeting, widget.PrimaryColor, widget.Position, widget.AllowedOrigins.ToArray(),
        widget.IsEnabled, widget.CreatedAt, widget.UpdatedAt);
}