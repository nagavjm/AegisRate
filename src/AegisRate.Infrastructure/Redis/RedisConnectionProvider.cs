using AegisRate.Application.Abstractions;
using AegisRate.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Infrastructure.Redis;

/// <summary>
/// Manages a shared, lazy <see cref="IConnectionMultiplexer"/> instance and exposes connectivity diagnostics.
/// </summary>
public interface IRedisConnectionProvider : IRedisConnectivityChecker, IDisposable
{
    /// <summary>
    /// Gets the shared <see cref="IConnectionMultiplexer"/> instance.
    /// </summary>
    IConnectionMultiplexer Connection { get; }

    /// <summary>
    /// Gets a Redis database instance using the default database index.
    /// </summary>
    IDatabase GetDatabase();
}

/// <summary>
/// Default thread-safe implementation of <see cref="IRedisConnectionProvider"/> backed by StackExchange.Redis.
/// </summary>
public sealed class RedisConnectionProvider : IRedisConnectionProvider
{
    private readonly RedisOptions _options;
    private readonly ILogger<RedisConnectionProvider> _logger;
    private readonly Lazy<ConnectionMultiplexer> _lazyConnection;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of <see cref="RedisConnectionProvider"/>.
    /// </summary>
    public RedisConnectionProvider(
        IOptions<RedisOptions> options,
        ILogger<RedisConnectionProvider> logger)
    {
        _options = options.Value;
        _logger = logger;
        _lazyConnection = new Lazy<ConnectionMultiplexer>(CreateConnection, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public IConnectionMultiplexer Connection
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _lazyConnection.Value;
        }
    }

    /// <inheritdoc />
    public IDatabase GetDatabase() => Connection.GetDatabase();

    /// <inheritdoc />
    public async Task<RedisConnectivityStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var multiplexer = _lazyConnection.Value;
            if (!multiplexer.IsConnected)
            {
                return new RedisConnectivityStatus(false, null, "Redis multiplexer is not currently connected.");
            }

            var latency = await multiplexer.GetDatabase().PingAsync().ConfigureAwait(false);
            return new RedisConnectivityStatus(true, latency.TotalMilliseconds, "Redis is reachable.");
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Redis connectivity check failed.");
            return new RedisConnectivityStatus(false, null, $"Redis connectivity check failed: {ex.GetType().Name}");
        }
    }

    private ConnectionMultiplexer CreateConnection()
    {
        var configOptions = ConfigurationOptions.Parse(_options.ConnectionString);
        configOptions.Ssl = _options.UseSsl || configOptions.Ssl;
        configOptions.ConnectTimeout = _options.ConnectTimeoutMs;
        configOptions.SyncTimeout = _options.SyncTimeoutMs;
        configOptions.ConnectRetry = _options.ConnectRetry;
        configOptions.AbortOnConnectFail = _options.AbortOnConnectFail;

        _logger.LogInformation(
            "Initializing Redis connection multiplexer (SSL={UseSsl}, ConnectTimeoutMs={ConnectTimeoutMs}, KeyPrefix={KeyPrefix}).",
            configOptions.Ssl,
            configOptions.ConnectTimeout,
            _options.KeyPrefix);

        var multiplexer = ConnectionMultiplexer.Connect(configOptions);

        multiplexer.ConnectionFailed += (_, args) =>
            _logger.LogWarning(
                "Redis connection failed (FailureType={FailureType}, ConnectionType={ConnectionType}).",
                args.FailureType,
                args.ConnectionType);

        multiplexer.ConnectionRestored += (_, args) =>
            _logger.LogInformation(
                "Redis connection restored (ConnectionType={ConnectionType}).",
                args.ConnectionType);

        return multiplexer;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_lazyConnection.IsValueCreated)
        {
            _lazyConnection.Value.Dispose();
        }
    }
}
