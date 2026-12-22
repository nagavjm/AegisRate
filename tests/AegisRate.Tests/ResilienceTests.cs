using AegisRate.Application.Options;
using AegisRate.Domain.Common;
using AegisRate.Infrastructure.Caching;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.Redis;
using AegisRate.Infrastructure.Resilience;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Tests;

public sealed class ResilienceTests
{
    [Fact]
    public async Task ExecuteAsync_RetriesTransientFailureAndSucceeds()
    {
        var policy = CreatePolicy(new ResilienceOptions
        {
            MaxRetryAttempts = 2,
            RetryBaseDelayMs = 10,
            CircuitBreakerFailureThreshold = 3
        });

        var attempts = 0;
        var result = await policy.ExecuteAsync(
            "test-op",
            _ =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "transient");
                }

                return Task.FromResult("ok");
            });

        Assert.Equal("ok", result);
        Assert.Equal(3, attempts);
        Assert.Equal(CircuitState.Closed, policy.State);
    }

    [Fact]
    public async Task ExecuteAsync_OpensCircuitAndFastFailsThenRecoversViaHalfOpen()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));
        var policy = CreatePolicy(new ResilienceOptions
        {
            MaxRetryAttempts = 0,
            CircuitBreakerFailureThreshold = 2,
            CircuitBreakerBreakDurationSeconds = 30
        }, clock);

        // Two consecutive failures open the circuit.
        await Assert.ThrowsAsync<RedisConnectionException>(() =>
            policy.ExecuteAsync<string>("op", _ => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down")));
        Assert.Equal(CircuitState.Closed, policy.State);

        await Assert.ThrowsAsync<RedisConnectionException>(() =>
            policy.ExecuteAsync<string>("op", _ => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down")));
        Assert.Equal(CircuitState.Open, policy.State);

        // While open, fast-fails without invoking action.
        var invokedWhileOpen = false;
        await Assert.ThrowsAsync<RedisCircuitOpenException>(() =>
            policy.ExecuteAsync("op", _ =>
            {
                invokedWhileOpen = true;
                return Task.FromResult("should-not-run");
            }));
        Assert.False(invokedWhileOpen);

        // Advance clock past break duration -> HalfOpen probe closes circuit on success.
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(CircuitState.HalfOpen, policy.State);

        var recovered = await policy.ExecuteAsync("op", _ => Task.FromResult("back"));
        Assert.Equal("back", recovered);
        Assert.Equal(CircuitState.Closed, policy.State);
    }

    [Fact]
    public async Task ExecuteAsync_EnforcesOperationTimeout()
    {
        var policy = CreatePolicy(new ResilienceOptions
        {
            OperationTimeoutMs = 60,
            MaxRetryAttempts = 0,
            CircuitBreakerFailureThreshold = 5
        });

        await Assert.ThrowsAsync<TimeoutException>(() =>
            policy.ExecuteAsync("slow-op", async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return "late";
            }));
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotRetryCallerCancellation()
    {
        var policy = CreatePolicy(new ResilienceOptions { MaxRetryAttempts = 3 });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var attempts = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            policy.ExecuteAsync("cancel-op", _ =>
            {
                attempts++;
                return Task.FromResult("nope");
            }, cts.Token));

        Assert.Equal(0, attempts);
        Assert.Equal(CircuitState.Closed, policy.State);
    }

    [Fact]
    public async Task CacheService_GracefullyDegradesToOriginWhenRedisCircuitIsOpen()
    {
        var origin = new InMemoryOriginResourceProvider(TimeProvider.System);
        var openPolicy = new AlwaysOpenPolicy();
        var cacheService = new RedisDistributedCacheService(
            new UnusedRedisProvider(),
            origin,
            openPolicy,
            Options.Create(new RedisOptions { KeyPrefix = "aegisrate:test:" }),
            Options.Create(new CachingOptions()),
            Options.Create(new ResilienceOptions { EnableCacheGracefulDegradation = true }),
            NullLogger<RedisDistributedCacheService>.Instance);

        var read = await cacheService.GetResourceCacheAsideAsync("res-1");
        Assert.NotNull(read.Value);
        Assert.Equal("res-1", read.Value.Id);

        var invalidated = await cacheService.InvalidateResourceAsync("res-1");
        Assert.False(invalidated);
    }

    private static RedisResiliencePolicy CreatePolicy(ResilienceOptions options, TimeProvider? clock = null)
        => new(Options.Create(options), clock ?? TimeProvider.System, NullLogger<RedisResiliencePolicy>.Instance);

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private sealed class AlwaysOpenPolicy : IRedisResiliencePolicy
    {
        public CircuitState State => CircuitState.Open;

        public Task<T> ExecuteAsync<T>(string operationName, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
            => throw new RedisCircuitOpenException("Simulated open circuit.");
    }

    private sealed class UnusedRedisProvider : IRedisConnectionProvider
    {
        public IConnectionMultiplexer Connection => throw new NotSupportedException();
        public IDatabase GetDatabase() => throw new NotSupportedException();
        public Task<AegisRate.Application.Abstractions.RedisConnectivityStatus> CheckAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public void Dispose() { }
    }
}
