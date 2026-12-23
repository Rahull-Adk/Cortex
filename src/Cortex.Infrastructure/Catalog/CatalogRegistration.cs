using System.Security.Cryptography.X509Certificates;
using Cortex.Application.Catalog;
using Cortex.Application.Interfaces;
using Cortex.Infrastructure.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cortex.Infrastructure.Catalog;

internal static class CatalogRegistration
{
    public static void AddCatalog(this IServiceCollection services, IConfiguration configuration, bool development)
    {
        var section = configuration.GetSection("Catalog");
        var options = section.Get<CatalogOptions>() ?? new();
        options.DevelopmentSimulator = development && section.GetValue<bool>("EnableDevelopmentSimulator");
        options.Validate();
        services.AddSingleton(options);
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddSingleton<ProductJsonMapper>();
        services.AddMemoryCache();
        services.AddHttpClient<IMerchantCatalogClient, MerchantCatalogClient>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(() => MerchantTransport.Create(options));
        services.AddHostedService<CatalogSyncWorker>();

        var directory = section["Protection:KeyDirectory"];
        var certificatePath = section["Protection:CertificatePath"];
        var configured = !string.IsNullOrWhiteSpace(directory) && !string.IsNullOrWhiteSpace(certificatePath);
        var protection = services.AddDataProtection();
        if (configured)
        {
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(certificatePath!,
                section["Protection:CertificatePassword"], X509KeyStorageFlags.EphemeralKeySet);
            using var publicKey = certificate.GetRSAPublicKey();
            if (!certificate.HasPrivateKey || publicKey == null)
                throw new InvalidOperationException("Catalog key protection requires an RSA certificate with a private key.");
            protection.SetApplicationName("Cortex").PersistKeysToFileSystem(new DirectoryInfo(directory!))
                .ProtectKeysWithCertificate(certificate);
        }
        else if (!string.IsNullOrWhiteSpace(directory) || !string.IsNullOrWhiteSpace(certificatePath))
            throw new InvalidOperationException("Configure both the catalog key directory and its protection certificate.");

        // Public catalogs still work without secrets. Never persist credentials under ephemeral production keys.
        services.AddSingleton<ICatalogCredentialProtector>(sp =>
            new CatalogCredentialProtector(configured || development ? sp.GetRequiredService<IDataProtectionProvider>() : null));
    }
}
