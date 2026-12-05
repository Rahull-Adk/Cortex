using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Cortex.Application.Ingestion;
using Cortex.Application.Interfaces;

namespace Cortex.Infrastructure.Messaging;

public static class IngestionContract
{
    public const int Version = 1;
    public const string JobType = "document.ingest";
    public const string StartedType = "ingestion.started";
    public const string SucceededType = "ingestion.succeeded";
    public const string FailedType = "ingestion.failed";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string SerializeJob(IngestionJob job, string bucket) =>
        JsonSerializer.Serialize(
            new JobMessage(
                JobType,
                Version,
                job.DocumentId,
                job.OrganizationId,
                bucket,
                job.Key,
                job.ContentType,
                job.SizeBytes,
                job.FileName,
                job.QueuedAt),
            Json);

    public static bool TryParseResult(
        string? body,
        [NotNullWhen(true)] out IngestionResult? result,
        [NotNullWhen(false)] out string? problem)
    {
        result = null;

        ResultMessage? message;
        try
        {
            message = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<ResultMessage>(body, Json);
        }
        catch (JsonException)
        {
            problem = "body is not valid JSON";
            return false;
        }

        if (message is null)
        {
            problem = "body is empty";
            return false;
        }

        if (message.Version != Version)
        {
            problem = $"unsupported version {message.Version?.ToString() ?? "(missing)"}";
            return false;
        }

        IngestionResultKind? kind = message.Type switch
        {
            StartedType => IngestionResultKind.Started,
            SucceededType => IngestionResultKind.Succeeded,
            FailedType => IngestionResultKind.Failed,
            _ => null,
        };
        if (kind is null)
        {
            problem = "unknown type";
            return false;
        }

        if (message.DocumentId is not { } documentId || documentId == Guid.Empty
            || message.OrganizationId is not { } organizationId || organizationId == Guid.Empty)
        {
            problem = "documentId and organizationId are required";
            return false;
        }

        if (message.ChunkCount < 0)
        {
            problem = "chunkCount must not be negative";
            return false;
        }

        result = new IngestionResult(kind.Value, documentId, organizationId, message.ChunkCount, message.Error);
        problem = null;
        return true;
    }

    private sealed record JobMessage(
        string Type,
        int Version,
        Guid DocumentId,
        Guid OrganizationId,
        string Bucket,
        string Key,
        string ContentType,
        long SizeBytes,
        string FileName,
        DateTime QueuedAt);

    private sealed record ResultMessage(
        string? Type,
        int? Version,
        Guid? DocumentId,
        Guid? OrganizationId,
        int? ChunkCount,
        string? Error,
        DateTime? OccurredAt);
}
