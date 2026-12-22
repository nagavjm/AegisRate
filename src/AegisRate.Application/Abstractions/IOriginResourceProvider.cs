using AegisRate.Domain.Caching;

namespace AegisRate.Application.Abstractions;

/// <summary>
/// Simulated origin data provider for resource demonstrations.
/// No database is used; implementations are not persistent and not shared across multiple API instances.
/// </summary>
public interface IOriginResourceProvider
{
    /// <summary>
    /// Retrieves a resource by identifier from the simulated origin store.
    /// </summary>
    Task<ResourceItem?> GetAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a resource in the simulated origin store, incrementing its version on update.
    /// </summary>
    Task<ResourceItem> UpsertAsync(
        string id,
        string name,
        string description,
        string category,
        CancellationToken cancellationToken = default);
}
