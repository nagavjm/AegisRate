using AegisRate.Application;
using AegisRate.Application.Abstractions;
using AegisRate.Infrastructure;
using AegisRate.Infrastructure.Caching;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AegisRate.Tests;

public sealed class CachingTests
{
    [Fact]
    public async Task InMemoryOriginResourceProvider_ReturnsSeededItemAndNullForMissing()
    {
        var provider = new InMemoryOriginResourceProvider(TimeProvider.System);

        var existing = await provider.GetAsync("res-1");
        var missing = await provider.GetAsync("does-not-exist");

        Assert.NotNull(existing);
        Assert.Equal("res-1", existing.Id);
        Assert.Equal(1, existing.Version);
        Assert.Null(missing);
    }

    [Fact]
    public async Task InMemoryOriginResourceProvider_UpsertCreatesAndIncrementsVersion()
    {
        var provider = new InMemoryOriginResourceProvider(TimeProvider.System);

        var created = await provider.UpsertAsync("res-new", "Initial", "First version", "demo");
        Assert.Equal(1, created.Version);
        Assert.Equal("Initial", created.Name);

        var updated = await provider.UpsertAsync("res-new", "Updated", "Second version", "demo");
        Assert.Equal(2, updated.Version);
        Assert.Equal("Updated", updated.Name);
    }

    [Fact]
    public void CalculateJitteredTtl_AddsBoundedJitterAndHandlesZeroJitter()
    {
        var baseTtl = TimeSpan.FromSeconds(60);
        var maxJitter = TimeSpan.FromSeconds(10);
        var rng = new Random(42);

        for (var i = 0; i < 50; i++)
        {
            var ttl = RedisDistributedCacheService.CalculateJitteredTtl(baseTtl, maxJitter, rng);
            Assert.True(ttl >= baseTtl);
            Assert.True(ttl <= baseTtl + maxJitter);
        }

        Assert.Equal(baseTtl, RedisDistributedCacheService.CalculateJitteredTtl(baseTtl, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RedisDistributedCacheService.CalculateJitteredTtl(TimeSpan.Zero, maxJitter));
    }

    [Fact]
    public void BuildResourceKey_AndNegativeSentinel_WorkAsExpected()
    {
        var key = RedisDistributedCacheService.BuildResourceKey("aegisrate:dev:", "RES-1");
        Assert.Equal("aegisrate:dev:cache:resource:res-1", key);

        Assert.True(RedisDistributedCacheService.IsNegativeSentinel(RedisDistributedCacheService.NegativeCacheSentinel));
        Assert.False(RedisDistributedCacheService.IsNegativeSentinel("{\"id\":\"res-1\"}"));
        Assert.False(RedisDistributedCacheService.IsNegativeSentinel(null));
    }

    [Fact]
    public void AddInfrastructure_RegistersCachingServicesAndOriginProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Redis:ConnectionString"] = "localhost:6379",
                ["Redis:KeyPrefix"] = "aegisrate:test:",
                ["Caching:DefaultTtlSeconds"] = "90",
                ["Caching:NegativeCacheTtlSeconds"] = "20",
                ["Caching:MaxJitterSeconds"] = "15"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication();
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();

        Assert.IsType<InMemoryOriginResourceProvider>(provider.GetRequiredService<IOriginResourceProvider>());
        Assert.IsType<RedisDistributedCacheService>(provider.GetRequiredService<IDistributedCacheService>());
        Assert.IsType<RedisDataStructuresDemoService>(provider.GetRequiredService<IRedisDataStructuresDemo>());
    }
}
