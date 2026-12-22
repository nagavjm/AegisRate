using AegisRate.Application.Abstractions;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.Redis;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Infrastructure.Caching;

/// <summary>
/// Demonstrates core Redis data structures: String, Hash, List, Set, and Sorted Set.
/// </summary>
public sealed class RedisDataStructuresDemoService : IRedisDataStructuresDemo
{
    private static readonly TimeSpan DemoTtl = TimeSpan.FromMinutes(2);

    private readonly IRedisConnectionProvider _redisConnectionProvider;
    private readonly RedisOptions _redisOptions;

    /// <summary>
    /// Initializes a new instance of <see cref="RedisDataStructuresDemoService"/>.
    /// </summary>
    public RedisDataStructuresDemoService(
        IRedisConnectionProvider redisConnectionProvider,
        IOptions<RedisOptions> redisOptions)
    {
        _redisConnectionProvider = redisConnectionProvider;
        _redisOptions = redisOptions.Value;
    }

    /// <inheritdoc />
    public async Task<RedisDataStructuresSnapshot> RunDemoAsync(
        string namespaceKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceKey);
        cancellationToken.ThrowIfCancellationRequested();

        var db = _redisConnectionProvider.GetDatabase();
        var prefix = $"{_redisOptions.KeyPrefix}demo:{namespaceKey.Trim().ToLowerInvariant()}";

        var stringKey = $"{prefix}:string";
        var hashKey = $"{prefix}:hash";
        var listKey = $"{prefix}:list";
        var setKey = $"{prefix}:set";
        var zsetKey = $"{prefix}:zset";

        // String
        await db.StringSetAsync(stringKey, "aegisrate-string-value", DemoTtl).ConfigureAwait(false);
        var stringVal = (await db.StringGetAsync(stringKey).ConfigureAwait(false)).ToString();

        // Hash
        await db.HashSetAsync(hashKey,
        [
            new HashEntry("algorithm", "sliding-window-counter"),
            new HashEntry("storage", "redis")
        ]).ConfigureAwait(false);
        await db.KeyExpireAsync(hashKey, DemoTtl).ConfigureAwait(false);
        var hashEntries = await db.HashGetAllAsync(hashKey).ConfigureAwait(false);
        var hashDict = hashEntries.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());

        // List
        await db.KeyDeleteAsync(listKey).ConfigureAwait(false);
        await db.ListRightPushAsync(listKey, ["cache-aside", "write-through", "negative-cache"]).ConfigureAwait(false);
        await db.KeyExpireAsync(listKey, DemoTtl).ConfigureAwait(false);
        var listValues = (await db.ListRangeAsync(listKey).ConfigureAwait(false))
            .Select(v => v.ToString())
            .ToArray();

        // Set
        await db.KeyDeleteAsync(setKey).ConfigureAwait(false);
        await db.SetAddAsync(setKey, ["per-ip", "per-user", "per-api-key", "per-tenant", "global"]).ConfigureAwait(false);
        await db.KeyExpireAsync(setKey, DemoTtl).ConfigureAwait(false);
        var setMembers = (await db.SetMembersAsync(setKey).ConfigureAwait(false))
            .Select(v => v.ToString())
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToArray();

        // Sorted Set
        await db.KeyDeleteAsync(zsetKey).ConfigureAwait(false);
        await db.SortedSetAddAsync(zsetKey,
        [
            new SortedSetEntry("tenant-alpha", 120),
            new SortedSetEntry("tenant-beta", 340),
            new SortedSetEntry("tenant-gamma", 210)
        ]).ConfigureAwait(false);
        await db.KeyExpireAsync(zsetKey, DemoTtl).ConfigureAwait(false);
        var zsetEntries = (await db.SortedSetRangeByRankWithScoresAsync(zsetKey, order: Order.Descending).ConfigureAwait(false))
            .Select(e => new KeyValuePair<string, double>(e.Element.ToString(), e.Score))
            .ToArray();

        return new RedisDataStructuresSnapshot(stringVal, hashDict, listValues, setMembers, zsetEntries);
    }
}
