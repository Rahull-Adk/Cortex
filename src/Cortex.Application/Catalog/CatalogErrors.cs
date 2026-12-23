using Cortex.Application.Common;

namespace Cortex.Application.Catalog;

public static class CatalogErrors
{
    public static readonly Error NotConnected = Error.NotFound("Catalog integration not found.");
    public static readonly Error NotFound = Error.NotFound("Catalog product not found.");
    public static readonly Error Disabled = Error.Conflict("The catalog integration is disabled.");
    public static readonly Error Changed = Error.Conflict("The catalog configuration changed. Reload and try again.");
    public static readonly Error Unsupported = new(ErrorType.Conflict, "The merchant does not support this live operation.", "catalog_unsupported");
    public static readonly Error Connection = new(ErrorType.BadGateway, "The merchant could not be reached.", "merchant_unreachable");
    public static readonly Error Timeout = new(ErrorType.BadGateway, "The merchant request timed out.", "merchant_timeout");
    public static readonly Error InvalidResponse = new(ErrorType.BadGateway, "The merchant returned invalid product data.", "merchant_invalid_response");
    public static readonly Error RateLimited = new(ErrorType.RateLimited, "The merchant rate limit was reached. Try again later.", "merchant_rate_limited");
    public static readonly Error TooLarge = new(ErrorType.BadGateway, "The merchant response exceeds the configured size limit.", "merchant_too_large");
    public static readonly Error Credentials = new(ErrorType.Unavailable, "Merchant credential protection is unavailable.", "catalog_credentials_unavailable");
    public static readonly Error Mapping = new(ErrorType.Validation, "The mapped product collection must be a JSON array.", "catalog_mapping");
    public static readonly Error Cursor = new(ErrorType.Validation, "The cursor path must resolve to a string, number or explicit null.", "catalog_cursor");
}
