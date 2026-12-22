using System.Diagnostics.Metrics;
using AegisRate.Application.Abstractions;

namespace AegisRate.Infrastructure.Monitoring;

/// <summary>
/// Default <see cref="IAegisRateMetrics"/> implementation backed by <see cref="Meter"/>
/// (compatible with OpenTelemetry and Azure Application Insights exporters).
/// </summary>
public sealed class AegisRateMetrics : IAegisRateMetrics, IDisposable
{
    /// <summary>Meter name registered for AegisRate telemetry.</summary>
    public const string MeterName = "AegisRate";

    private readonly Meter _meter = new(MeterName, "1.0.0");
    private readonly Counter<long> _totalRequests;
    private readonly Counter<long> _allowedRequests;
    private readonly Counter<long> _rejectedRequests;
    private readonly Counter<long> _rateLimitHits;
    private readonly Histogram<double> _redisLatencyMs;
    private readonly Counter<long> _redisFailures;
    private readonly Counter<long> _cacheHits;
    private readonly Counter<long> _cacheMisses;
    private readonly Counter<long> _cacheExpirations;

    private long _totalRequestsCount;
    private long _allowedRequestsCount;
    private long _rejectedRequestsCount;
    private long _rateLimitHitsCount;
    private long _redisFailuresCount;
    private long _cacheHitsCount;
    private long _cacheMissesCount;
    private long _cacheExpirationsCount;

    /// <summary>
    /// Initializes a new instance of <see cref="AegisRateMetrics"/>.
    /// </summary>
    public AegisRateMetrics()
    {
        _totalRequests = _meter.CreateCounter<long>("aegisrate.requests.total");
        _allowedRequests = _meter.CreateCounter<long>("aegisrate.requests.allowed");
        _rejectedRequests = _meter.CreateCounter<long>("aegisrate.requests.rejected");
        _rateLimitHits = _meter.CreateCounter<long>("aegisrate.ratelimit.hits");
        _redisLatencyMs = _meter.CreateHistogram<double>("aegisrate.redis.latency.ms", unit: "ms");
        _redisFailures = _meter.CreateCounter<long>("aegisrate.redis.failures");
        _cacheHits = _meter.CreateCounter<long>("aegisrate.cache.hits");
        _cacheMisses = _meter.CreateCounter<long>("aegisrate.cache.misses");
        _cacheExpirations = _meter.CreateCounter<long>("aegisrate.cache.expirations");
    }

    /// <inheritdoc />
    public void RecordRequest(bool allowed, string policyName)
    {
        var tag = new KeyValuePair<string, object?>("policy", policyName);
        Interlocked.Increment(ref _totalRequestsCount);
        _totalRequests.Add(1, tag);

        if (allowed)
        {
            Interlocked.Increment(ref _allowedRequestsCount);
            _allowedRequests.Add(1, tag);
        }
        else
        {
            Interlocked.Increment(ref _rejectedRequestsCount);
            Interlocked.Increment(ref _rateLimitHitsCount);
            _rejectedRequests.Add(1, tag);
            _rateLimitHits.Add(1, tag);
        }
    }

    /// <inheritdoc />
    public void RecordRedisLatency(string operation, double elapsedMs)
        => _redisLatencyMs.Record(elapsedMs, new KeyValuePair<string, object?>("operation", operation));

    /// <inheritdoc />
    public void RecordRedisFailure(string operation)
    {
        Interlocked.Increment(ref _redisFailuresCount);
        _redisFailures.Add(1, new KeyValuePair<string, object?>("operation", operation));
    }

    /// <inheritdoc />
    public void RecordCacheLookup(bool hit)
    {
        if (hit)
        {
            Interlocked.Increment(ref _cacheHitsCount);
            _cacheHits.Add(1);
        }
        else
        {
            Interlocked.Increment(ref _cacheMissesCount);
            _cacheMisses.Add(1);
        }
    }

    /// <inheritdoc />
    public void RecordCacheExpiration()
    {
        Interlocked.Increment(ref _cacheExpirationsCount);
        _cacheExpirations.Add(1);
    }

    /// <inheritdoc />
    public AegisRateMetricsSnapshot GetSnapshot()
    {
        var hits = Interlocked.Read(ref _cacheHitsCount);
        var misses = Interlocked.Read(ref _cacheMissesCount);
        var totalLookups = hits + misses;
        var ratio = totalLookups == 0 ? 0.0 : (double)hits / totalLookups;

        return new AegisRateMetricsSnapshot(
            TotalRequests: Interlocked.Read(ref _totalRequestsCount),
            AllowedRequests: Interlocked.Read(ref _allowedRequestsCount),
            RejectedRequests: Interlocked.Read(ref _rejectedRequestsCount),
            RateLimitHitCount: Interlocked.Read(ref _rateLimitHitsCount),
            RedisConnectionFailures: Interlocked.Read(ref _redisFailuresCount),
            CacheHits: hits,
            CacheMisses: misses,
            CacheHitRatio: Math.Round(ratio, 4),
            CacheExpirationEvents: Interlocked.Read(ref _cacheExpirationsCount));
    }

    /// <inheritdoc />
    public void Dispose() => _meter.Dispose();
}

