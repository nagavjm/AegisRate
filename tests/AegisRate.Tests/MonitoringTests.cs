using AegisRate.Application;
using AegisRate.Application.Abstractions;
using AegisRate.Infrastructure;
using AegisRate.Infrastructure.Monitoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AegisRate.Tests;

public sealed class MonitoringTests
{
    [Fact]
    public void AegisRateMetrics_TracksCountersAndCalculatesHitRatio()
    {
        using var metrics = new AegisRateMetrics();

        metrics.RecordRequest(allowed: true, "per-ip");
        metrics.RecordRequest(allowed: true, "per-ip");
        metrics.RecordRequest(allowed: false, "per-ip");
        metrics.RecordRedisLatency("sliding-window-evaluate", 1.8);
        metrics.RecordRedisFailure("sliding-window-evaluate");
        metrics.RecordCacheLookup(hit: true);
        metrics.RecordCacheLookup(hit: true);
        metrics.RecordCacheLookup(hit: true);
        metrics.RecordCacheLookup(hit: false);
        metrics.RecordCacheExpiration();

        var snapshot = metrics.GetSnapshot();
        Assert.Equal(3, snapshot.TotalRequests);
        Assert.Equal(2, snapshot.AllowedRequests);
        Assert.Equal(1, snapshot.RejectedRequests);
        Assert.Equal(1, snapshot.RateLimitHitCount);
        Assert.Equal(1, snapshot.RedisConnectionFailures);
        Assert.Equal(3, snapshot.CacheHits);
        Assert.Equal(1, snapshot.CacheMisses);
        Assert.Equal(0.75, snapshot.CacheHitRatio, precision: 4);
        Assert.Equal(1, snapshot.CacheExpirationEvents);
    }

    [Fact]
    public void AddInfrastructure_RegistersMetricsSingleton()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Redis:ConnectionString"] = "localhost:6379",
                ["Redis:KeyPrefix"] = "aegisrate:test:"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication();
        services.AddInfrastructure(config);

        using var provider = services.BuildServiceProvider();
        Assert.IsType<AegisRateMetrics>(provider.GetRequiredService<IAegisRateMetrics>());
    }
}
