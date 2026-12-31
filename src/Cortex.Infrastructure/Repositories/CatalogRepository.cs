using System.Text.Json;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Cortex.Infrastructure.Catalog;
using Cortex.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cortex.Infrastructure.Repositories;

public sealed partial class CatalogRepository(CortexDbContext db, TimeProvider clock, CatalogOptions options) : ICatalogRepository
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<CatalogIntegration?> FindAsync(Guid organizationId, CancellationToken ct) =>
        db.CatalogIntegrations.AsNoTracking().SingleOrDefaultAsync(i => i.OrganizationId == organizationId, ct);

    public Task<Guid?> ReadyIndexAsync(CatalogIntegration integration, CancellationToken ct) =>
        db.Set<RecommendationIndex>().Where(x => x.IntegrationId == integration.Id &&
            x.OrganizationId == integration.OrganizationId && x.ConfigurationVersion == integration.Version &&
            x.Ready && !x.Retired).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);

    public Task<bool> IsCurrentAsync(CatalogIntegration integration, CancellationToken ct) =>
        db.CatalogIntegrations.AnyAsync(i => i.Id == integration.Id && i.Version == integration.Version && i.IsEnabled &&
            db.Organizations.Any(o => o.Id == i.OrganizationId && o.IsActive), ct);

    // Configuration changes, enqueue, claim and publication all take the same short-lived row lock.
    private Task<CatalogIntegration?> LockAsync(Guid id, CancellationToken ct) =>
        db.CatalogIntegrations.FromSql($"SELECT * FROM catalog_integrations WHERE id = {id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(ct);

    private IQueryable<CatalogSyncRun> Active(Guid integrationId) => db.CatalogSyncRuns.Where(r =>
        r.IntegrationId == integrationId && (r.Status == CatalogSyncStatus.Pending || r.Status == CatalogSyncStatus.Running));

    public async Task<bool> SaveAsync(CatalogIntegration integration, Guid? expectedVersion, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var trigger = CatalogSyncTrigger.Initial;
        if (expectedVersion == null)
            db.CatalogIntegrations.Add(integration);
        else
        {
            var current = await LockAsync(integration.Id, ct);
            if (current == null || current.OrganizationId != integration.OrganizationId || current.Version != expectedVersion)
                return false;

            if (current.IsEnabled) trigger = CatalogSyncTrigger.Scheduled;
            integration.LastSuccessfulSyncAt = current.LastSuccessfulSyncAt;
            db.Attach(current).CurrentValues.SetValues(integration);
            var now = Now;
            await Active(current.Id).ExecuteUpdateAsync(set => set
                .SetProperty(r => r.Status, CatalogSyncStatus.Failed)
                .SetProperty(r => r.CompletedAt, now)
                .SetProperty(r => r.ErrorSummary, "Integration configuration changed.")
                .SetProperty(r => r.LeaseId, (Guid?)null)
                .SetProperty(r => r.LeaseUntil, (DateTime?)null), ct);
        }

        if (integration.IsEnabled) db.CatalogSyncRuns.Add(CatalogSyncRun.Queue(integration, trigger, Now));
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
        finally { db.ChangeTracker.Clear(); }
    }

    public async Task<bool> DeleteAsync(Guid organizationId, CancellationToken ct) =>
        await db.CatalogIntegrations.Where(i => i.OrganizationId == organizationId).ExecuteDeleteAsync(ct) == 1;

    public async Task<CatalogSyncRun?> QueueAsync(CatalogIntegration integration, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var current = await LockAsync(integration.Id, ct);
        if (current == null || !current.IsEnabled || current.Version != integration.Version) return null;
        var run = await Active(current.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (run == null)
        {
            run = CatalogSyncRun.Queue(current, CatalogSyncTrigger.Manual, Now);
            db.Add(run);
            await db.SaveChangesAsync(ct);
            db.Entry(run).State = EntityState.Detached;
        }
        await transaction.CommitAsync(ct);
        return run;
    }

    public async Task<CatalogPage<CatalogSyncRunDto>> HistoryAsync(Guid integrationId, int page, int pageSize,
        CancellationToken ct)
    {
        var query = db.CatalogSyncRuns.AsNoTracking().Where(r => r.IntegrationId == integrationId);
        var total = await query.CountAsync(ct);
        var runs = await query.OrderByDescending(r => r.QueuedAt).ThenByDescending(r => r.CompletedAt == null)
            .ThenByDescending(r => r.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new(runs.Select(CatalogSyncRunDto.From).ToList(), page, pageSize, total);
    }

    public async Task<CatalogClaim?> ClaimAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = Now;
        var candidates = await db.CatalogIntegrations.FromSql($"""
            SELECT i.* FROM catalog_integrations i
            JOIN organizations o ON o.id = i.organization_id
            LEFT JOIN catalog_sync_runs r ON r.integration_id = i.id AND r.status IN ('Pending', 'Running')
            WHERE i.is_enabled AND o.is_active AND
                (r.status = 'Pending' OR (r.status = 'Running' AND r.lease_until <= {now})
                    OR (r.id IS NULL AND i.next_sync_at <= {now}))
            ORDER BY COALESCE(r.queued_at, i.next_sync_at), i.id
            LIMIT 1 FOR UPDATE OF i SKIP LOCKED
            """).AsNoTracking().ToListAsync(ct);
        var integration = candidates.SingleOrDefault();
        if (integration == null) return null;

        var run = await Active(integration.Id).SingleOrDefaultAsync(ct);
        if (run == null)
        {
            run = CatalogSyncRun.Queue(integration, CatalogSyncTrigger.Scheduled, now);
            db.Add(run);
        }
        else if (run.Status == CatalogSyncStatus.Running && run.LeaseUntil > now)
            return null;

        run.Claim(now, TimeSpan.FromSeconds(options.LeaseSeconds));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.Entry(run).State = EntityState.Detached;
        return new(integration, run);
    }

    public async Task<bool> RenewAsync(CatalogClaim claim, CancellationToken ct)
    {
        var now = Now;
        var until = now.AddSeconds(options.LeaseSeconds);
        return await Active(claim.Integration.Id).Where(r => r.Id == claim.Run.Id && r.LeaseId == claim.Run.LeaseId &&
            r.LeaseUntil > now && r.ConfigurationVersion == claim.Integration.Version &&
            db.Organizations.Any(o => o.Id == claim.Integration.OrganizationId && o.IsActive))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.LeaseUntil, until), ct) == 1;
    }

    public async Task<bool> PublishAsync(CatalogClaim claim, CatalogImport import, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var integration = await LockAsync(claim.Integration.Id, ct);
        if (integration == null || integration.Version != claim.Integration.Version || !integration.IsEnabled ||
            !await db.Organizations.AnyAsync(o => o.Id == integration.OrganizationId && o.IsActive, ct)) return false;
        var now = Now;
        var run = await Active(integration.Id).AsNoTracking().SingleOrDefaultAsync(r => r.Id == claim.Run.Id &&
            r.Status == CatalogSyncStatus.Running && r.LeaseId == claim.Run.LeaseId && r.LeaseUntil > now &&
            r.ConfigurationVersion == integration.Version, ct);
        if (run == null) return false;

        var complete = import.Status == CatalogSyncStatus.Completed && import.Rejected == 0;
        int imported = 0, updated = 0;
        if (import.Status != CatalogSyncStatus.Failed)
            foreach (var batch in import.Products.Chunk(options.BatchSize))
            {
                var counts = await UpsertBatchAsync(integration.Id, batch, now, complete, ct);
                imported += counts.Imported;
                updated += counts.Updated;
            }

        db.Attach(integration);
        db.Attach(run);
        run.Imported = imported;
        run.Updated = updated;
        if (complete)
        {
            var ids = import.Products.Select(p => p.ExternalId).ToArray();
            var products = db.CatalogProducts.Where(p => p.IntegrationId == integration.Id);
            run.Deactivated = await products.Where(p => p.IsActive && !ids.Contains(p.ExternalId))
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.IsActive, false).SetProperty(p => p.UpdatedAt, now), ct);
            await db.CatalogProductVariants.Where(v => v.IsActive && products.Any(p => p.Id == v.ProductId && !p.IsActive))
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.IsActive, false), ct);
            // Include changes from a preceding partial sync, even if this run made no further edits.
            var indexes = db.Set<RecommendationIndex>().Where(x => x.IntegrationId == integration.Id && !x.Retired);
            if (run.Trigger == CatalogSyncTrigger.Manual || imported + updated + run.Deactivated > 0 ||
                !await indexes.AnyAsync(x => x.ConfigurationVersion == integration.Version, ct) ||
                await products.AnyAsync(p => p.UpdatedAt > integration.LastSuccessfulSyncAt, ct))
            {
                await indexes.Where(x => !x.Ready).ExecuteUpdateAsync(set => set.SetProperty(x => x.Retired, true), ct);
                db.Add(new RecommendationIndex
                {
                    IntegrationId = integration.Id, OrganizationId = integration.OrganizationId,
                    ConfigurationVersion = integration.Version, RetryAt = now
                });
            }
            integration.LastSuccessfulSyncAt = now;
        }
        run.Rejected = import.Rejected;
        var finished = Now;
        integration.NextSyncAt = finished.AddMinutes(integration.SyncIntervalMinutes);
        run.Finish(import.Status, finished, import.Error);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return true;
    }

    private async Task<(int Imported, int Updated)> UpsertBatchAsync(Guid integrationId, CatalogProduct[] batch,
        DateTime now, bool complete, CancellationToken ct)
    {
        var ids = batch.Select(p => p.ExternalId).ToArray();
        int imported = 0, updated = 0;
        var existing = await db.CatalogProducts.Where(p => p.IntegrationId == integrationId && ids.Contains(p.ExternalId))
            .Include(p => p.Variants).AsSplitQuery().ToDictionaryAsync(p => p.ExternalId, ct);
        foreach (var item in batch)
        {
            item.IntegrationId = integrationId;
            if (!existing.TryGetValue(item.ExternalId, out var current))
            {
                item.Id = Guid.NewGuid();
                item.LastSyncedAt = item.UpdatedAt = now;
                foreach (var variant in item.Variants) Initialize(variant, item.Id, now);
                db.Add(item);
                imported++;
                continue;
            }

            item.Id = current.Id;
            item.UpdatedAt = current.UpdatedAt;
            item.LastSyncedAt = current.LastSyncedAt;
            var changed = CopyValues(current, item);
            current.LastSyncedAt = now;
            var previous = current.Variants.ToDictionary(v => v.ExternalId);
            foreach (var variant in item.Variants)
            {
                if (previous.Remove(variant.ExternalId, out var stored))
                {
                    variant.ProductId = current.Id;
                    variant.Id = stored.Id;
                    variant.LastSyncedAt = stored.LastSyncedAt;
                    changed |= CopyValues(stored, variant);
                    stored.LastSyncedAt = now;
                }
                else
                {
                    Initialize(variant, current.Id, now);
                    db.Add(variant);
                    changed = true;
                }
            }
            if (complete)
                foreach (var missing in previous.Values.Where(v => v.IsActive))
                {
                    missing.IsActive = false;
                    changed = true;
                }
            if (changed)
            {
                current.UpdatedAt = now;
                updated++;
            }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return (imported, updated);
    }

    private bool CopyValues<TEntity>(TEntity stored, TEntity incoming) where TEntity : class
    {
        var entry = db.Entry(stored);
        entry.CurrentValues.SetValues(incoming);
        // PostgreSQL JSONB can reformat and reorder an otherwise unchanged attribute object.
        var attributes = entry.Property<string>(nameof(CatalogProduct.Attributes));
        if (attributes.IsModified && JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(attributes.OriginalValue),
                JsonSerializer.Deserialize<JsonElement>(attributes.CurrentValue!)))
            attributes.IsModified = false;
        return entry.Properties.Any(p => p.IsModified);
    }

    private static void Initialize(CatalogProductVariant variant, Guid productId, DateTime now)
    {
        variant.ProductId = productId;
        variant.Id = Guid.NewGuid();
        variant.LastSyncedAt = now;
    }
}
