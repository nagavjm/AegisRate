namespace AegisRate.Application.Abstractions;

/// <summary>
/// Tracks rate limiting, Redis, and caching telemetry for structured logging and Azure Application Insights.
/// </summary>
public interface IAegisRateMetrics
{
    /// <summary>Records an incoming request evaluated by the rate limiter.</summary>
    void RecordRequest(bool allowed, string policyName);

    /// <summary>Records Redis operation latency in milliseconds.</summary>
    void RecordRedisLatency(string operation, double elapsedMs);

    /// <summary>Records a Redis connectivity or operation failure.</summary>
    void RecordRedisFailure(string operation);

    /// <summary>Records a cache hit or miss.</summary>
    void RecordCacheLookup(bool hit);

    /// <summary>Records a cache expiration or negative-cache event.</summary>
    void RecordCacheExpiration();

    /// <summary>Returns a point-in-time snapshot of collected metrics.</summary>
    AegisRateMetricsSnapshot GetSnapshot();
}

/// <summary>
/// Point-in-time summary of AegisRate telemetry counters.
/// </summary>
public sealed record AegisRateMetricsSnapshot(
    long TotalRequests,
    long AllowedRequests,
    long RejectedRequests,
    long RateLimitHitCount,
    long RedisConnectionFailures,
    long CacheHits,
    long CacheMisses,
    double CacheHitRatio,
    long CacheExpirationEvents);

