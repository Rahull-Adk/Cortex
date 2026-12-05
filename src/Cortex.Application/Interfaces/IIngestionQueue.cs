namespace Cortex.Application.Interfaces;

public sealed record IngestionJob(
    Guid DocumentId,
    Guid OrganizationId,
    string Key,
    string ContentType,
    long SizeBytes,
    string FileName,
    DateTime QueuedAt);

public interface IIngestionQueue
{
    Task EnqueueAsync(IngestionJob job, CancellationToken ct = default);
}
