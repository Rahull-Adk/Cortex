using Amazon.SQS.Model;
using Cortex.Application.Ingestion;
using Cortex.Infrastructure.Messaging.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cortex.Infrastructure.Messaging;

public sealed class IngestionResultsConsumer : BackgroundService
{
    private static readonly TimeSpan ErrorBackoff = TimeSpan.FromSeconds(5);

    private readonly SqsClientFactory _clients;
    private readonly IServiceScopeFactory _scopes;
    private readonly SqsSettings _settings;
    private readonly ILogger<IngestionResultsConsumer> _logger;

    public IngestionResultsConsumer(
        SqsClientFactory clients,
        IServiceScopeFactory scopes,
        IOptions<SqsSettings> settings,
        ILogger<IngestionResultsConsumer> logger)
    {
        _clients = clients;
        _scopes = scopes;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var queueUrl = _settings.ResultsQueueUrl;
        if (string.IsNullOrWhiteSpace(queueUrl))
        {
            _logger.LogInformation("Ingestion results are not consumed because Sqs:ResultsQueueUrl is not set.");
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                List<Message> messages;
                try
                {
                    var response = await _clients.Client.ReceiveMessageAsync(
                        new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 20 },
                        stoppingToken);
                    messages = response.Messages ?? [];
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Receiving ingestion results failed. Retrying shortly.");
                    await Task.Delay(ErrorBackoff, stoppingToken);
                    continue;
                }

                foreach (var message in messages)
                    await HandleAsync(queueUrl, message, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task HandleAsync(string queueUrl, Message message, CancellationToken ct)
    {
        if (!IngestionContract.TryParseResult(message.Body, out var result, out var problem))
        {
            _logger.LogWarning(
                "Ingestion result message {MessageId} rejected: {Problem}. It stays on the queue until it moves to the dead-letter queue.",
                message.MessageId, problem);
            return;
        }

        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var ingestion = scope.ServiceProvider.GetRequiredService<IngestionService>();

            var applied = await ingestion.ApplyResultAsync(result, ct);
            if (applied.IsFailure)
                return;

            await _clients.Client.DeleteMessageAsync(queueUrl, message.ReceiptHandle, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Ingestion result message {MessageId} could not be applied. It will be retried.", message.MessageId);
        }
    }
}
