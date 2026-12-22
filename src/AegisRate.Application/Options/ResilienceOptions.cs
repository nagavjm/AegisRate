namespace AegisRate.Application.Options;

/// <summary>
/// Configurable retry, timeout, circuit breaker, and graceful degradation settings for Redis calls.
/// </summary>
public sealed class ResilienceOptions
{
    /// <summary>
    /// Configuration section name in appsettings.
    /// </summary>
    public const string SectionName = "Resilience";

    /// <summary>Per-attempt operation timeout in milliseconds.</summary>
    public int OperationTimeoutMs { get; set; } = 1500;

    /// <summary>Maximum number of retry attempts for transient Redis errors (bounded; never infinite).</summary>
    public int MaxRetryAttempts { get; set; } = 2;

    /// <summary>Initial backoff delay in milliseconds between retries (doubles each attempt).</summary>
    public int RetryBaseDelayMs { get; set; } = 100;

    /// <summary>Consecutive failed operations required to open the circuit breaker.</summary>
    public int CircuitBreakerFailureThreshold { get; set; } = 5;

    /// <summary>Duration in seconds the circuit remains open before allowing a half-open probe.</summary>
    public int CircuitBreakerBreakDurationSeconds { get; set; } = 30;

    /// <summary>
    /// When true, cache reads gracefully fall back to the origin provider if Redis is unavailable.
    /// </summary>
    public bool EnableCacheGracefulDegradation { get; set; } = true;
}
