using AegisRate.Application.Abstractions;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.RateLimiting;
using AegisRate.Infrastructure.Redis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AegisRate.Infrastructure;

/// <summary>
/// Dependency injection registration extensions for the Infrastructure layer.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers Infrastructure layer services including Redis connectivity configuration.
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

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IRedisConnectionProvider, RedisConnectionProvider>();
        services.AddSingleton<IRedisConnectivityChecker>(sp => sp.GetRequiredService<IRedisConnectionProvider>());
        services.AddSingleton<ISlidingWindowRateLimiter, RedisSlidingWindowRateLimiter>();

        return services;
    }
}
