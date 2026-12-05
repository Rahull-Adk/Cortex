using Cortex.Application.Interfaces;
using Cortex.Infrastructure.Messaging.Settings;
using Cortex.Infrastructure.Storage.Settings;
using Microsoft.Extensions.Options;

namespace Cortex.Infrastructure.Messaging;

public sealed class SqsIngestionQueue : IIngestionQueue
{
    private readonly SqsClientFactory _clients;
    private readonly SqsSettings _sqs;
    private readonly S3Settings _s3;

    public SqsIngestionQueue(SqsClientFactory clients, IOptions<SqsSettings> sqs, IOptions<S3Settings> s3)
    {
        _clients = clients;
        _sqs = sqs.Value;
        _s3 = s3.Value;
    }

    public async Task EnqueueAsync(IngestionJob job, CancellationToken ct = default)
    {
        var queueUrl = string.IsNullOrWhiteSpace(_sqs.JobsQueueUrl)
            ? throw new InvalidOperationException("Sqs:JobsQueueUrl is not configured.")
            : _sqs.JobsQueueUrl;
        var bucket = string.IsNullOrWhiteSpace(_s3.BucketName)
            ? throw new InvalidOperationException("S3:BucketName is not configured.")
            : _s3.BucketName;

        await _clients.Client.SendMessageAsync(queueUrl, IngestionContract.SerializeJob(job, bucket), ct);
    }
}
