using System.Security.Cryptography;
using Cortex.Application.Catalog;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Microsoft.AspNetCore.DataProtection;

namespace Cortex.Infrastructure.Catalog;

public sealed class CatalogCredentialProtector(IDataProtectionProvider? provider) : ICatalogCredentialProtector
{
    public Result<string> Protect(Guid organizationId, string origin, string value)
    {
        if (provider == null) return CatalogErrors.Credentials;
        try { return Protector(organizationId, origin).Protect(value); }
        catch (CryptographicException) { return CatalogErrors.Credentials; }
    }

    public Result<string> Unprotect(CatalogIntegration integration)
    {
        if (provider == null || integration.EncryptedCredentials == null) return CatalogErrors.Credentials;
        try { return Protector(integration.OrganizationId, integration.BaseUrl).Unprotect(integration.EncryptedCredentials); }
        catch (CryptographicException) { return CatalogErrors.Credentials; }
    }

    private IDataProtector Protector(Guid organizationId, string origin) =>
        provider!.CreateProtector("Cortex.Catalog.MerchantCredentials.v1", organizationId.ToString("N"), origin);
}
