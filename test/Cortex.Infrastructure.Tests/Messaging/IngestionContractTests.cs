using System.Text.Json;
using Cortex.Application.Ingestion;
using Cortex.Application.Interfaces;
using Cortex.Infrastructure.Messaging;

namespace Cortex.Infrastructure.Tests.Messaging;

public class IngestionContractTests
{
    private static readonly Guid DocumentId = Guid.Parse("4c1f8f4e-2b8a-4d1e-9a51-6f0f4a1d2b77");
    private static readonly Guid OrganizationId = Guid.Parse("9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f");

    [Fact]
    public void SerializeJob_MatchesDocumentedShape()
    {
        var job = new IngestionJob(
            DocumentId,
            OrganizationId,
            $"orgs/{OrganizationId}/documents/{DocumentId}.pdf",
            "application/pdf",
            248133,
            "Menu 2026.pdf",
            new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc));

        using var json = JsonDocument.Parse(IngestionContract.SerializeJob(job, "cortex-documents"));
        var root = json.RootElement;

        Assert.Equal(
            ["type", "version", "documentId", "organizationId", "bucket", "key", "contentType", "sizeBytes", "fileName", "queuedAt"],
            root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("document.ingest", root.GetProperty("type").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal(DocumentId, root.GetProperty("documentId").GetGuid());
        Assert.Equal(OrganizationId, root.GetProperty("organizationId").GetGuid());
        Assert.Equal("cortex-documents", root.GetProperty("bucket").GetString());
        Assert.Equal(job.Key, root.GetProperty("key").GetString());
        Assert.Equal(248133, root.GetProperty("sizeBytes").GetInt64());
        Assert.Equal("Menu 2026.pdf", root.GetProperty("fileName").GetString());
        Assert.Equal("2026-11-30T10:00:00Z", root.GetProperty("queuedAt").GetString());
    }

    [Theory]
    [InlineData("ingestion.started", IngestionResultKind.Started)]
    [InlineData("ingestion.succeeded", IngestionResultKind.Succeeded)]
    [InlineData("ingestion.failed", IngestionResultKind.Failed)]
    public void TryParseResult_DocumentedMessages_AreAccepted(string type, IngestionResultKind kind)
    {
        var body = $$"""
            {"type":"{{type}}","version":1,"documentId":"{{DocumentId}}","organizationId":"{{OrganizationId}}",
             "chunkCount":42,"error":"Scanned PDF without text","occurredAt":"2026-11-30T10:05:00Z"}
            """;

        var ok = IngestionContract.TryParseResult(body, out var result, out var problem);

        Assert.True(ok, problem);
        Assert.Equal(new IngestionResult(kind, DocumentId, OrganizationId, 42, "Scanned PDF without text"), result);
    }

    [Fact]
    public void TryParseResult_OptionalFieldsMissing_IsAccepted()
    {
        var body = $$"""{"type":"ingestion.started","version":1,"documentId":"{{DocumentId}}","organizationId":"{{OrganizationId}}"}""";

        var ok = IngestionContract.TryParseResult(body, out var result, out _);

        Assert.True(ok);
        Assert.Null(result!.ChunkCount);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"type":"ingestion.started","version":2,"documentId":"4c1f8f4e-2b8a-4d1e-9a51-6f0f4a1d2b77","organizationId":"9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f"}""")]
    [InlineData("""{"type":"ingestion.done","version":1,"documentId":"4c1f8f4e-2b8a-4d1e-9a51-6f0f4a1d2b77","organizationId":"9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f"}""")]
    [InlineData("""{"type":"ingestion.started","version":1,"organizationId":"9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f"}""")]
    [InlineData("""{"type":"ingestion.started","version":1,"documentId":"00000000-0000-0000-0000-000000000000","organizationId":"9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f"}""")]
    [InlineData("""{"type":"ingestion.succeeded","version":1,"documentId":"4c1f8f4e-2b8a-4d1e-9a51-6f0f4a1d2b77","organizationId":"9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f","chunkCount":-1}""")]
    public void TryParseResult_InvalidMessages_AreRejectedWithAReason(string body)
    {
        var ok = IngestionContract.TryParseResult(body, out var result, out var problem);

        Assert.False(ok);
        Assert.Null(result);
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }
}
