using Cortex.Application.Catalog;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cortex.Infrastructure.Catalog;

internal sealed class CatalogSyncWorker(IServiceScopeFactory scopes, CatalogOptions options,
    CatalogSyncSignal signal, ILogger<CatalogSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(options.PollIntervalSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<CatalogSyncService>();
                if (await service.RunNextAsync(stoppingToken)) continue;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Catalog worker failed with {ExceptionType}. Retrying on the next poll.", ex.GetType().Name);
            }
            await signal.WaitAsync(interval, stoppingToken);
        }
    }
}
