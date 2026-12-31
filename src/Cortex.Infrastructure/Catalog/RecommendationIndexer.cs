using Cortex.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cortex.Infrastructure.Catalog;

public sealed class RecommendationIndexer(CortexDbContext db, RecommendationClient client, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<bool> RunNextAsync(CancellationToken ct)
    {
        var job = await ClaimAsync(ct);
        if (job == null) return false;
        var owned = db.Set<RecommendationIndex>().Where(x => x.Id == job.Id && x.LeaseId == job.LeaseId);
        if (job.Retired)
        {
            await client.IngestAsync(job.OrganizationId, job.Id, [], prune: true, ct);
            await owned.ExecuteDeleteAsync(ct);
            return true;
        }

        // The normalizer takes at most 500 records. Each build uses a new scope so no batch
        // can prune an earlier one, and a failed build never displaces the last good index.
        const int size = 200;
        Guid? cursor = null;
        while (true)
        {
            var products = await db.CatalogProducts.AsNoTracking().Where(p => p.IntegrationId == job.IntegrationId &&
                    p.IsActive && (cursor == null || p.Id.CompareTo(cursor.Value) > 0))
                .OrderBy(p => p.Id).Take(size).Include(p => p.Variants.Where(v => v.IsActive))
                .AsSplitQuery().ToListAsync(ct);
            if (products.Count > 0)
            {
                if (await owned.Where(x => !x.Retired).ExecuteUpdateAsync(set =>
                        set.SetProperty(x => x.RetryAt, Now.AddMinutes(3)), ct) == 0) return true;
                await client.IngestAsync(job.OrganizationId, job.Id, products, prune: false, ct);
            }
            if (products.Count < size) break;
            cursor = products[^1].Id;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Take the same lock as catalog publication. Recheck after the last network call.
        var current = await db.CatalogIntegrations.FromSql($"""
            SELECT * FROM catalog_integrations WHERE id = {job.IntegrationId}
                AND version = {job.ConfigurationVersion} AND is_enabled FOR UPDATE
            """).AsNoTracking().ToListAsync(ct);
        if (current.Count == 0 || !await owned.AnyAsync(x => !x.Retired, ct)) return true;
        await db.Set<RecommendationIndex>().Where(x => x.IntegrationId == job.IntegrationId && x.Ready && !x.Retired)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Retired, true), ct);
        if (await owned.ExecuteUpdateAsync(set => set.SetProperty(x => x.Ready, true)
                .SetProperty(x => x.LeaseId, (Guid?)null).SetProperty(x => x.RetryAt, Now), ct) == 1)
            await transaction.CommitAsync(ct);
        return true;
    }

    private async Task<RecommendationIndex?> ClaimAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = (await db.Set<RecommendationIndex>().FromSql($"""
            SELECT x.* FROM catalog_recommendation_indexes x
            LEFT JOIN catalog_integrations i ON i.id = x.integration_id AND i.version = x.configuration_version
                AND i.is_enabled AND i.organization_id = x.organization_id
            LEFT JOIN organizations o ON o.id = i.organization_id AND o.is_active
            WHERE x.retry_at <= {Now} AND (NOT x.ready OR x.retired OR o.id IS NULL)
            ORDER BY x.retry_at, x.id LIMIT 1 FOR UPDATE OF x SKIP LOCKED
            """).ToListAsync(ct)).SingleOrDefault();
        if (job == null) return null;
        job.Retired |= !await db.CatalogIntegrations.AnyAsync(i => i.Id == job.IntegrationId &&
            i.OrganizationId == job.OrganizationId && i.IsEnabled && i.Version == job.ConfigurationVersion &&
            db.Organizations.Any(o => o.Id == i.OrganizationId && o.IsActive), ct);
        job.LeaseId = Guid.NewGuid();
        job.RetryAt = Now.AddMinutes(3);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.Entry(job).State = EntityState.Detached;
        return job;
    }
}

internal sealed class RecommendationWorker(IServiceScopeFactory scopes, ILogger<RecommendationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<RecommendationIndexer>().RunNextAsync(stoppingToken))
                    continue;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Recommendation indexing failed with {ExceptionType}. Will retry.", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
