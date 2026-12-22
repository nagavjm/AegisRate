using System.Collections.Concurrent;
using AegisRate.Application.Abstractions;
using AegisRate.Domain.Caching;

namespace AegisRate.Infrastructure.Caching;

/// <summary>
/// Thread-safe simulated in-memory origin data provider.
/// <para>
/// <strong>Important:</strong> No database is used in AegisRate. This provider is strictly
/// in-memory, non-persistent across restarts, and not shared between multiple API instances.
/// </para>
/// </summary>
public sealed class InMemoryOriginResourceProvider : IOriginResourceProvider
{
    private readonly ConcurrentDictionary<string, ResourceItem> _store = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of <see cref="InMemoryOriginResourceProvider"/> with sample seed data.
    /// </summary>
    public InMemoryOriginResourceProvider(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        var now = _timeProvider.GetUtcNow();

        _store["res-1"] = new ResourceItem("res-1", "Gateway Config", "Edge rate limit profile", "config", 1, now);
        _store["res-2"] = new ResourceItem("res-2", "Catalog Item", "Sample product metadata", "catalog", 1, now);
        _store["res-3"] = new ResourceItem("res-3", "Tenant Quota", "Enterprise tier quota record", "tenant", 1, now);
    }

    /// <inheritdoc />
    public Task<ResourceItem?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();

        _store.TryGetValue(id.Trim(), out var item);
        return Task.FromResult(item);
    }

    /// <inheritdoc />
    public Task<ResourceItem> UpsertAsync(
        string id,
        string name,
        string description,
        string category,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();

        var key = id.Trim();
        var now = _timeProvider.GetUtcNow();

        var updated = _store.AddOrUpdate(
            key,
            addValueFactory: k => new ResourceItem(k, name.Trim(), description.Trim(), category.Trim(), 1, now),
            updateValueFactory: (_, existing) => new ResourceItem(
                existing.Id,
                name.Trim(),
                description.Trim(),
                category.Trim(),
                existing.Version + 1,
                now));

        return Task.FromResult(updated);
    }
}
