using AegisRate.Application;
using AegisRate.Application.Abstractions;
using AegisRate.Infrastructure;
using AegisRate.Infrastructure.Options;
using AegisRate.Infrastructure.Redis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AegisRate.Tests;

public sealed class InfrastructureTests
{
    [Fact]
    public void AddInfrastructure_BindsRedisOptionsAndRegistersProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Redis:ConnectionString"] = "localhost:6379",
                ["Redis:KeyPrefix"] = "aegisrate:test:",
                ["Redis:UseSsl"] = "false",
                ["Redis:ConnectTimeoutMs"] = "4000",
                ["Redis:SyncTimeoutMs"] = "4000",
                ["Redis:ConnectRetry"] = "2",
                ["Redis:AbortOnConnectFail"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication();
        services.AddInfrastructure(configuration);

        using var serviceProvider = services.BuildServiceProvider();

        var redisOptions = serviceProvider.GetRequiredService<IOptions<RedisOptions>>().Value;
        Assert.Equal("localhost:6379", redisOptions.ConnectionString);
        Assert.Equal("aegisrate:test:", redisOptions.KeyPrefix);
        Assert.False(redisOptions.UseSsl);
        Assert.Equal(4000, redisOptions.ConnectTimeoutMs);
        Assert.Equal(2, redisOptions.ConnectRetry);
        Assert.False(redisOptions.AbortOnConnectFail);

        var provider = serviceProvider.GetRequiredService<IRedisConnectionProvider>();
        var checker = serviceProvider.GetRequiredService<IRedisConnectivityChecker>();
        Assert.Same(provider, checker);
    }
}
