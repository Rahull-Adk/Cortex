using Cortex.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Cortex.Application.Ingestion;

internal static partial class IngestionLog
{
    [LoggerMessage(EventId = 5001, Level = LogLevel.Information, Message = "Document {DocumentId} in business {OrganizationId} queued for ingestion.")]
    public static partial void DocumentQueued(this ILogger logger, Guid organizationId, Guid documentId);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Warning, Message = "Document {DocumentId} in business {OrganizationId} could not be queued. It will be retried.")]
    public static partial void EnqueueFailed(this ILogger logger, Exception exception, Guid organizationId, Guid documentId);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Warning, Message = "Document {DocumentId} in business {OrganizationId} changed while it was being queued. It will be retried.")]
    public static partial void QueueMarkConflict(this ILogger logger, Guid organizationId, Guid documentId);

    [LoggerMessage(EventId = 5011, Level = LogLevel.Information, Message = "Ingestion result {Kind} applied to document {DocumentId} in business {OrganizationId}: now {Status}.")]
    public static partial void ResultApplied(this ILogger logger, Guid organizationId, Guid documentId, IngestionResultKind kind, DocumentStatus status);

    [LoggerMessage(EventId = 5012, Level = LogLevel.Information, Message = "Ingestion result {Kind} for document {DocumentId} in business {OrganizationId} ignored: {Reason}.")]
    public static partial void ResultIgnored(this ILogger logger, Guid organizationId, Guid documentId, IngestionResultKind kind, string reason);

    [LoggerMessage(EventId = 5013, Level = LogLevel.Warning, Message = "Ingestion result {Kind} for document {DocumentId} in business {OrganizationId} hit a concurrent change. It will be retried.")]
    public static partial void ResultConflict(this ILogger logger, Guid organizationId, Guid documentId, IngestionResultKind kind);

    [LoggerMessage(EventId = 5014, Level = LogLevel.Warning, Message = "The worker could not find existing document {DocumentId} in business {OrganizationId}. Check that the API and worker use the same database and dedicated queues.")]
    public static partial void WorkerMissingDocument(this ILogger logger, Guid organizationId, Guid documentId);

    [LoggerMessage(EventId = 5015, Level = LogLevel.Warning, Message = "Indexing authentication failed for document {DocumentId} in business {OrganizationId}. Check the worker's embedding provider credentials.")]
    public static partial void IndexingAuthenticationFailed(this ILogger logger, Guid organizationId, Guid documentId);

    [LoggerMessage(EventId = 5021, Level = LogLevel.Warning, Message = "Document {DocumentId} in business {OrganizationId} timed out while {Status} and was marked failed.")]
    public static partial void DocumentTimedOut(this ILogger logger, Guid organizationId, Guid documentId, DocumentStatus status);
}
