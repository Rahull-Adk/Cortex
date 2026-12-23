using Cortex.Domain.Enums;

namespace Cortex.Domain.Entities;

public sealed class CatalogIntegration
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid OrganizationId { get; init; }
    public required string Name { get; init; }
    public CatalogSourceType SourceType { get; init; }
    public required string BaseUrl { get; init; }
    public required string ProductsPath { get; init; }
    public string? ProductDetailPath { get; init; }
    public CatalogAuthenticationType AuthenticationType { get; init; }
    public string? EncryptedCredentials { get; init; }
    public required string Configuration { get; init; }
    public int SyncIntervalMinutes { get; init; }
    public bool IsEnabled { get; init; }

    // A new version fences any in-flight download, including across disable/re-enable.
    public Guid Version { get; init; } = Guid.NewGuid();
    public DateTime? LastSuccessfulSyncAt { get; set; }
    public DateTime? NextSyncAt { get; set; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}
