using System.Security.Cryptography;

namespace Cortex.Domain.Entities;

public sealed class Widget
{
    private Widget() { }
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string PublicId { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Greeting { get; private set; } = "";
    public string PrimaryColor { get; private set; } = "";
    public string Position { get; private set; } = "";
    public string[] AllowedOrigins { get; private set; } = [];
    public bool IsEnabled { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public static Widget Create(Guid organizationId, string name, string greeting,
        string primaryColor, string position, string[] allowedOrigins)
    {
        if (organizationId == Guid.Empty) throw new ArgumentException("Organization is required.");
        var widget = new Widget { Id = Guid.NewGuid(), OrganizationId = organizationId, CreatedAt = DateTime.UtcNow };
        widget.RotatePublicId();
        widget.Update(name, greeting, primaryColor, position, allowedOrigins, true);
        return widget;
    }

    public void Update(string name, string greeting, string primaryColor, string position,
        string[] allowedOrigins, bool isEnabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Greeting = greeting.Trim();
        PrimaryColor = primaryColor.ToLowerInvariant();
        Position = position;
        AllowedOrigins = allowedOrigins.Select(x => new Uri(x).GetLeftPart(UriPartial.Authority))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        IsEnabled = isEnabled;
        UpdatedAt = DateTime.UtcNow;
    }

    public void RotatePublicId()
    {
        PublicId = "w_pub_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        UpdatedAt = DateTime.UtcNow;
    }
}