namespace Cortex.Application.Catalog;

public sealed class CatalogOptions
{
    public int DefaultSyncIntervalMinutes { get; init; } = 30;
    public int MinimumSyncIntervalMinutes { get; init; } = 5;
    public int PollIntervalSeconds { get; init; } = 60;
    public int PageSize { get; init; } = 100;
    public int MaxProductsPerRun { get; init; } = 10_000;
    public int MaxVariantsPerProduct { get; init; } = 100;
    public int MaxVariantsPerRun { get; init; } = 50_000;
    public int MaxPagesPerRun { get; init; } = 200;
    public int BatchSize { get; init; } = 100;
    public int RequestTimeoutSeconds { get; init; } = 10;
    public int TransientRetries { get; init; } = 2;
    public int MaxResponseBytes { get; init; } = 8 * 1024 * 1024;
    public int MaxRunBytes { get; init; } = 64 * 1024 * 1024;
    public int LeaseSeconds { get; init; } = 120;
    public int VerificationConcurrency { get; init; } = 2;

    // Set only by the composition root after checking the host environment.
    public bool DevelopmentSimulator { get; set; }

    public void Validate()
    {
        if (MinimumSyncIntervalMinutes is < 1 or > 10080 ||
            DefaultSyncIntervalMinutes < MinimumSyncIntervalMinutes || DefaultSyncIntervalMinutes > 10080 ||
            PollIntervalSeconds is < 1 or > 3600 || PageSize is < 1 or > 1000 ||
            MaxProductsPerRun is < 1 or > 100_000 || MaxVariantsPerProduct is < 1 or > 500 ||
            MaxVariantsPerRun is < 1 or > 250_000 ||
            MaxPagesPerRun is < 1 or > 10_000 || BatchSize is < 1 or > 500 ||
            RequestTimeoutSeconds is < 1 or > 60 || TransientRetries is < 0 or > 4 ||
            MaxResponseBytes is < 1 or > 64 * 1024 * 1024 ||
            MaxRunBytes < MaxResponseBytes || MaxRunBytes > 256 * 1024 * 1024 ||
            LeaseSeconds < (RequestTimeoutSeconds + 5) * (TransientRetries + 1) || LeaseSeconds > 3600 ||
            VerificationConcurrency is < 1 or > 5)
            throw new InvalidOperationException("Invalid Catalog operational limits. See CATALOG_INTEGRATION.md.");
    }
}
