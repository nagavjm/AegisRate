using AegisRate.Application.Abstractions;
using AegisRate.Application.Options;
using AegisRate.Infrastructure.Caching;
using AegisRate.Infrastructure.Monitoring;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.RateLimiting;
using AegisRate.Infrastructure.Redis;
using AegisRate.Infrastructure.Resilience;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AegisRate.Infrastructure;

/// <summary>
/// Dependency injection registration extensions for the Infrastructure layer.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers Infrastructure layer services including Redis connectivity, rate limiting, and distributed caching.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">Application configuration.</param>
    /// <returns>The updated <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<RedisOptions>()
            .Bind(configuration.GetSection(RedisOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<CachingOptions>()
            .Bind(configuration.GetSection(CachingOptions.SectionName));

        services
            .AddOptions<ResilienceOptions>()
            .Bind(configuration.GetSection(ResilienceOptions.SectionName));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IAegisRateMetrics, AegisRateMetrics>();
        services.AddSingleton<IRedisResiliencePolicy, RedisResiliencePolicy>();
        services.AddSingleton<IRedisConnectionProvider, RedisConnectionProvider>();
        services.AddSingleton<IRedisConnectivityChecker>(sp => sp.GetRequiredService<IRedisConnectionProvider>());
        services.AddSingleton<ISlidingWindowRateLimiter, RedisSlidingWindowRateLimiter>();

        // Simulated in-memory origin store (non-persistent; not shared across multiple API instances).
        services.AddSingleton<IOriginResourceProvider, InMemoryOriginResourceProvider>();
        services.AddSingleton<IDistributedCacheService, RedisDistributedCacheService>();
        services.AddSingleton<IRedisDataStructuresDemo, RedisDataStructuresDemoService>();

        return services;
    }
}
