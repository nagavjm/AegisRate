namespace AegisRate.Domain.RateLimiting;

/// <summary>
/// Supported distributed rate limiting identification strategies.
/// </summary>
public enum RateLimitStrategy
{
    /// <summary>Applies a single shared limit across all traffic.</summary>
    Global = 0,

    /// <summary>Applies a limit per client IP address.</summary>
    PerIp = 1,

    /// <summary>Applies a limit per authenticated user identifier.</summary>
    PerUser = 2,

    /// <summary>Applies a limit per API key client.</summary>
    PerApiKey = 3,

    /// <summary>Applies a limit per tenant identifier.</summary>
    PerTenant = 4,

    /// <summary>Applies a limit per HTTP endpoint pattern.</summary>
    PerEndpoint = 5
}

/// <summary>
/// Controls middleware behavior when Redis is unavailable during rate limit evaluation.
/// </summary>
public enum RateLimitFailureMode
{
    /// <summary>Allow requests through when Redis cannot be reached (prioritizes availability).</summary>
    FailOpen = 0,

    /// <summary>Reject requests with HTTP 503 when Redis cannot be reached (prioritizes strict protection).</summary>
    FailClosed = 1
}
