namespace Cortex.Application.Widgets;

public sealed record SaveWidgetRequest(string Name, string Greeting, string PrimaryColor,
    string Position, string[] AllowedOrigins, bool IsEnabled = true);

public sealed record WidgetDto(Guid Id, string PublicId, string Name, string Greeting,
    string PrimaryColor, string Position, string[] AllowedOrigins, bool IsEnabled,
    DateTime CreatedAt, DateTime UpdatedAt);

public sealed record PublicWidgetConfig(string PublicId, string Name, string Greeting,
    string PrimaryColor, string Position);