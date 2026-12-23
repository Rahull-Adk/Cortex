using Cortex.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Cortex.Infrastructure.Tests.Persistence;

// CI uses pgvector in Testcontainers. Local runs can opt in to a disposable cluster on loopback.
internal sealed class TestPostgres : IAsyncDisposable
{
    private PostgreSqlContainer? _container;
    private string? _local;
    public string GetConnectionString() => _container?.GetConnectionString() ?? _local!;

    public async Task StartAsync()
    {
        if (Environment.GetEnvironmentVariable("CORTEX_TEMP_PG_PASSWORD") is { Length: > 0 } password)
        {
            _local = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1",
                Port = 47319,
                Database = $"cortex_test_{Guid.NewGuid():N}",
                Username = "postgres",
                Password = password,
                Pooling = false
            }.ConnectionString;
            return;
        }

        _container = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();
        await _container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_container != null) await _container.DisposeAsync();
        if (_local != null)
        {
            await using var db = new CortexDbContext(new DbContextOptionsBuilder<CortexDbContext>().UseNpgsql(_local).Options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
