using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Microsoft.Extensions.Caching.Memory;

namespace Cortex.Infrastructure.Catalog;

public sealed class MerchantCatalogClient(HttpClient client, ICatalogCredentialProtector credentials,
    ProductJsonMapper mapper, CatalogOptions options, IMemoryCache cooldowns, TimeProvider clock) : IMerchantCatalogClient
{
    public Task<Result<CatalogConnectionTest>> TestAsync(CatalogIntegration integration, CancellationToken ct) =>
        FetchAsync<CatalogConnectionTest>(integration, new(0, null, 1), null,
            (root, _, _, secret) => CatalogSample.Create(root, secret), ct);

    public Task<Result<MerchantPage>> GetProductsAsync(CatalogIntegration integration, MerchantPageRequest request,
        CancellationToken ct) =>
        FetchAsync(integration, request, null, (root, config, bytes, _) =>
            mapper.MapPage(root, config, request.MaxItems, bytes, integration.BaseUrl), ct);

    public Task<Result<CatalogProduct>> GetProductAsync(CatalogIntegration integration, string externalId, CancellationToken ct) =>
        FetchAsync(integration, null, externalId, (root, config, _, _) =>
            mapper.MapDetail(root, config.Mapping, externalId, integration.BaseUrl), ct);

    private async Task<Result<T>> FetchAsync<T>(CatalogIntegration integration, MerchantPageRequest? request,
        string? externalId, Func<JsonElement, CatalogConfiguration, int, string?, Result<T>> map, CancellationToken ct)
    {
        if (!integration.IsEnabled) return CatalogErrors.Disabled;
        if (externalId != null && integration.ProductDetailPath == null) return CatalogErrors.Unsupported;
        var config = CatalogConfiguration.Read(integration);
        var uri = MerchantRequestUri.Build(integration, config, request, externalId, options.DevelopmentSimulator);
        if (uri == null) return Error.Validation("Invalid merchant endpoint or unsupported query parameters.");

        string? secret = null;
        if (integration.AuthenticationType != CatalogAuthenticationType.None)
        {
            if (integration.AuthenticationType == CatalogAuthenticationType.ApiKey &&
                !MerchantEndpoint.ValidHeader(config.HeaderName)) return Error.Validation("Invalid API key header.");
            var result = credentials.Unprotect(integration);
            if (result.IsFailure) return result.Error;
            secret = result.Value;
        }

        var key = (integration.OrganizationId, integration.BaseUrl);
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (cooldowns.TryGetValue(key, out DateTimeOffset until) && until > clock.GetUtcNow())
                return CatalogErrors.RateLimited;

            Error error;
            var delay = TimeSpan.FromMilliseconds(250 * (1 << attempt));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.RequestTimeoutSeconds));
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, uri)
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact
                };
                message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if (integration.AuthenticationType == CatalogAuthenticationType.Bearer)
                    message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
                else if (integration.AuthenticationType == CatalogAuthenticationType.ApiKey)
                    message.Headers.Add(config.HeaderName!, secret);

                using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    if (response.Content.Headers.ContentLength > options.MaxResponseBytes) return CatalogErrors.TooLarge;
                    await response.Content.LoadIntoBufferAsync(options.MaxResponseBytes, timeout.Token);
                    var body = await response.Content.ReadAsByteArrayAsync(timeout.Token);
                    using var json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
                    var root = json.RootElement;
                    if (root.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) return CatalogErrors.InvalidResponse;
                    if (typeof(T) != typeof(CatalogConnectionTest) && secret != null && CatalogSample.ContainsCredential(root, secret))
                        return CatalogErrors.InvalidResponse;
                    return map(root, config, body.Length, secret);
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    return new Error(ErrorType.Validation, "The merchant rejected the credentials.", "merchant_authentication_failed");
                if (response.StatusCode == HttpStatusCode.NotFound && externalId != null) return CatalogErrors.NotFound;
                if (response.StatusCode is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
                    && (int)response.StatusCode < 500) return CatalogErrors.InvalidResponse;

                error = CatalogErrors.Connection;
                if (response.StatusCode == HttpStatusCode.TooManyRequests || response.Headers.RetryAfter != null)
                {
                    error = CatalogErrors.RateLimited;
                    var now = clock.GetUtcNow();
                    var retry = response.Headers.RetryAfter;
                    delay = retry?.Delta ?? retry?.Date - now ?? TimeSpan.FromSeconds(1);
                    if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
                    if (delay > TimeSpan.Zero)
                    {
                        var due = delay > DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + delay;
                        cooldowns.Set(key, due, due);
                    }
                    if (delay > TimeSpan.FromSeconds(5)) return error;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { error = CatalogErrors.Timeout; }
            catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
            {
                return CatalogErrors.TooLarge;
            }
            catch (HttpRequestException) { error = CatalogErrors.Connection; }
            catch (IOException) { error = CatalogErrors.Connection; }
            catch (JsonException) { return CatalogErrors.InvalidResponse; }
            catch (InvalidOperationException) { return CatalogErrors.InvalidResponse; }
            catch (FormatException) { return CatalogErrors.InvalidResponse; }

            if (attempt >= options.TransientRetries) return error;
            await Task.Delay(delay, clock, ct);
        }
    }
}
