namespace Cortex.Infrastructure.Messaging.Settings;

public class SqsSettings
{
    public string Region { get; set; } = "us-east-1";
    public string? ServiceUrl { get; set; }
    public string? AccessKeyId { get; set; }
    public string? SecretAccessKey { get; set; }

    public string? JobsQueueUrl { get; set; }
    public string? ResultsQueueUrl { get; set; }

    public int DispatchIntervalSeconds { get; set; } = 5;
    public int DispatchBatchSize { get; set; } = 10;
    public int IngestionTimeoutMinutes { get; set; } = 120;
}
