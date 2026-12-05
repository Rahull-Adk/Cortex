using Amazon;
using Amazon.Runtime;
using Amazon.SQS;
using Cortex.Infrastructure.Messaging.Settings;
using Microsoft.Extensions.Options;

namespace Cortex.Infrastructure.Messaging;

public sealed class SqsClientFactory : IDisposable
{
    private readonly Lazy<AmazonSQSClient> _client;

    public SqsClientFactory(IOptions<SqsSettings> settings)
    {
        var value = settings.Value;
        _client = new Lazy<AmazonSQSClient>(() => Create(value));
    }

    public IAmazonSQS Client => _client.Value;

    public void Dispose()
    {
        if (_client.IsValueCreated)
            _client.Value.Dispose();
    }

    private static AmazonSQSClient Create(SqsSettings settings)
    {
        var config = new AmazonSQSConfig();
        if (string.IsNullOrWhiteSpace(settings.ServiceUrl))
        {
            if (string.IsNullOrWhiteSpace(settings.Region))
                throw new InvalidOperationException("Sqs:Region is not configured.");
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(settings.Region);
        }
        else
        {
            config.ServiceURL = settings.ServiceUrl;
            config.AuthenticationRegion = settings.Region;
        }

        if (string.IsNullOrWhiteSpace(settings.AccessKeyId) || string.IsNullOrWhiteSpace(settings.SecretAccessKey))
            return new AmazonSQSClient(config);

        return new AmazonSQSClient(new BasicAWSCredentials(settings.AccessKeyId, settings.SecretAccessKey), config);
    }
}
