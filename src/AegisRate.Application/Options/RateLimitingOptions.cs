using AegisRate.Domain.RateLimiting;

namespace AegisRate.Application.Options;

/// <summary>
/// Configurable limits and behavior for distributed rate limiting strategies.
/// </summary>
public sealed class RateLimitingOptions
{
    /// <summary>
    /// Configuration section name in appsettings.
    /// </summary>
    public const string SectionName = "RateLimiting";

    /// <summary>
    /// Enables or disables rate limiting middleware globally.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Behavior when Redis is unavailable or times out during rate limit evaluation.
    /// </summary>
    public RateLimitFailureMode FailureMode { get; set; } = RateLimitFailureMode.FailOpen;

    /// <summary>
    /// Header name used to read API key client identification.
    /// </summary>
    public string ApiKeyHeaderName { get; set; } = "X-Api-Key";

    /// <summary>
    /// Header name used to read tenant identification when no tenant claim is present.
    /// </summary>
    public string TenantIdHeaderName { get; set; } = "X-Tenant-Id";

    /// <summary>
    /// IP addresses of trusted reverse proxies allowed to supply <c>X-Forwarded-For</c>.
    /// </summary>
    public List<string> TrustedProxies { get; set; } = new();

    /// <summary>
    /// Path prefixes excluded from rate limiting (e.g., Swagger UI).
    /// </summary>
    public List<string> ExcludedPathPrefixes { get; set; } = new() { "/swagger", "/favicon.ico" };

    /// <summary>Global rate limit across all requests.</summary>
    public StrategyLimitOptions Global { get; set; } = new() { Enabled = true, Limit = 10_000, WindowSeconds = 60 };

    /// <summary>Per-IP address rate limit.</summary>
    public StrategyLimitOptions PerIp { get; set; } = new() { Enabled = true, Limit = 100, WindowSeconds = 60 };

    /// <summary>Per-authenticated-user rate limit.</summary>
    public StrategyLimitOptions PerUser { get; set; } = new() { Enabled = true, Limit = 200, WindowSeconds = 60 };

    /// <summary>Per-API-key rate limit.</summary>
    public StrategyLimitOptions PerApiKey { get; set; } = new() { Enabled = true, Limit = 500, WindowSeconds = 60 };

    /// <summary>Per-tenant rate limit.</summary>
    public StrategyLimitOptions PerTenant { get; set; } = new() { Enabled = true, Limit = 1_000, WindowSeconds = 60 };

    /// <summary>
    /// Endpoint-specific rate limit overrides (e.g., login endpoint: 5 requests/minute).
    /// </summary>
    public List<EndpointLimitOptions> EndpointRules { get; set; } = new();
}

/// <summary>
/// Limit settings for a single rate limiting strategy.
/// </summary>
public sealed class StrategyLimitOptions
{
    /// <summary>Whether this strategy is active.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Maximum allowed requests per window.</summary>
    public int Limit { get; set; } = 100;

    /// <summary>Window duration in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// Endpoint-specific rate limit rule configuration.
/// </summary>
public sealed class EndpointLimitOptions
{
    /// <summary>HTTP method (e.g., <c>POST</c>) or <c>*</c> for any method.</summary>
    public string Method { get; set; } = "*";

    /// <summary>Path prefix to match (case-insensitive).</summary>
    public string PathPrefix { get; set; } = "/";

    /// <summary>Logical rule name.</summary>
    public string Name { get; set; } = "endpoint";

    /// <summary>Maximum allowed requests per window.</summary>
    public int Limit { get; set; } = 60;

    /// <summary>Window duration in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;
}
