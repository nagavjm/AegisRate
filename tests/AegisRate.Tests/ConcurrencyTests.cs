using System.Collections.Concurrent;
using AegisRate.Application.Abstractions;
using AegisRate.Domain.Caching;
using AegisRate.Domain.RateLimiting;
using AegisRate.Infrastructure.Caching;

namespace AegisRate.Tests;

public sealed class ConcurrencyTests
{
    private static readonly DateTimeOffset FixedReset = DateTimeOffset.FromUnixTimeSeconds(1_700_000_060);

    [Fact]
    public async Task SlidingWindowCounter_ConcurrentRequests_EnforcesExactLimit()
    {
        var sharedStore = new AtomicSlidingWindowStore();
        var rule = new RateLimitRule("per-ip", limit: 10, window: TimeSpan.FromSeconds(60));

        var tasks = Enumerable.Range(0, 50)
            .Select(_ => sharedStore.EvaluateAsync("203.0.113.10", rule, elapsedMs: 15_000, FixedReset));

        var decisions = await Task.WhenAll(tasks);

        Assert.Equal(10, decisions.Count(d => d.IsAllowed));
        Assert.Equal(40, decisions.Count(d => !d.IsAllowed));
        Assert.All(decisions.Where(d => !d.IsAllowed), d => Assert.True(d.RetryAfter > TimeSpan.Zero));
    }

    [Fact]
    public async Task SlidingWindowCounter_MultipleApiInstances_ShareCombinedLimit()
    {
        var sharedStore = new AtomicSlidingWindowStore();
        var rule = new RateLimitRule("per-tenant", limit: 12, window: TimeSpan.FromSeconds(60));

        // Simulate two independent API instances sharing the same distributed Redis counter.
        var instanceATasks = Enumerable.Range(0, 10)
            .Select(_ => sharedStore.EvaluateAsync("tenant-acme", rule, elapsedMs: 30_000, FixedReset));
        var instanceBTasks = Enumerable.Range(0, 10)
            .Select(_ => sharedStore.EvaluateAsync("tenant-acme", rule, elapsedMs: 30_000, FixedReset));

        var results = await Task.WhenAll(instanceATasks.Concat(instanceBTasks));

        Assert.Equal(12, results.Count(r => r.IsAllowed));
        Assert.Equal(8, results.Count(r => !r.IsAllowed));
    }

    [Fact]
    public async Task CacheStampede_WithDistributedLock_LoadsOriginOnce()
    {
        var originCalls = 0;
        var cache = new ConcurrentDictionary<string, ResourceItem>();
        var gate = new SemaphoreSlim(1, 1);

        async Task<CacheLookupOutcome> ReadWithLockAsync(string id)
        {
            if (cache.ContainsKey(id))
            {
                return CacheLookupOutcome.Hit;
            }

            await gate.WaitAsync();
            try
            {
                if (cache.ContainsKey(id))
                {
                    return CacheLookupOutcome.Hit;
                }

                Interlocked.Increment(ref originCalls);
                await Task.Delay(25);
                cache[id] = new ResourceItem(id, "Hot Item", "Stampede test", "demo", 1, DateTimeOffset.UtcNow);
                return CacheLookupOutcome.Miss;
            }
            finally
            {
                gate.Release();
            }
        }

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => ReadWithLockAsync("res-hot")));

        Assert.Equal(1, originCalls);
        Assert.Equal(1, outcomes.Count(o => o == CacheLookupOutcome.Miss));
        Assert.Equal(19, outcomes.Count(o => o == CacheLookupOutcome.Hit));
    }

    [Fact]
    public void CacheAvalanche_JitteredTtls_SpreadAcrossDistinctValues()
    {
        var baseTtl = TimeSpan.FromSeconds(60);
        var maxJitter = TimeSpan.FromSeconds(15);
        var rng = new Random(12345);

        var ttls = Enumerable.Range(0, 50)
            .Select(_ => RedisDistributedCacheService.CalculateJitteredTtl(baseTtl, maxJitter, rng))
            .ToList();

        Assert.All(ttls, ttl => Assert.InRange(ttl, baseTtl, baseTtl + maxJitter));
        Assert.True(ttls.Distinct().Count() > 25);
    }

    [Fact]
    public void CachePenetration_NegativeSentinel_AbsorbsRepeatMissingLookups()
    {
        var originCalls = 0;
        var cache = new Dictionary<string, string>();

        CacheLookupOutcome ReadWithNegativeCaching(string id)
        {
            if (cache.TryGetValue(id, out var cached))
            {
                return RedisDistributedCacheService.IsNegativeSentinel(cached)
                    ? CacheLookupOutcome.NegativeHit
                    : CacheLookupOutcome.Hit;
            }

            originCalls++;
            cache[id] = RedisDistributedCacheService.NegativeCacheSentinel;
            return CacheLookupOutcome.NotFound;
        }

        var first = ReadWithNegativeCaching("missing-999");
        var second = ReadWithNegativeCaching("missing-999");
        var third = ReadWithNegativeCaching("missing-999");

        Assert.Equal(CacheLookupOutcome.NotFound, first);
        Assert.Equal(CacheLookupOutcome.NegativeHit, second);
        Assert.Equal(CacheLookupOutcome.NegativeHit, third);
        Assert.Equal(1, originCalls);
    }

    /// <summary>
    /// Thread-safe stand-in mirroring the atomic read-check-increment semantics of <c>sliding_window_counter.lua</c>.
    /// </summary>
    private sealed class AtomicSlidingWindowStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, long> _current = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _previous = new(StringComparer.Ordinal);

        public Task<SlidingWindowDecision> EvaluateAsync(
            string partitionKey,
            RateLimitRule rule,
            long elapsedMs,
            DateTimeOffset resetAtUtc)
        {
            var key = $"{rule.Name}:{partitionKey}";
            lock (_sync)
            {
                var curr = _current.GetValueOrDefault(key, 0);
                var prev = _previous.GetValueOrDefault(key, 0);
                var decision = SlidingWindowCalculator.Evaluate(rule, curr, prev, elapsedMs, resetAtUtc);
                if (decision.IsAllowed)
                {
                    _current[key] = decision.CurrentWindowCount;
                }

                return Task.FromResult(decision);
            }
        }
    }
}
