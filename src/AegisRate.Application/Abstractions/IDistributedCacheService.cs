using AegisRate.Domain.Caching;

namespace AegisRate.Application.Abstractions;

/// <summary>
/// Distributed caching operations supporting Cache-Aside, Write-Through, Negative Caching,
/// TTL jitter, Cache Stampede protection, and targeted invalidation.
/// </summary>
public interface IDistributedCacheService
{
    /// <summary>
    /// Retrieves a resource using the Cache-Aside pattern with optional negative caching and TTL jitter.
    /// </summary>
    Task<CacheReadResult<ResourceItem>> GetResourceCacheAsideAsync(
        string id,
        bool enableNegativeCaching = true,
        bool enableStampedeProtection = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a resource to the origin store and immediately updates Redis (Write-Through pattern).
    /// </summary>
    Task<ResourceItem> WriteThroughResourceAsync(
        string id,
        string name,
        string description,
        string category,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Performs targeted invalidation of a single resource key in Redis.
    /// </summary>
    Task<bool> InvalidateResourceAsync(string id, CancellationToken cancellationToken = default);
}

/// <summary>
/// Demonstrates the five core Redis data structures: String, Hash, List, Set, and Sorted Set.
/// </summary>
public interface IRedisDataStructuresDemo
{
    /// <summary>
    /// Writes and reads sample data across Redis String, Hash, List, Set, and Sorted Set structures.
    /// </summary>
    Task<RedisDataStructuresSnapshot> RunDemoAsync(string namespaceKey, CancellationToken cancellationToken = default);
}

/// <summary>
/// Captures example values read from each Redis data structure demonstration.
/// </summary>
public sealed record RedisDataStructuresSnapshot(
    string StringValue,
    IReadOnlyDictionary<string, string> HashValues,
    IReadOnlyList<string> ListValues,
    IReadOnlyList<string> SetMembers,
    IReadOnlyList<KeyValuePair<string, double>> SortedSetEntries);
