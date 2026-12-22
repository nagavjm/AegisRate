using AegisRate.Application.Options;
using AegisRate.Domain.Caching;
using AegisRate.Domain.RateLimiting;
using AegisRate.Infrastructure.Caching;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.RateLimiting;
using AegisRate.Infrastructure.Redis;
using AegisRate.Infrastructure.Resilience;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AegisRate.Tests;

/// <summary>
/// End-to-end tests against a real local Redis instance.
/// Set environment variable <c>AEGISRATE_RUN_REDIS_TESTS=true</c> to execute these tests.
/// </summary>
public sealed class RedisIntegrationTests
{
    private static bool IsEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("AEGISRATE_RUN_REDIS_TESTS"), "true", StringComparison.OrdinalIgnoreCase);

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("AEGISRATE_REDIS_CONNECTION") ?? "localhost:6379";

    [Fact]
    public async Task SlidingWindowLuaScript_EnforcesLimitInRealRedis()
    {
        if (!IsEnabled)
        {
            return;
        }

        var redisOptions = Options.Create(new RedisOptions
        {
            ConnectionString = ConnectionString,
            KeyPrefix = $"aegisrate:it:{Guid.NewGuid():N}:"
        });

        using var provider = new RedisConnectionProvider(redisOptions, NullLogger<RedisConnectionProvider>.Instance);
        var resilience = new RedisResiliencePolicy(Options.Create(new ResilienceOptions()), TimeProvider.System, NullLogger<RedisResiliencePolicy>.Instance);
        var limiter = new RedisSlidingWindowRateLimiter(provider, resilience, redisOptions, TimeProvider.System, NullLogger<RedisSlidingWindowRateLimiter>.Instance);

        var rule = new RateLimitRule("it-per-ip", 3, TimeSpan.FromSeconds(10));

        var d1 = await limiter.EvaluateAsync("client-1", rule);
        var d2 = await limiter.EvaluateAsync("client-1", rule);
        var d3 = await limiter.EvaluateAsync("client-1", rule);
        var d4 = await limiter.EvaluateAsync("client-1", rule);

        Assert.True(d1.IsAllowed);
        Assert.True(d2.IsAllowed);
        Assert.True(d3.IsAllowed);
        Assert.False(d4.IsAllowed);
        Assert.True(d4.RetryAfter > TimeSpan.Zero);
    }

    [Fact]
    public async Task CachePatterns_AndDataStructures_WorkInRealRedis()
    {
        if (!IsEnabled)
        {
            return;
        }

        var redisOptions = Options.Create(new RedisOptions
        {
            ConnectionString = ConnectionString,
            KeyPrefix = $"aegisrate:it:{Guid.NewGuid():N}:"
        });

        using var provider = new RedisConnectionProvider(redisOptions, NullLogger<RedisConnectionProvider>.Instance);
        var resilience = new RedisResiliencePolicy(Options.Create(new ResilienceOptions()), TimeProvider.System, NullLogger<RedisResiliencePolicy>.Instance);
        var origin = new InMemoryOriginResourceProvider(TimeProvider.System);
        var cache = new RedisDistributedCacheService(
            provider,
            origin,
            resilience,
            redisOptions,
            Options.Create(new CachingOptions()),
            Options.Create(new ResilienceOptions()),
            NullLogger<RedisDistributedCacheService>.Instance);

        var miss = await cache.GetResourceCacheAsideAsync("res-1");
        var hit = await cache.GetResourceCacheAsideAsync("res-1");
        var missingFirst = await cache.GetResourceCacheAsideAsync("no-such-id");
        var missingSecond = await cache.GetResourceCacheAsideAsync("no-such-id");
        var invalidated = await cache.InvalidateResourceAsync("res-1");

        Assert.Equal(CacheLookupOutcome.Miss, miss.Outcome);
        Assert.Equal(CacheLookupOutcome.Hit, hit.Outcome);
        Assert.Equal(CacheLookupOutcome.NotFound, missingFirst.Outcome);
        Assert.Equal(CacheLookupOutcome.NegativeHit, missingSecond.Outcome);
        Assert.True(invalidated);

        var demo = new RedisDataStructuresDemoService(provider, redisOptions);
        var snapshot = await demo.RunDemoAsync("it");
        Assert.Equal("aegisrate-string-value", snapshot.StringValue);
        Assert.Equal("sliding-window-counter", snapshot.HashValues["algorithm"]);
        Assert.Equal(3, snapshot.ListValues.Count);
        Assert.Equal(5, snapshot.SetMembers.Count);
        Assert.Equal(3, snapshot.SortedSetEntries.Count);
    }
}
