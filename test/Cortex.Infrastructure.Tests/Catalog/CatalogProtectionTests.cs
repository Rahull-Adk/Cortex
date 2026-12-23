using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Cortex.Application.Catalog;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cortex.Infrastructure.Tests.Catalog;

public sealed class CatalogProtectionTests
{
    [Fact]
    public void ProtectedKeyRingWorksAfterRestartAndBindsCredentialsToOrganizationAndOrigin()
    {
        var temp = Directory.CreateTempSubdirectory("cortex-catalog-protection-");
        try
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=catalog-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
            var path = Path.Combine(temp.FullName, "certificate.pfx");
            var password = Guid.NewGuid().ToString("N");
            File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
            var directory = Directory.CreateDirectory(Path.Combine(temp.FullName, "shared-keys"));
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Catalog:Protection:KeyDirectory"] = directory.FullName,
                ["Catalog:Protection:CertificatePath"] = path,
                ["Catalog:Protection:CertificatePassword"] = password
            }).Build();

            var org = Guid.NewGuid();
            const string origin = "https://merchant.example";
            string encrypted;
            using (var first = new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider())
            {
                var writer = first.GetRequiredService<ICatalogCredentialProtector>();
                encrypted = writer.Protect(org, origin, Merchants.Secret).Value;
                Assert.DoesNotContain(Merchants.Secret, encrypted);
            }

            var xml = File.ReadAllText(Assert.Single(directory.GetFiles("key-*.xml")).FullName);
            Assert.Contains("EncryptedData", xml);
            Assert.DoesNotContain("<masterKey", xml);

            CatalogIntegration Stored(Guid id, string url) => new()
            {
                OrganizationId = id,
                BaseUrl = url,
                Name = "Store",
                ProductsPath = "/products",
                Configuration = "{}",
                EncryptedCredentials = encrypted
            };

            using var replica = new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
            var reader = replica.GetRequiredService<ICatalogCredentialProtector>();
            Assert.Equal(Merchants.Secret, reader.Unprotect(Stored(org, origin)).Value);
            Assert.Equal(CatalogErrors.Credentials, reader.Unprotect(Stored(Guid.NewGuid(), origin)).Error);
            Assert.Equal(CatalogErrors.Credentials, reader.Unprotect(Stored(org, "https://elsewhere.example")).Error);
        }
        finally { temp.Delete(recursive: true); }
    }
}
