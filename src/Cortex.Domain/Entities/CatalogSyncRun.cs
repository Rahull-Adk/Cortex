using Cortex.Domain.Enums;

namespace Cortex.Domain.Entities;

public sealed class CatalogSyncRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid IntegrationId { get; init; }
    public required Guid ConfigurationVersion { get; init; }
    public required CatalogSyncTrigger Trigger { get; init; }
    public CatalogSyncStatus Status { get; private set; } = CatalogSyncStatus.Pending;
    public DateTime QueuedAt { get; init; }
    public DateTime? StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public int Imported { get; set; }
    public int Updated { get; set; }
    public int Deactivated { get; set; }
    public int Rejected { get; set; }
    public string? ErrorSummary { get; private set; }
    public Guid? LeaseId { get; private set; }
    public DateTime? LeaseUntil { get; private set; }

    public static CatalogSyncRun Queue(CatalogIntegration integration, CatalogSyncTrigger trigger, DateTime now) =>
        new() { IntegrationId = integration.Id, ConfigurationVersion = integration.Version, Trigger = trigger, QueuedAt = now };

    public void Claim(DateTime now, TimeSpan duration)
    {
        if (Status != CatalogSyncStatus.Pending && !(Status == CatalogSyncStatus.Running && LeaseUntil <= now))
            throw new InvalidOperationException("The synchronization is already claimed or finished.");

        Status = CatalogSyncStatus.Running;
        StartedAt = now;
        LeaseId = Guid.NewGuid();
        LeaseUntil = now + duration;
    }

    public void Finish(CatalogSyncStatus status, DateTime now, string? error)
    {
        if (status is CatalogSyncStatus.Pending or CatalogSyncStatus.Running)
            throw new ArgumentException("A final status is required.", nameof(status));

        Status = status;
        CompletedAt = now;
        ErrorSummary = error;
        LeaseId = null;
        LeaseUntil = null;
    }
}
