using Cortex.Application.Common;
using Cortex.Application.Documents;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Cortex.Application.Ingestion;

public class IngestionService
{
    public const string DefaultFailureMessage = "Ingestion failed.";
    public const string TimeoutMessage = "Ingestion timed out.";

    private readonly IDocumentRepository _documents;
    private readonly IIngestionQueue _queue;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _clock;
    private readonly ILogger<IngestionService> _logger;

    public IngestionService(
        IDocumentRepository documents,
        IIngestionQueue queue,
        IUnitOfWork unitOfWork,
        TimeProvider clock,
        ILogger<IngestionService> logger)
    {
        _documents = documents;
        _queue = queue;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _logger = logger;
    }

    public async Task<int> DispatchPendingAsync(int batchSize, CancellationToken ct = default)
    {
        var documents = await _documents.ListAwaitingQueueAsync(batchSize, ct);
        var sent = 0;

        foreach (var document in documents)
        {
            var now = _clock.GetUtcNow().UtcDateTime;

            try
            {
                await _queue.EnqueueAsync(
                    new IngestionJob(
                        document.Id,
                        document.OrganizationId,
                        document.S3Key,
                        document.ContentType,
                        document.SizeBytes,
                        document.FileName,
                        now),
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.EnqueueFailed(ex, document.OrganizationId, document.Id);
                break;
            }

            document.MarkQueued(now);

            try
            {
                await _unitOfWork.SaveChangesAsync(ct);
            }
            catch (ConcurrencyConflictException)
            {
                _unitOfWork.DiscardChanges();
                _logger.QueueMarkConflict(document.OrganizationId, document.Id);
                break;
            }

            _logger.DocumentQueued(document.OrganizationId, document.Id);
            sent++;
        }

        return sent;
    }

    public async Task<Result> ApplyResultAsync(IngestionResult result, CancellationToken ct = default)
    {
        var document = await _documents.FindByIdAsync(result.OrganizationId, result.DocumentId, ct);
        if (document is null)
        {
            _logger.ResultIgnored(result.OrganizationId, result.DocumentId, result.Kind, "document no longer exists");
            return Result.Success();
        }

        var before = document.Status;
        if (!TryApply(document, result))
        {
            _logger.ResultIgnored(result.OrganizationId, result.DocumentId, result.Kind, $"document is already {before}");
            return Result.Success();
        }

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            _unitOfWork.DiscardChanges();
            _logger.ResultConflict(result.OrganizationId, result.DocumentId, result.Kind);
            return DocumentErrors.ConcurrentChange;
        }

        _logger.ResultApplied(result.OrganizationId, result.DocumentId, result.Kind, document.Status);
        return Result.Success();
    }

    public async Task<int> FailStuckAsync(TimeSpan timeout, int batchSize, CancellationToken ct = default)
    {
        var cutoff = _clock.GetUtcNow().UtcDateTime - timeout;
        var stuck = await _documents.ListStuckAsync(cutoff, batchSize, ct);
        if (stuck.Count == 0)
            return 0;

        var previous = stuck.Select(d => d.Status).ToList();
        foreach (var document in stuck)
            document.MarkAsFailed(TimeoutMessage);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            _unitOfWork.DiscardChanges();
            return 0;
        }

        for (var i = 0; i < stuck.Count; i++)
            _logger.DocumentTimedOut(stuck[i].OrganizationId, stuck[i].Id, previous[i]);

        return stuck.Count;
    }

    private bool TryApply(Document document, IngestionResult result)
    {
        switch (result.Kind, document.Status)
        {
            case (IngestionResultKind.Started, DocumentStatus.Pending):
                document.MarkProcessing();
                return true;
            case (IngestionResultKind.Succeeded, DocumentStatus.Pending or DocumentStatus.Processing):
                document.MarkReady(result.ChunkCount ?? 0);
                return true;
            case (IngestionResultKind.Failed, DocumentStatus.Pending or DocumentStatus.Processing):
                document.MarkAsFailed(FailureMessage(document, result.Error));
                return true;
            default:
                return false;
        }
    }

    private string FailureMessage(Document document, string? error)
    {
        if (string.IsNullOrWhiteSpace(error)) return DefaultFailureMessage;

        // A real deletion already took the missing-document path in ApplyResultAsync.
        if (error == "The document no longer exists.")
        {
            _logger.WorkerMissingDocument(document.OrganizationId, document.Id);
            return "The upload was saved, but the indexing service couldn't find its record. Contact support.";
        }

        // The worker can include raw provider diagnostics in an indexing failure.
        if (error.StartsWith("Indexing failed:", StringComparison.Ordinal))
        {
            if (error.StartsWith("Indexing failed: AuthenticationError:", StringComparison.Ordinal))
                _logger.IndexingAuthenticationFailed(document.OrganizationId, document.Id);
            return "The upload was saved, but indexing failed. Contact support.";
        }

        return error;
    }
}
