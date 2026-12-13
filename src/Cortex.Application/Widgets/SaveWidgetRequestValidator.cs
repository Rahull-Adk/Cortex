using FluentValidation;

namespace Cortex.Application.Widgets;

public sealed class SaveWidgetRequestValidator : AbstractValidator<SaveWidgetRequest>
{
    public SaveWidgetRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Greeting).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.PrimaryColor).NotEmpty().Matches("^#[0-9a-fA-F]{6}$");
        RuleFor(x => x.Position).Must(x => x is "left" or "right")
            .WithMessage("Position must be left or right.");
        RuleFor(x => x.AllowedOrigins).NotNull().Must(x => x is { Length: >= 1 and <= 20 })
            .WithMessage("Provide between 1 and 20 exact origins.");
        RuleForEach(x => x.AllowedOrigins).Must(WidgetOrigin.IsValid)
            .WithMessage("Use an exact HTTPS origin, e.g. https://example.com; HTTP is allowed only for localhost development.");
    }
}

public static class WidgetOrigin
{
    public static bool IsValid(string? value) =>
        value is { Length: <= 2048 } && value == value.Trim() &&
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)) &&
        !string.IsNullOrEmpty(uri.Host) && uri.UserInfo.Length == 0 &&
        uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        !value.Contains('\\') && !value.Contains('*');

    public static string Normalize(string value) => new Uri(value).GetLeftPart(UriPartial.Authority);
}