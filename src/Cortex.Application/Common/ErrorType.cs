namespace Cortex.Application.Common;

public enum ErrorType
{
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    PaymentRequired,
    BadGateway,
    RateLimited,
    Unavailable,
}
