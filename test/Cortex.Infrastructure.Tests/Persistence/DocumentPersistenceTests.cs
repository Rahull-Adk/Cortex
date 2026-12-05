using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Cortex.Infrastructure.Persistence;
using Cortex.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace Cortex.Infrastructure.Tests.Persistence;

public class DocumentPersistenceTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();
    private Guid _organizationId;
    private Guid _userId;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        await using var db = NewContext();
        await db.Database.MigrateAsync();

        var owner = User.Create("Owner", "owner@example.com");
        var organization = Organization.Create("Shwe Store", "shwe-store", owner.Id);
        db.Users.Add(owner);
        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        _organizationId = organization.Id;
        _userId = owner.Id;
    }

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task DeletingDocument_RemovesItsChunks()
    {
        var document = await AddDocumentAsync(DocumentStatus.Ready);
        await using (var db = NewContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO document_chunks (id, document_id, organization_id, chunk_index, content, embedding)
                VALUES ({Guid.NewGuid()}, {document.Id}, {_organizationId}, 0, 'Opening hours', '[0.1,0.2,0.3]'::vector),
                       ({Guid.NewGuid()}, {document.Id}, {_organizationId}, 1, 'Delivery areas', '[0.4,0.5,0.6]'::vector)
                """);
        }

        await using (var db = NewContext())
        {
            var repository = new DocumentRepository(db);
            repository.Remove((await repository.FindByIdAsync(_organizationId, document.Id))!);
            await db.SaveChangesAsync();
        }

        await using var verify = NewContext();
        var remaining = await verify.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM document_chunks WHERE document_id = {document.Id}")
            .SingleAsync();
        Assert.Equal(0, remaining);
    }

    [Fact]
    public async Task ChunkIndex_IsUniquePerDocument()
    {
        var document = await AddDocumentAsync(DocumentStatus.Processing);
        await using var db = NewContext();
        var insert = (Guid id) => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO document_chunks (id, document_id, organization_id, chunk_index, content) VALUES ({id}, {document.Id}, {_organizationId}, 0, 'x')");

        await insert(Guid.NewGuid());

        await Assert.ThrowsAnyAsync<Exception>(() => insert(Guid.NewGuid()));
    }

    [Fact]
    public async Task ListAwaitingQueue_ReturnsOnlyPendingUnqueuedDocuments()
    {
        var waiting = await AddDocumentAsync(DocumentStatus.Pending);
        var queued = await AddDocumentAsync(DocumentStatus.Pending, queued: true);
        await AddDocumentAsync(DocumentStatus.AwaitingUpload);
        await AddDocumentAsync(DocumentStatus.Processing);

        await using var db = NewContext();
        var found = await new DocumentRepository(db).ListAwaitingQueueAsync(10);

        Assert.Equal([waiting.Id], found.Select(d => d.Id));
        Assert.DoesNotContain(found, d => d.Id == queued.Id);
    }

    [Fact]
    public async Task ListStuck_ReturnsQueuedOrProcessingDocumentsOlderThanCutoff()
    {
        var queued = await AddDocumentAsync(DocumentStatus.Pending, queued: true);
        var processing = await AddDocumentAsync(DocumentStatus.Processing);
        await AddDocumentAsync(DocumentStatus.Pending);
        await AddDocumentAsync(DocumentStatus.Ready);

        await using var db = NewContext();
        var found = await new DocumentRepository(db).ListStuckAsync(DateTime.UtcNow.AddMinutes(1), 10);

        Assert.Equal(
            new[] { queued.Id, processing.Id }.Order(),
            found.Select(d => d.Id).Order());
    }

    private async Task<Document> AddDocumentAsync(DocumentStatus status, bool queued = false)
    {
        var document = Document.Create(_organizationId, _userId, "menu.pdf", "application/pdf", 2048);
        if (status != DocumentStatus.AwaitingUpload)
            document.MarkUploaded(2048);
        if (queued)
            document.MarkQueued(DateTime.UtcNow.AddMinutes(-5));
        if (status is DocumentStatus.Processing or DocumentStatus.Ready)
            document.MarkProcessing();
        if (status == DocumentStatus.Ready)
            document.MarkReady(2);

        await using var db = NewContext();
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        return document;
    }

    private CortexDbContext NewContext() =>
        new(new DbContextOptionsBuilder<CortexDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
}
