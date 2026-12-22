using System.ComponentModel.DataAnnotations;
using AegisRate.Domain.Caching;

namespace AegisRate.Application.DTOs;

/// <summary>
/// Request payload for updating or creating a resource via Write-Through caching.
/// </summary>
public sealed class UpdateResourceRequest
{
    /// <summary>Human-readable resource name.</summary>
    [Required(AllowEmptyStrings = false)]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional description of the resource.</summary>
    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    /// <summary>Logical category for the resource.</summary>
    [Required(AllowEmptyStrings = false)]
    [MaxLength(50)]
    public string Category { get; set; } = "general";
}

/// <summary>
/// Response payload returned when retrieving a resource through Cache-Aside.
/// </summary>
/// <param name="Resource">The resource payload.</param>
/// <param name="CacheOutcome">Indicates Hit, Miss, NegativeHit, or NotFound.</param>
/// <param name="CacheKey">The Redis key used for the lookup.</param>
/// <param name="TtlSecondsApplied">TTL in seconds applied when populating the cache, if applicable.</param>
/// <param name="ElapsedMs">Elapsed lookup time in milliseconds.</param>
public sealed record ResourceResponse(
    ResourceItem Resource,
    string CacheOutcome,
    string CacheKey,
    double? TtlSecondsApplied,
    double ElapsedMs);

/// <summary>
/// Response payload returned after targeted cache invalidation.
/// </summary>
/// <param name="ResourceId">Identifier of the invalidated resource.</param>
/// <param name="Invalidated">True if a cached entry existed and was deleted.</param>
public sealed record CacheInvalidationResponse(
    string ResourceId,
    bool Invalidated);

/// <summary>
/// Request payload for executing caching demonstration scenarios.
/// </summary>
public sealed class DemoScenarioRequest
{
    /// <summary>Resource identifier to use in the scenario (defaults to <c>res-1</c>).</summary>
    [MaxLength(64)]
    public string ResourceId { get; set; } = "res-1";

    /// <summary>Number of simulated concurrent or repeated requests for the scenario.</summary>
    [Range(1, 50)]
    public int RequestCount { get; set; } = 5;

    /// <summary>Optional name used by the <c>write-through</c> scenario.</summary>
    [MaxLength(100)]
    public string? Name { get; set; }

    /// <summary>Optional description used by the <c>write-through</c> scenario.</summary>
    [MaxLength(500)]
    public string? Description { get; set; }

    /// <summary>Optional category used by the <c>write-through</c> scenario.</summary>
    [MaxLength(50)]
    public string? Category { get; set; }

    /// <summary>Whether to enable stampede lock protection during <c>cache-stampede</c>.</summary>
    public bool EnableStampedeProtection { get; set; } = true;

    /// <summary>Whether to enable negative caching during <c>cache-penetration</c>.</summary>
    public bool EnableNegativeCaching { get; set; } = true;
}

/// <summary>
/// Response payload summarizing the outcome of a caching demonstration scenario.
/// </summary>
/// <param name="Scenario">Normalized scenario name executed.</param>
/// <param name="Summary">Short explanation of what happened.</param>
/// <param name="RequestCount">Number of operations executed.</param>
/// <param name="OutcomeCounts">Breakdown of cache outcomes (<c>Hit</c>, <c>Miss</c>, <c>NegativeHit</c>, <c>NotFound</c>).</param>
/// <param name="TtlsAppliedSeconds">TTL values applied (demonstrates jitter for <c>cache-avalanche</c>).</param>
/// <param name="TotalElapsedMs">Total scenario execution duration in milliseconds.</param>
public sealed record DemoScenarioResponse(
    string Scenario,
    string Summary,
    int RequestCount,
    IReadOnlyDictionary<string, int> OutcomeCounts,
    IReadOnlyList<double> TtlsAppliedSeconds,
    double TotalElapsedMs);
