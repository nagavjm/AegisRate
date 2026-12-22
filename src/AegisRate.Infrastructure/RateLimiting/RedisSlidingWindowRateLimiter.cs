using System.Globalization;
using AegisRate.Application.Abstractions;
using AegisRate.Domain.RateLimiting;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.Redis;
using AegisRate.Infrastructure.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Infrastructure.RateLimiting;

/// <summary>
/// Distributed Sliding Window Counter rate limiter backed by Redis and an atomic Lua script.
/// </summary>
public sealed class RedisSlidingWindowRateLimiter : ISlidingWindowRateLimiter
{
    private static readonly TimeSpan TtlBuffer = TimeSpan.FromSeconds(5);

    private readonly IRedisConnectionProvider _redisConnectionProvider;
    private readonly IRedisResiliencePolicy _resiliencePolicy;
    private readonly RedisOptions _redisOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RedisSlidingWindowRateLimiter> _logger;
    private readonly string _luaScript;

    /// <summary>
    /// Initializes a new instance of <see cref="RedisSlidingWindowRateLimiter"/>.
    /// </summary>
    public RedisSlidingWindowRateLimiter(
        IRedisConnectionProvider redisConnectionProvider,
        IRedisResiliencePolicy resiliencePolicy,
        IOptions<RedisOptions> redisOptions,
        TimeProvider timeProvider,
        ILogger<RedisSlidingWindowRateLimiter> logger)
    {
        _redisConnectionProvider = redisConnectionProvider;
        _resiliencePolicy = resiliencePolicy;
        _redisOptions = redisOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _luaScript = LuaScriptLoader.Load(LuaScriptLoader.SlidingWindowCounterResource);
    }

    /// <inheritdoc />
    public async Task<SlidingWindowDecision> EvaluateAsync(
        string partitionKey,
        RateLimitRule rule,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentNullException.ThrowIfNull(rule);
        cancellationToken.ThrowIfCancellationRequested();

        var utcNow = _timeProvider.GetUtcNow();
        var windowMs = (long)rule.Window.TotalMilliseconds;
        var (currentStartMs, previousStartMs, elapsedMs, resetAtUtc) =
            SlidingWindowCalculator.GetWindowBoundaries(utcNow, rule.Window);

        var (currentKey, previousKey) = BuildWindowKeys(
            _redisOptions.KeyPrefix,
            rule.Name,
            partitionKey,
            currentStartMs,
            previousStartMs);

        var ttlMs = (windowMs * 2) + (long)TtlBuffer.TotalMilliseconds;

        var result = await _resiliencePolicy.ExecuteAsync(
            "sliding-window-evaluate",
            _ =>
            {
                var database = _redisConnectionProvider.GetDatabase();
                return database.ScriptEvaluateAsync(
                    _luaScript,
                    keys: new RedisKey[] { currentKey, previousKey },
                    values: new RedisValue[] { rule.Limit, windowMs, elapsedMs, ttlMs });
            },
            cancellationToken)
            .ConfigureAwait(false);

        var decision = ParseDecision(result, rule.Limit, resetAtUtc);

        _logger.LogDebug(
            "Sliding window evaluation for rule {RuleName}: Allowed={Allowed}, Current={Current}, Previous={Previous}, Weight={Weight:F4}, Weighted={Weighted:F4}, Remaining={Remaining}.",
            rule.Name,
            decision.IsAllowed,
            decision.CurrentWindowCount,
            decision.PreviousWindowCount,
            decision.PreviousWindowWeight,
            decision.WeightedCount,
            decision.Remaining);

        return decision;
    }

    /// <summary>
    /// Builds Redis keys using a hash tag so both current and previous window counters map to the same cluster slot.
    /// </summary>
    public static (string CurrentKey, string PreviousKey) BuildWindowKeys(
        string keyPrefix,
        string ruleName,
        string partitionKey,
        long currentWindowStartMs,
        long previousWindowStartMs)
    {
        var sanitizedRule = ruleName.Replace('{', '_').Replace('}', '_');
        var sanitizedPartition = partitionKey.Replace('{', '_').Replace('}', '_');
        var hashTag = $"{{{sanitizedRule}:{sanitizedPartition}}}";
        var baseKey = $"{keyPrefix}rl:{hashTag}";

        return ($"{baseKey}:{currentWindowStartMs}", $"{baseKey}:{previousWindowStartMs}");
    }

    /// <summary>
    /// Parses the array returned by <c>sliding_window_counter.lua</c> into a <see cref="SlidingWindowDecision"/>.
    /// </summary>
    public static SlidingWindowDecision ParseDecision(RedisResult result, int limit, DateTimeOffset resetAtUtc)
    {
        if (result.IsNull)
        {
            throw new InvalidOperationException("Redis Lua script returned a null result.");
        }

        var values = (RedisResult[])result!;
        if (values.Length < 7)
        {
            throw new InvalidOperationException(
                $"Redis Lua script returned {values.Length} values; expected 7.");
        }

        var isAllowed = (long)values[0] == 1;
        var currentCount = (long)values[1];
        var previousCount = (long)values[2];
        var weight = double.Parse((string)values[3]!, CultureInfo.InvariantCulture);
        var weightedCount = double.Parse((string)values[4]!, CultureInfo.InvariantCulture);
        var remaining = (long)values[5];
        var retryAfterMs = (long)values[6];

        return new SlidingWindowDecision(
            IsAllowed: isAllowed,
            Limit: limit,
            CurrentWindowCount: currentCount,
            PreviousWindowCount: previousCount,
            PreviousWindowWeight: weight,
            WeightedCount: weightedCount,
            Remaining: remaining,
            RetryAfter: TimeSpan.FromMilliseconds(retryAfterMs),
            ResetAtUtc: resetAtUtc);
    }
}
