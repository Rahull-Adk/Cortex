namespace Cortex.Application.Ingestion;

public enum IngestionResultKind
{
    Started,
    Succeeded,
    Failed,
}

public sealed record IngestionResult(
    IngestionResultKind Kind,
    Guid DocumentId,
    Guid OrganizationId,
    int? ChunkCount,
    string? Error);
