namespace AegisRate.Domain.Caching;

/// <summary>
/// Describes how a cache read operation was satisfied.
/// </summary>
public enum CacheLookupOutcome
{
    /// <summary>Value was found in Redis cache.</summary>
    Hit = 0,

    /// <summary>Value was absent from cache, loaded from origin, and populated in cache.</summary>
    Miss = 1,

    /// <summary>A negative-cache sentinel was hit, avoiding an origin lookup for a missing key.</summary>
    NegativeHit = 2,

    /// <summary>Key was absent from both cache and origin; a negative-cache sentinel was stored if enabled.</summary>
    NotFound = 3
}

/// <summary>
/// Represents the result and telemetry of a distributed cache read operation.
/// </summary>
/// <typeparam name="T">Type of the cached value.</typeparam>
/// <param name="Value">The retrieved value, or <c>null</c> when not found.</param>
/// <param name="Outcome">How the read was satisfied.</param>
/// <param name="CacheKey">Fully qualified Redis key used.</param>
/// <param name="TtlApplied">TTL applied when populating the cache, if any.</param>
/// <param name="ElapsedMs">Operation latency in milliseconds.</param>
public sealed record CacheReadResult<T>(
    T? Value,
    CacheLookupOutcome Outcome,
    string CacheKey,
    TimeSpan? TtlApplied,
    double ElapsedMs);
