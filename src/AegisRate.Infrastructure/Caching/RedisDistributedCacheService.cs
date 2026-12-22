using System.Diagnostics;
using System.Text.Json;
using AegisRate.Application.Abstractions;
using AegisRate.Application.Options;
using AegisRate.Domain.Caching;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.Redis;
using AegisRate.Infrastructure.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Infrastructure.Caching;

/// <summary>
/// Redis-backed distributed caching service implementing Cache-Aside, Write-Through,
/// Negative Caching, TTL Jitter, Cache Stampede protection (distributed lock), and targeted invalidation.
/// </summary>
public sealed class RedisDistributedCacheService : IDistributedCacheService
{
    /// <summary>
    /// Sentinel value stored in Redis for negative caching so missing IDs do not hammer the origin.
    /// </summary>
    public const string NegativeCacheSentinel = "__AEGISRATE_NULL__";

    // Safely releases a distributed lock only if the caller still owns the token.
    private const string ReleaseLockLuaScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
            return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IRedisConnectionProvider _redisConnectionProvider;
    private readonly IOriginResourceProvider _originProvider;
    private readonly IRedisResiliencePolicy _resiliencePolicy;
    private readonly RedisOptions _redisOptions;
    private readonly CachingOptions _cachingOptions;
    private readonly ResilienceOptions _resilienceOptions;
    private readonly ILogger<RedisDistributedCacheService> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="RedisDistributedCacheService"/>.
    /// </summary>
    public RedisDistributedCacheService(
        IRedisConnectionProvider redisConnectionProvider,
        IOriginResourceProvider originProvider,
        IRedisResiliencePolicy resiliencePolicy,
        IOptions<RedisOptions> redisOptions,
        IOptions<CachingOptions> cachingOptions,
        IOptions<ResilienceOptions> resilienceOptions,
        ILogger<RedisDistributedCacheService> logger)
    {
        _redisConnectionProvider = redisConnectionProvider;
        _originProvider = originProvider;
        _resiliencePolicy = resiliencePolicy;
        _redisOptions = redisOptions.Value;
        _cachingOptions = cachingOptions.Value;
        _resilienceOptions = resilienceOptions.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<CacheReadResult<ResourceItem>> GetResourceCacheAsideAsync(
        string id,
        bool enableNegativeCaching = true,
        bool enableStampedeProtection = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();

        var stopwatch = Stopwatch.StartNew();
        var cacheKey = BuildResourceKey(_redisOptions.KeyPrefix, id);

        try
        {
            return await _resiliencePolicy.ExecuteAsync(
                "cache-aside-read",
                async ct =>
                {
                    var db = _redisConnectionProvider.GetDatabase();

                    var cached = await TryReadCacheAsync(db, cacheKey, stopwatch).ConfigureAwait(false);
                    if (cached is not null)
                    {
                        return cached;
                    }

                    if (!enableStampedeProtection)
                    {
                        return await LoadAndPopulateAsync(db, id, cacheKey, enableNegativeCaching, stopwatch, ct)
                            .ConfigureAwait(false);
                    }

                    var lockKey = $"{cacheKey}:lock";
                    var lockToken = Guid.NewGuid().ToString("N");
                    var lockTtl = TimeSpan.FromSeconds(Math.Max(1, _cachingOptions.StampedeLockTtlSeconds));

                    for (var attempt = 0; attempt <= _cachingOptions.StampedeMaxRetries; attempt++)
                    {
                        ct.ThrowIfCancellationRequested();

                        var acquired = await db.StringSetAsync(lockKey, lockToken, lockTtl, When.NotExists).ConfigureAwait(false);
                        if (acquired)
                        {
                            try
                            {
                                var rechecked = await TryReadCacheAsync(db, cacheKey, stopwatch).ConfigureAwait(false);
                                if (rechecked is not null)
                                {
                                    return rechecked;
                                }

                                return await LoadAndPopulateAsync(db, id, cacheKey, enableNegativeCaching, stopwatch, ct)
                                    .ConfigureAwait(false);
                            }
                            finally
                            {
                                await db.ScriptEvaluateAsync(
                                    ReleaseLockLuaScript,
                                    keys: [lockKey],
                                    values: [lockToken]).ConfigureAwait(false);
                            }
                        }

                        await Task.Delay(Math.Max(10, _cachingOptions.StampedeLockWaitMs), ct).ConfigureAwait(false);

                        var waitedRead = await TryReadCacheAsync(db, cacheKey, stopwatch).ConfigureAwait(false);
                        if (waitedRead is not null)
                        {
                            return waitedRead;
                        }
                    }

                    _logger.LogWarning("Cache stampede lock wait exhausted for key {CacheKey}; falling back to origin.", cacheKey);
                    return await LoadAndPopulateAsync(db, id, cacheKey, enableNegativeCaching, stopwatch, ct)
                        .ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (_resilienceOptions.EnableCacheGracefulDegradation && ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Redis unavailable for key {CacheKey}; gracefully degrading to origin provider.", cacheKey);
            var fallback = await _originProvider.GetAsync(id, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            return new CacheReadResult<ResourceItem>(
                fallback,
                fallback is null ? CacheLookupOutcome.NotFound : CacheLookupOutcome.Miss,
                cacheKey,
                null,
                stopwatch.Elapsed.TotalMilliseconds);
        }
    }

    /// <inheritdoc />
    public async Task<ResourceItem> WriteThroughResourceAsync(
        string id,
        string name,
        string description,
        string category,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();

        var updated = await _originProvider.UpsertAsync(id, name, description, category, cancellationToken)
            .ConfigureAwait(false);

        var cacheKey = BuildResourceKey(_redisOptions.KeyPrefix, id);
        var ttl = CalculateJitteredTtl(
            TimeSpan.FromSeconds(Math.Max(1, _cachingOptions.DefaultTtlSeconds)),
            TimeSpan.FromSeconds(Math.Max(0, _cachingOptions.MaxJitterSeconds)));

        try
        {
            var json = JsonSerializer.Serialize(updated, JsonOptions);
            await _resiliencePolicy.ExecuteAsync(
                "cache-write-through",
                _ => _redisConnectionProvider.GetDatabase().StringSetAsync(cacheKey, json, ttl),
                cancellationToken).ConfigureAwait(false);

            _logger.LogDebug("Write-through updated origin and Redis key {CacheKey} (Version={Version}, TtlSeconds={TtlSeconds:F1}).",
                cacheKey, updated.Version, ttl.TotalSeconds);
        }
        catch (Exception ex) when (_resilienceOptions.EnableCacheGracefulDegradation && ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Origin updated for {ResourceId}, but Redis write-through failed; continuing with graceful degradation.", id);
        }

        return updated;
    }

    /// <inheritdoc />
    public async Task<bool> InvalidateResourceAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();

        var cacheKey = BuildResourceKey(_redisOptions.KeyPrefix, id);
        try
        {
            var deleted = await _resiliencePolicy.ExecuteAsync(
                "cache-invalidate",
                _ => _redisConnectionProvider.GetDatabase().KeyDeleteAsync(cacheKey),
                cancellationToken).ConfigureAwait(false);

            _logger.LogDebug("Targeted cache invalidation for key {CacheKey} (Deleted={Deleted}).", cacheKey, deleted);
            return deleted;
        }
        catch (Exception ex) when (_resilienceOptions.EnableCacheGracefulDegradation && ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Redis unavailable during invalidation of {CacheKey}; returning false (graceful degradation).", cacheKey);
            return false;
        }
    }

    /// <summary>
    /// Builds the Redis key for a cached resource.
    /// </summary>
    public static string BuildResourceKey(string keyPrefix, string id)
        => $"{keyPrefix}cache:resource:{id.Trim().ToLowerInvariant()}";

    /// <summary>
    /// Checks whether a cached string value represents a negative-cache sentinel.
    /// </summary>
    public static bool IsNegativeSentinel(string? value)
        => string.Equals(value, NegativeCacheSentinel, StringComparison.Ordinal);

    /// <summary>
    /// Adds randomized jitter to a base TTL to mitigate Cache Avalanche (synchronized expirations).
    /// </summary>
    public static TimeSpan CalculateJitteredTtl(TimeSpan baseTtl, TimeSpan maxJitter, Random? random = null)
    {
        if (baseTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(baseTtl), baseTtl, "Base TTL must be positive.");
        }

        if (maxJitter <= TimeSpan.Zero)
        {
            return baseTtl;
        }

        var rng = random ?? Random.Shared;
        var jitterMs = rng.Next(0, (int)maxJitter.TotalMilliseconds + 1);
        return baseTtl + TimeSpan.FromMilliseconds(jitterMs);
    }

    private static async Task<CacheReadResult<ResourceItem>?> TryReadCacheAsync(
        IDatabase db,
        string cacheKey,
        Stopwatch stopwatch)
    {
        var raw = await db.StringGetAsync(cacheKey).ConfigureAwait(false);
        if (raw.IsNullOrEmpty)
        {
            return null;
        }

        var rawString = (string)raw!;
        if (IsNegativeSentinel(rawString))
        {
            stopwatch.Stop();
            return new CacheReadResult<ResourceItem>(null, CacheLookupOutcome.NegativeHit, cacheKey, null, stopwatch.Elapsed.TotalMilliseconds);
        }

        var item = JsonSerializer.Deserialize<ResourceItem>(rawString, JsonOptions);
        stopwatch.Stop();
        return new CacheReadResult<ResourceItem>(item, CacheLookupOutcome.Hit, cacheKey, null, stopwatch.Elapsed.TotalMilliseconds);
    }

    private async Task<CacheReadResult<ResourceItem>> LoadAndPopulateAsync(
        IDatabase db,
        string id,
        string cacheKey,
        bool enableNegativeCaching,
        Stopwatch stopwatch,
        CancellationToken cancellationToken)
    {
        var originItem = await _originProvider.GetAsync(id, cancellationToken).ConfigureAwait(false);

        if (originItem is null)
        {
            TimeSpan? negativeTtl = null;
            if (enableNegativeCaching)
            {
                negativeTtl = TimeSpan.FromSeconds(Math.Max(1, _cachingOptions.NegativeCacheTtlSeconds));
                await db.StringSetAsync(cacheKey, NegativeCacheSentinel, negativeTtl).ConfigureAwait(false);
            }

            stopwatch.Stop();
            return new CacheReadResult<ResourceItem>(
                null,
                CacheLookupOutcome.NotFound,
                cacheKey,
                negativeTtl,
                stopwatch.Elapsed.TotalMilliseconds);
        }

        var ttl = CalculateJitteredTtl(
            TimeSpan.FromSeconds(Math.Max(1, _cachingOptions.DefaultTtlSeconds)),
            TimeSpan.FromSeconds(Math.Max(0, _cachingOptions.MaxJitterSeconds)));

        var json = JsonSerializer.Serialize(originItem, JsonOptions);
        await db.StringSetAsync(cacheKey, json, ttl).ConfigureAwait(false);

        stopwatch.Stop();
        return new CacheReadResult<ResourceItem>(
            originItem,
            CacheLookupOutcome.Miss,
            cacheKey,
            ttl,
            stopwatch.Elapsed.TotalMilliseconds);
    }
}
