using System.Diagnostics;
using AegisRate.Application.Abstractions;
using AegisRate.Application.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace AegisRate.Api.Controllers;

/// <summary>
/// Executes interactive Redis caching pattern demonstration scenarios.
/// </summary>
[ApiController]
[Route("api/demo/scenarios")]
[Produces("application/json")]
public sealed class DemoScenariosController : ControllerBase
{
    private readonly IDistributedCacheService _cacheService;

    /// <summary>
    /// Initializes a new instance of <see cref="DemoScenariosController"/>.
    /// </summary>
    public DemoScenariosController(IDistributedCacheService cacheService)
    {
        _cacheService = cacheService;
    }

    /// <summary>
    /// Runs a named caching scenario: <c>cache-aside</c>, <c>write-through</c>,
    /// <c>cache-stampede</c>, <c>cache-penetration</c>, or <c>cache-avalanche</c>.
    /// </summary>
    /// <param name="scenario">Scenario name to execute.</param>
    /// <param name="request">Scenario parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Summary metrics and cache outcome breakdown.</returns>
    [HttpPost("{scenario}")]
    [ProducesResponseType(typeof(DemoScenarioResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<DemoScenarioResponse>> RunScenarioAsync(
        [FromRoute] string scenario,
        [FromBody] DemoScenarioRequest? request,
        CancellationToken cancellationToken)
    {
        var dto = request ?? new DemoScenarioRequest();
        var normalized = scenario.Trim().ToLowerInvariant();
        var stopwatch = Stopwatch.StartNew();
        var outcomeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ttls = new List<double>();
        string summary;

        switch (normalized)
        {
            case "cache-aside":
            {
                await _cacheService.InvalidateResourceAsync(dto.ResourceId, cancellationToken);
                var first = await _cacheService.GetResourceCacheAsideAsync(dto.ResourceId, cancellationToken: cancellationToken);
                var second = await _cacheService.GetResourceCacheAsideAsync(dto.ResourceId, cancellationToken: cancellationToken);

                RecordOutcome(outcomeCounts, first.Outcome.ToString(), ttls, first.TtlApplied);
                RecordOutcome(outcomeCounts, second.Outcome.ToString(), ttls, second.TtlApplied);
                summary = "Invalidated key, then performed two reads demonstrating a Miss followed by a Hit.";
                break;
            }

            case "write-through":
            {
                var updated = await _cacheService.WriteThroughResourceAsync(
                    dto.ResourceId,
                    dto.Name ?? $"Demo {dto.ResourceId}",
                    dto.Description ?? "Updated via write-through demo scenario.",
                    dto.Category ?? "demo",
                    cancellationToken);

                var read = await _cacheService.GetResourceCacheAsideAsync(dto.ResourceId, cancellationToken: cancellationToken);
                RecordOutcome(outcomeCounts, read.Outcome.ToString(), ttls, read.TtlApplied);
                summary = $"Updated origin to version {updated.Version} and immediately refreshed Redis cache.";
                break;
            }

            case "cache-stampede":
            {
                await _cacheService.InvalidateResourceAsync(dto.ResourceId, cancellationToken);
                var tasks = Enumerable.Range(0, dto.RequestCount)
                    .Select(_ => _cacheService.GetResourceCacheAsideAsync(
                        dto.ResourceId,
                        enableNegativeCaching: true,
                        enableStampedeProtection: dto.EnableStampedeProtection,
                        cancellationToken));

                var results = await Task.WhenAll(tasks);
                foreach (var result in results)
                {
                    RecordOutcome(outcomeCounts, result.Outcome.ToString(), ttls, result.TtlApplied);
                }

                summary = dto.EnableStampedeProtection
                    ? $"Executed {dto.RequestCount} concurrent cold reads with distributed lock stampede protection."
                    : $"Executed {dto.RequestCount} concurrent cold reads without stampede lock protection.";
                break;
            }

            case "cache-penetration":
            {
                var missingId = dto.ResourceId.StartsWith("missing-", StringComparison.OrdinalIgnoreCase)
                    ? dto.ResourceId
                    : $"missing-{dto.ResourceId}";

                await _cacheService.InvalidateResourceAsync(missingId, cancellationToken);
                for (var i = 0; i < dto.RequestCount; i++)
                {
                    var result = await _cacheService.GetResourceCacheAsideAsync(
                        missingId,
                        enableNegativeCaching: dto.EnableNegativeCaching,
                        enableStampedeProtection: false,
                        cancellationToken);

                    RecordOutcome(outcomeCounts, result.Outcome.ToString(), ttls, result.TtlApplied);
                }

                summary = dto.EnableNegativeCaching
                    ? $"Queried nonexistent key '{missingId}' {dto.RequestCount} times; negative caching absorbed repeat lookups."
                    : $"Queried nonexistent key '{missingId}' {dto.RequestCount} times without negative caching.";
                break;
            }

            case "cache-avalanche":
            {
                for (var i = 1; i <= dto.RequestCount; i++)
                {
                    var keyId = $"{dto.ResourceId}-av-{i}";
                    await _cacheService.InvalidateResourceAsync(keyId, cancellationToken);
                    await _cacheService.WriteThroughResourceAsync(
                        keyId,
                        $"Avalanche Sample {i}",
                        "Demonstrates randomized TTL jitter to spread expirations.",
                        "demo",
                        cancellationToken);

                    await _cacheService.InvalidateResourceAsync(keyId, cancellationToken);
                    var read = await _cacheService.GetResourceCacheAsideAsync(keyId, cancellationToken: cancellationToken);
                    RecordOutcome(outcomeCounts, read.Outcome.ToString(), ttls, read.TtlApplied);
                }

                summary = $"Populated {dto.RequestCount} keys with randomized TTL jitter to prevent synchronized expirations.";
                break;
            }

            default:
                return BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Unsupported Scenario",
                    Detail = $"Scenario '{scenario}' is not supported. Valid values: cache-aside, write-through, cache-stampede, cache-penetration, cache-avalanche.",
                    Instance = Request.Path
                });
        }

        stopwatch.Stop();
        return Ok(new DemoScenarioResponse(
            Scenario: normalized,
            Summary: summary,
            RequestCount: dto.RequestCount,
            OutcomeCounts: outcomeCounts,
            TtlsAppliedSeconds: ttls,
            TotalElapsedMs: stopwatch.Elapsed.TotalMilliseconds));
    }

    private static void RecordOutcome(
        IDictionary<string, int> counts,
        string outcome,
        ICollection<double> ttls,
        TimeSpan? ttlApplied)
    {
        counts[outcome] = counts.TryGetValue(outcome, out var current) ? current + 1 : 1;
        if (ttlApplied.HasValue)
        {
            ttls.Add(Math.Round(ttlApplied.Value.TotalSeconds, 2));
        }
    }
}
