namespace AegisRate.Domain.Common;

/// <summary>
/// Exception thrown when the Redis circuit breaker is open and calls are fast-failed to protect the system.
/// </summary>
public sealed class RedisCircuitOpenException : TimeoutException
{
    /// <summary>
    /// Initializes a new instance of <see cref="RedisCircuitOpenException"/>.
    /// </summary>
    public RedisCircuitOpenException(string message)
        : base(message)
    {
    }
}
