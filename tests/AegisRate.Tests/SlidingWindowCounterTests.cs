using AegisRate.Application;
using AegisRate.Application.Abstractions;
using AegisRate.Domain.RateLimiting;
using AegisRate.Infrastructure;
using AegisRate.Infrastructure.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace AegisRate.Tests;

public sealed class SlidingWindowCounterTests
{
    private static readonly DateTimeOffset FixedReset = DateTimeOffset.FromUnixTimeSeconds(1_700_000_060);

    [Fact]
    public void RateLimitRule_ValidatesArguments()
    {
        Assert.Throws<ArgumentException>(() => new RateLimitRule(" ", 10, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateLimitRule("per-ip", 0, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateLimitRule("per-ip", 10, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(60_000, 0, 1.0)]
    [InlineData(60_000, 15_000, 0.75)]
    [InlineData(60_000, 30_000, 0.5)]
    [InlineData(60_000, 45_000, 0.25)]
    [InlineData(60_000, 60_000, 0.0)]
    [InlineData(60_000, -5_000, 1.0)]
    [InlineData(60_000, 70_000, 0.0)]
    public void CalculatePreviousWindowWeight_ComputesAndClampsCorrectly(
        long windowMs,
        long elapsedMs,
        double expectedWeight)
    {
        var weight = SlidingWindowCalculator.CalculatePreviousWindowWeight(windowMs, elapsedMs);
        Assert.Equal(expectedWeight, weight, precision: 6);
    }

    [Fact]
    public void GetWindowBoundaries_AlignsToWindowEpoch()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_015_250);
        var window = TimeSpan.FromSeconds(60);

        var (currentStart, previousStart, elapsed, resetAt) =
            SlidingWindowCalculator.GetWindowBoundaries(now, window);

        Assert.Equal(0, currentStart % 60_000);
        Assert.Equal(currentStart - 60_000, previousStart);
        Assert.Equal(now.ToUnixTimeMilliseconds() - currentStart, elapsed);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(currentStart + 60_000), resetAt);
    }

    [Fact]
    public void Evaluate_AllowsRequestWhenWeightedCountFitsWithinLimit()
    {
        var rule = new RateLimitRule("per-ip", 10, TimeSpan.FromSeconds(60));

        // 25% into current window => prev weight = 0.75
        // Weighted before = 2 + (8 * 0.75) = 8.0; if allowed => 9.0 <= 10
        var decision = SlidingWindowCalculator.Evaluate(
            rule,
            currentWindowCount: 2,
            previousWindowCount: 8,
            elapsedMs: 15_000,
            resetAtUtc: FixedReset);

        Assert.True(decision.IsAllowed);
        Assert.Equal(3, decision.CurrentWindowCount);
        Assert.Equal(8, decision.PreviousWindowCount);
        Assert.Equal(0.75, decision.PreviousWindowWeight, precision: 6);
        Assert.Equal(9.0, decision.WeightedCount, precision: 6);
        Assert.Equal(1, decision.Remaining);
        Assert.Equal(TimeSpan.Zero, decision.RetryAfter);
    }

    [Fact]
    public void Evaluate_AllowsExactLimitBoundary()
    {
        var rule = new RateLimitRule("login", 5, TimeSpan.FromSeconds(60));

        // prev=4, elapsed=30s => weight=0.5 => weightedBefore = 2 + 2 = 4; if allowed => 5 == limit
        var decision = SlidingWindowCalculator.Evaluate(
            rule,
            currentWindowCount: 2,
            previousWindowCount: 4,
            elapsedMs: 30_000,
            resetAtUtc: FixedReset);

        Assert.True(decision.IsAllowed);
        Assert.Equal(3, decision.CurrentWindowCount);
        Assert.Equal(5.0, decision.WeightedCount, precision: 6);
        Assert.Equal(0, decision.Remaining);
    }

    [Fact]
    public void Evaluate_RejectsWithoutIncrementingAndComputesRetryAfter()
    {
        var rule = new RateLimitRule("per-ip", 10, TimeSpan.FromSeconds(60));

        // 15s into window => weight = 0.75
        // prev = 8, curr = 4 => weightedBefore = 4 + 6 = 10; weightedIfAllowed = 11 > 10
        var decision = SlidingWindowCalculator.Evaluate(
            rule,
            currentWindowCount: 4,
            previousWindowCount: 8,
            elapsedMs: 15_000,
            resetAtUtc: FixedReset);

        Assert.False(decision.IsAllowed);
        Assert.Equal(4, decision.CurrentWindowCount);
        Assert.Equal(10.0, decision.WeightedCount, precision: 6);
        Assert.Equal(0, decision.Remaining);
        Assert.True(decision.RetryAfter > TimeSpan.Zero);
        Assert.True(decision.RetryAfter <= TimeSpan.FromSeconds(45));
    }

    [Fact]
    public void Evaluate_RejectsWithRemainingWindowWhenPreviousCountIsZero()
    {
        var rule = new RateLimitRule("per-ip", 5, TimeSpan.FromSeconds(60));

        var decision = SlidingWindowCalculator.Evaluate(
            rule,
            currentWindowCount: 5,
            previousWindowCount: 0,
            elapsedMs: 20_000,
            resetAtUtc: FixedReset);

        Assert.False(decision.IsAllowed);
        Assert.Equal(TimeSpan.FromSeconds(40), decision.RetryAfter);
    }

    [Fact]
    public void LuaScriptLoader_LoadsEmbeddedSlidingWindowScript()
    {
        var script = LuaScriptLoader.Load(LuaScriptLoader.SlidingWindowCounterResource);

        Assert.False(string.IsNullOrWhiteSpace(script));
        Assert.Contains("redis.call('GET', previousKey)", script);
        Assert.Contains("redis.call('GET', currentKey)", script);
        Assert.Contains("redis.call('INCR', currentKey)", script);
        Assert.Contains("redis.call('PEXPIRE', currentKey, ttlMs)", script);
    }

    [Fact]
    public void BuildWindowKeys_UsesMatchingHashTagAndSanitizesBraces()
    {
        var (currentKey, previousKey) = RedisSlidingWindowRateLimiter.BuildWindowKeys(
            "aegisrate:test:",
            "per-ip",
            "10.0.0.1{proxy}",
            1_700_000_040_000,
            1_699_999_980_000);

        Assert.Equal("aegisrate:test:rl:{per-ip:10.0.0.1_proxy_}:1700000040000", currentKey);
        Assert.Equal("aegisrate:test:rl:{per-ip:10.0.0.1_proxy_}:1699999980000", previousKey);
    }

    [Fact]
    public void ParseDecision_MapsAllowedAndRejectedScriptResponses()
    {
        var allowedResult = RedisResult.Create(new RedisResult[]
        {
            RedisResult.Create(1L),
            RedisResult.Create(3L),
            RedisResult.Create(8L),
            RedisResult.Create((RedisValue)"0.750000000000"),
            RedisResult.Create((RedisValue)"9.000000000000"),
            RedisResult.Create(1L),
            RedisResult.Create(0L)
        });

        var allowed = RedisSlidingWindowRateLimiter.ParseDecision(allowedResult, 10, FixedReset);
        Assert.True(allowed.IsAllowed);
        Assert.Equal(3, allowed.CurrentWindowCount);
        Assert.Equal(0.75, allowed.PreviousWindowWeight, precision: 6);
        Assert.Equal(9.0, allowed.WeightedCount, precision: 6);
        Assert.Equal(1, allowed.Remaining);
        Assert.Equal(TimeSpan.Zero, allowed.RetryAfter);

        var rejectedResult = RedisResult.Create(new RedisResult[]
        {
            RedisResult.Create(0L),
            RedisResult.Create(4L),
            RedisResult.Create(8L),
            RedisResult.Create((RedisValue)"0.750000000000"),
            RedisResult.Create((RedisValue)"10.000000000000"),
            RedisResult.Create(0L),
            RedisResult.Create(7500L)
        });

        var rejected = RedisSlidingWindowRateLimiter.ParseDecision(rejectedResult, 10, FixedReset);
        Assert.False(rejected.IsAllowed);
        Assert.Equal(4, rejected.CurrentWindowCount);
        Assert.Equal(0, rejected.Remaining);
        Assert.Equal(TimeSpan.FromMilliseconds(7500), rejected.RetryAfter);
    }

    [Fact]
    public void AddInfrastructure_RegistersSlidingWindowRateLimiter()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Redis:ConnectionString"] = "localhost:6379",
                ["Redis:KeyPrefix"] = "aegisrate:test:"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication();
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();
        var limiter = provider.GetRequiredService<ISlidingWindowRateLimiter>();

        Assert.IsType<RedisSlidingWindowRateLimiter>(limiter);
    }
}
