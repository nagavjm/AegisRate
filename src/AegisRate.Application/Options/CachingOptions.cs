namespace AegisRate.Application.Options;

/// <summary>
/// Configurable TTL, jitter, negative caching, and cache stampede protection settings.
/// </summary>
public sealed class CachingOptions
{
    /// <summary>
    /// Configuration section name in appsettings.
    /// </summary>
    public const string SectionName = "Caching";

    /// <summary>Base TTL in seconds for cached resources.</summary>
    public int DefaultTtlSeconds { get; set; } = 60;

    /// <summary>TTL in seconds for negative-cache sentinels (prevents cache penetration).</summary>
    public int NegativeCacheTtlSeconds { get; set; } = 15;

    /// <summary>Maximum random jitter in seconds added to base TTL (prevents cache avalanche).</summary>
    public int MaxJitterSeconds { get; set; } = 10;

    /// <summary>Distributed lock TTL in seconds for cache stampede protection.</summary>
    public int StampedeLockTtlSeconds { get; set; } = 5;

    /// <summary>Delay in milliseconds between lock retry attempts for stampede waiters.</summary>
    public int StampedeLockWaitMs { get; set; } = 100;

    /// <summary>Maximum retry attempts while waiting for another caller to populate the cache.</summary>
    public int StampedeMaxRetries { get; set; } = 15;
}
