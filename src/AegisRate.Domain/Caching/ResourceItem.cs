namespace AegisRate.Domain.Caching;

/// <summary>
/// Represents a resource managed by the simulated in-memory origin provider and cached in Redis.
/// </summary>
/// <param name="Id">Unique resource identifier.</param>
/// <param name="Name">Human-readable resource name.</param>
/// <param name="Description">Optional resource description.</param>
/// <param name="Category">Logical category for grouping and Redis data structure demos.</param>
/// <param name="Version">Monotonically increasing version number updated on each write.</param>
/// <param name="UpdatedAtUtc">UTC timestamp of the last update.</param>
public sealed record ResourceItem(
    string Id,
    string Name,
    string Description,
    string Category,
    int Version,
    DateTimeOffset UpdatedAtUtc);
