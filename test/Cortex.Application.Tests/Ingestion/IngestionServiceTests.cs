using Cortex.Application.Documents;
using Cortex.Application.Ingestion;
using Cortex.Application.Tests.Support;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;

namespace Cortex.Application.Tests.Ingestion;

public class IngestionServiceTests
{
    private readonly DocumentFixture _fx = new();

    private IngestionService Service => _fx.Ingestion;

    private static IngestionResult Result(Document document, IngestionResultKind kind, int? chunks = null, string? error = null) =>
        new(kind, document.Id, document.OrganizationId, chunks, error);

    [Fact]
    public async Task DispatchPending_SendsOnlyPendingUnqueuedDocuments()
    {
        var pending = _fx.HasDocument(DocumentStatus.Pending);
        var alreadyQueued = _fx.HasDocument(DocumentStatus.Pending);
        alreadyQueued.MarkQueued(_fx.Subs.Now.AddMinutes(-1));
        _fx.HasDocument(DocumentStatus.AwaitingUpload);
        _fx.HasDocument(DocumentStatus.Processing);

        var sent = await Service.DispatchPendingAsync(10);

        Assert.Equal(1, sent);
        var job = Assert.Single(_fx.QueuedJobs);
        Assert.Equal(pending.Id, job.DocumentId);
        Assert.Equal(pending.OrganizationId, job.OrganizationId);
        Assert.Equal(pending.S3Key, job.Key);
        Assert.Equal("application/pdf", job.ContentType);
        Assert.Equal(2048, job.SizeBytes);
        Assert.Equal("menu.pdf", job.FileName);
        Assert.Equal(_fx.Subs.Now, job.QueuedAt);
        Assert.Equal(_fx.Subs.Now, pending.QueuedAt);
        Assert.Equal(1, _fx.Subs.Orgs.SaveCount);
    }

    [Fact]
    public async Task DispatchPending_RespectsBatchSize()
    {
        _fx.HasDocument(DocumentStatus.Pending);
        _fx.HasDocument(DocumentStatus.Pending);
        _fx.HasDocument(DocumentStatus.Pending);

        var sent = await Service.DispatchPendingAsync(2);

        Assert.Equal(2, sent);
        Assert.Equal(2, _fx.QueuedJobs.Count);
    }

    [Fact]
    public async Task DispatchPending_QueueUnreachable_LeavesDocumentsWaiting()
    {
        var first = _fx.HasDocument(DocumentStatus.Pending);
        var second = _fx.HasDocument(DocumentStatus.Pending);
        _fx.QueueFails();

        var sent = await Service.DispatchPendingAsync(10);

        Assert.Equal(0, sent);
        Assert.Null(first.QueuedAt);
        Assert.Null(second.QueuedAt);
        Assert.Equal(0, _fx.Subs.Orgs.SaveCount);
    }

    [Fact]
    public async Task DispatchPending_ConcurrentChange_StopsTheRound()
    {
        _fx.HasDocument(DocumentStatus.Pending);
        _fx.HasDocument(DocumentStatus.Pending);
        _fx.SaveHitsConcurrencyConflict();

        var sent = await Service.DispatchPendingAsync(10);

        Assert.Equal(0, sent);
        Assert.Single(_fx.QueuedJobs);
        Assert.Equal(1, _fx.Subs.Orgs.DiscardCount);
    }

    [Fact]
    public async Task ApplyResult_Started_MovesPendingToProcessing()
    {
        var document = _fx.HasDocument(DocumentStatus.Pending);

        var result = await Service.ApplyResultAsync(Result(document, IngestionResultKind.Started));

        Assert.True(result.IsSuccess);
        Assert.Equal(DocumentStatus.Processing, document.Status);
        Assert.Equal(1, _fx.Subs.Orgs.SaveCount);
    }

    [Theory]
    [InlineData(DocumentStatus.Pending)]
    [InlineData(DocumentStatus.Processing)]
    public async Task ApplyResult_Succeeded_MarksReadyWithChunkCount(DocumentStatus status)
    {
        var document = _fx.HasDocument(status);

        var result = await Service.ApplyResultAsync(Result(document, IngestionResultKind.Succeeded, chunks: 42));

        Assert.True(result.IsSuccess);
        Assert.Equal(DocumentStatus.Ready, document.Status);
        Assert.Equal(42, document.ChunkCount);
    }

    [Fact]
    public async Task ApplyResult_Failed_RecordsTheError()
    {
        var document = _fx.HasDocument(DocumentStatus.Processing);

        await Service.ApplyResultAsync(Result(document, IngestionResultKind.Failed, error: "The PDF is password protected."));

        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal("The PDF is password protected.", document.Error);
    }

    [Fact]
    public async Task ApplyResult_WorkerMissingExistingDocument_DoesNotClaimDeletion()
    {
        var document = _fx.HasDocument(DocumentStatus.Processing);

        await Service.ApplyResultAsync(Result(document, IngestionResultKind.Failed, error: "The document no longer exists."));

        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal("The upload was saved, but the indexing service couldn't find its record. Contact support.", document.Error);
    }

    [Theory]
    [InlineData("Indexing failed: AuthenticationError: Provided API key is invalid.")]
    [InlineData("Indexing failed: DatabaseError: internal details")]
    public async Task ApplyResult_IndexingError_DoesNotExposeProviderDetails(string error)
    {
        var document = _fx.HasDocument(DocumentStatus.Pending);

        await Service.ApplyResultAsync(Result(document, IngestionResultKind.Failed, error: error));

        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal("The upload was saved, but indexing failed. Contact support.", document.Error);
    }

    [Fact]
    public async Task ApplyResult_FailedWithoutReason_UsesDefaultMessage()
    {
        var document = _fx.HasDocument(DocumentStatus.Pending);

        await Service.ApplyResultAsync(Result(document, IngestionResultKind.Failed, error: " "));

        Assert.Equal(IngestionService.DefaultFailureMessage, document.Error);
    }

    [Theory]
    [InlineData(DocumentStatus.Processing, IngestionResultKind.Started)]
    [InlineData(DocumentStatus.Ready, IngestionResultKind.Started)]
    [InlineData(DocumentStatus.Ready, IngestionResultKind.Succeeded)]
    [InlineData(DocumentStatus.Ready, IngestionResultKind.Failed)]
    [InlineData(DocumentStatus.Failed, IngestionResultKind.Started)]
    [InlineData(DocumentStatus.Failed, IngestionResultKind.Succeeded)]
    [InlineData(DocumentStatus.AwaitingUpload, IngestionResultKind.Succeeded)]
    public async Task ApplyResult_StaleOrDuplicate_IsAcknowledgedWithoutChanges(DocumentStatus status, IngestionResultKind kind)
    {
        var document = _fx.HasDocument(status);

        var result = await Service.ApplyResultAsync(Result(document, kind, chunks: 3, error: "late"));

        Assert.True(result.IsSuccess);
        Assert.Equal(status, document.Status);
        Assert.Equal(0, _fx.Subs.Orgs.SaveCount);
    }

    [Fact]
    public async Task ApplyResult_DeletedDocument_IsAcknowledged()
    {
        var result = await Service.ApplyResultAsync(
            new IngestionResult(IngestionResultKind.Succeeded, Guid.NewGuid(), Guid.NewGuid(), 3, null));

        Assert.True(result.IsSuccess);
        Assert.Equal(0, _fx.Subs.Orgs.SaveCount);
    }

    [Fact]
    public async Task ApplyResult_DocumentOfAnotherBusiness_IsIgnored()
    {
        var document = _fx.HasDocument(DocumentStatus.Pending);

        var result = await Service.ApplyResultAsync(
            new IngestionResult(IngestionResultKind.Started, document.Id, Guid.NewGuid(), null, null));

        Assert.True(result.IsSuccess);
        Assert.Equal(DocumentStatus.Pending, document.Status);
    }

    [Fact]
    public async Task ApplyResult_ConcurrentChange_AsksForRetry()
    {
        var document = _fx.HasDocument(DocumentStatus.Pending);
        _fx.SaveHitsConcurrencyConflict();

        var result = await Service.ApplyResultAsync(Result(document, IngestionResultKind.Started));

        Assert.Equal(DocumentErrors.ConcurrentChange, result.Error);
        Assert.Equal(1, _fx.Subs.Orgs.DiscardCount);
    }

    [Fact]
    public async Task FailStuck_TimesOutOldQueuedAndProcessingDocuments()
    {
        var queuedLongAgo = _fx.HasDocument(DocumentStatus.Pending);
        queuedLongAgo.MarkQueued(_fx.Subs.Now);
        var processing = _fx.HasDocument(DocumentStatus.Processing);
        var neverQueued = _fx.HasDocument(DocumentStatus.Pending);
        var ready = _fx.HasDocument(DocumentStatus.Ready);
        _fx.Subs.Clock.Advance(TimeSpan.FromHours(3));
        var queuedRecently = _fx.HasDocument(DocumentStatus.Pending);
        queuedRecently.MarkQueued(_fx.Subs.Now);

        var failed = await Service.FailStuckAsync(TimeSpan.FromHours(2), 10);

        Assert.Equal(2, failed);
        Assert.Equal(DocumentStatus.Failed, queuedLongAgo.Status);
        Assert.Equal(IngestionService.TimeoutMessage, queuedLongAgo.Error);
        Assert.Equal(DocumentStatus.Failed, processing.Status);
        Assert.Equal(DocumentStatus.Pending, neverQueued.Status);
        Assert.Equal(DocumentStatus.Pending, queuedRecently.Status);
        Assert.Equal(DocumentStatus.Ready, ready.Status);
    }

    [Fact]
    public async Task FailStuck_NothingStuck_SavesNothing()
    {
        _fx.HasDocument(DocumentStatus.Pending);

        var failed = await Service.FailStuckAsync(TimeSpan.FromHours(2), 10);

        Assert.Equal(0, failed);
        Assert.Equal(0, _fx.Subs.Orgs.SaveCount);
    }
}
