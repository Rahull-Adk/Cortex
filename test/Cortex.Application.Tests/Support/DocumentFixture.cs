using Cortex.Application.Authorization;
using Cortex.Application.Common;
using Cortex.Application.Documents;
using Cortex.Application.Ingestion;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Cortex.Application.Tests.Support;

internal sealed class DocumentFixture
{
    private readonly List<Document> _documents = [];

    public SubscriptionFixture Subs { get; } = new();
    public Mock<IDocumentRepository> Documents { get; } = new();
    public Mock<IFileStorage> Storage { get; } = new();

    public Dictionary<string, StoredObject> StoredObjects { get; } = [];
    public List<string> DeletedKeys { get; } = [];
    public IReadOnlyList<Document> StoredDocuments => _documents;

    public Mock<IIngestionQueue> Queue { get; } = new();
    public List<IngestionJob> QueuedJobs { get; } = [];

    public DocumentService Service { get; }
    public IngestionService Ingestion { get; }

    public DocumentFixture()
    {
        Documents.Setup(r => r.FindByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid organizationId, Guid documentId, CancellationToken _) => _documents.FirstOrDefault(d =>
                d.OrganizationId == organizationId && d.Id == documentId));
        Documents.Setup(r => r.ListByOrganizationAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid organizationId, CancellationToken _) => _documents
                .Where(d => d.OrganizationId == organizationId)
                .OrderByDescending(d => d.CreatedAt)
                .ToList());
        Documents.Setup(r => r.Add(It.IsAny<Document>())).Callback<Document>(_documents.Add);
        Documents.Setup(r => r.Remove(It.IsAny<Document>())).Callback<Document>(d => _documents.Remove(d));

        Storage.Setup(s => s.CreateUploadUrlAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string _, long _, CancellationToken _) =>
                new PresignedUrl($"https://storage.test/{key}?upload", Subs.Now.AddMinutes(15)));
        Storage.Setup(s => s.CreateDownloadUrlAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string _, CancellationToken _) =>
                new PresignedUrl($"https://storage.test/{key}?download", Subs.Now.AddMinutes(5)));
        Storage.Setup(s => s.GetObjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, CancellationToken _) => StoredObjects.GetValueOrDefault(key));
        Storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((key, _) =>
            {
                DeletedKeys.Add(key);
                StoredObjects.Remove(key);
            })
            .Returns(Task.CompletedTask);

        var authorizer = new OrganizationAuthorizer(Subs.Orgs.Memberships.Object, NullLogger<OrganizationAuthorizer>.Instance);
        Documents.Setup(r => r.ListAwaitingQueueAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int take, CancellationToken _) => _documents
                .Where(d => d.Status == DocumentStatus.Pending && d.QueuedAt == null)
                .OrderBy(d => d.UpdatedAt)
                .Take(take)
                .ToList());
        Documents.Setup(r => r.ListStuckAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime cutoff, int take, CancellationToken _) => _documents
                .Where(d => (d.Status == DocumentStatus.Pending && d.QueuedAt != null && d.QueuedAt < cutoff)
                    || (d.Status == DocumentStatus.Processing && d.UpdatedAt < cutoff))
                .OrderBy(d => d.UpdatedAt)
                .Take(take)
                .ToList());

        Queue.Setup(q => q.EnqueueAsync(It.IsAny<IngestionJob>(), It.IsAny<CancellationToken>()))
            .Callback<IngestionJob, CancellationToken>((job, _) => QueuedJobs.Add(job))
            .Returns(Task.CompletedTask);

        Ingestion = new IngestionService(
            Documents.Object, Queue.Object, Subs.Orgs.UnitOfWork.Object, Subs.Clock, NullLogger<IngestionService>.Instance);

        Service = new DocumentService(
            Documents.Object, Storage.Object, Subs.Orgs.UnitOfWork.Object, authorizer, Subs.EntitlementService,
            NullLogger<DocumentService>.Instance);
    }

    public Document HasDocument(DocumentStatus status, Guid? organizationId = null)
    {
        var document = Document.Create(organizationId ?? Guid.NewGuid(), Guid.NewGuid(), "menu.pdf", "application/pdf", 2048);
        if (status != DocumentStatus.AwaitingUpload)
            document.MarkUploaded(2048);

        switch (status)
        {
            case DocumentStatus.Processing:
                document.MarkProcessing();
                break;
            case DocumentStatus.Ready:
                document.MarkReady(5);
                break;
            case DocumentStatus.Failed:
                document.MarkAsFailed("Could not read the file.");
                break;
        }

        _documents.Add(document);
        return document;
    }

    public void QueueFails() =>
        Queue.Setup(q => q.EnqueueAsync(It.IsAny<IngestionJob>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("queue unreachable"));

    public void ClientUploads(Guid documentId, long sizeBytes, string contentType = "application/pdf")
    {
        var document = _documents.Single(d => d.Id == documentId);
        StoredObjects[document.S3Key] = new StoredObject(sizeBytes, contentType);
    }

    public void SaveHitsConcurrencyConflict() =>
        Subs.Orgs.UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConcurrencyConflictException(new InvalidOperationException("row changed")));

    public void StorageDeleteFails() =>
        Storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("storage unreachable"));
}
