using Microsoft.Extensions.DependencyInjection;

namespace AegisRate.Application;

/// <summary>
/// Dependency injection registration extensions for the Application layer.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers Application layer services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The updated <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Application services and use cases will be registered in subsequent phases.
        return services;
    }
}
