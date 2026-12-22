namespace AegisRate.Application.Abstractions;

/// <summary>
/// Represents the connectivity status of the configured Redis instance.
/// </summary>
/// <param name="IsConnected">Indicates whether Redis is currently connected.</param>
/// <param name="LatencyMs">Round-trip ping latency in milliseconds when reachable.</param>
/// <param name="Message">Diagnostic message describing the connectivity state.</param>
public sealed record RedisConnectivityStatus(
    bool IsConnected,
    double? LatencyMs,
    string Message);

/// <summary>
/// Abstraction for checking Redis connectivity without coupling the Application layer to a Redis client library.
/// </summary>
public interface IRedisConnectivityChecker
{
    /// <summary>
    /// Checks connectivity to the configured Redis instance.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token for the operation.</param>
    /// <returns>The current <see cref="RedisConnectivityStatus"/>.</returns>
    Task<RedisConnectivityStatus> CheckAsync(CancellationToken cancellationToken = default);
}
