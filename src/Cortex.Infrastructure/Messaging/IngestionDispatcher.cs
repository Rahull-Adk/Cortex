using Cortex.Application.Ingestion;
using Cortex.Infrastructure.Messaging.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cortex.Infrastructure.Messaging;

public sealed class IngestionDispatcher : BackgroundService
{
    private static readonly TimeSpan StuckCheckInterval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly SqsSettings _settings;
    private readonly ILogger<IngestionDispatcher> _logger;

    public IngestionDispatcher(IServiceScopeFactory scopes, IOptions<SqsSettings> settings, ILogger<IngestionDispatcher> logger)
    {
        _scopes = scopes;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_settings.JobsQueueUrl))
        {
            _logger.LogInformation("Ingestion queueing is disabled because Sqs:JobsQueueUrl is not set.");
            return;
        }

        var batchSize = Math.Max(1, _settings.DispatchBatchSize);
        var timeout = TimeSpan.FromMinutes(Math.Max(1, _settings.IngestionTimeoutMinutes));
        var nextStuckCheck = DateTime.MinValue;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, _settings.DispatchIntervalSeconds)));
        try
        {
            do
            {
                try
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var ingestion = scope.ServiceProvider.GetRequiredService<IngestionService>();

                    await ingestion.DispatchPendingAsync(batchSize, stoppingToken);

                    if (DateTime.UtcNow >= nextStuckCheck)
                    {
                        await ingestion.FailStuckAsync(timeout, batchSize, stoppingToken);
                        nextStuckCheck = DateTime.UtcNow + StuckCheckInterval;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Ingestion dispatch round failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
