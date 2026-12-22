using AegisRate.Application.Abstractions;
using AegisRate.Application.DTOs;
using AegisRate.Domain.Caching;
using Microsoft.AspNetCore.Mvc;

namespace AegisRate.Api.Controllers;

/// <summary>
/// Provides Cache-Aside reads and Write-Through updates for demonstration resources.
/// </summary>
[ApiController]
[Route("api/resources")]
[Produces("application/json")]
public sealed class ResourcesController : ControllerBase
{
    private readonly IDistributedCacheService _cacheService;

    /// <summary>
    /// Initializes a new instance of <see cref="ResourcesController"/>.
    /// </summary>
    public ResourcesController(IDistributedCacheService cacheService)
    {
        _cacheService = cacheService;
    }

    /// <summary>
    /// Retrieves a resource using the Cache-Aside pattern with TTL and negative caching.
    /// </summary>
    /// <param name="id">Resource identifier (seeded IDs: <c>res-1</c>, <c>res-2</c>, <c>res-3</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resource along with cache hit/miss telemetry.</returns>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ResourceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ResourceResponse>> GetByIdAsync(
        [FromRoute] string id,
        CancellationToken cancellationToken)
    {
        var result = await _cacheService.GetResourceCacheAsideAsync(
            id,
            enableNegativeCaching: true,
            enableStampedeProtection: false,
            cancellationToken);

        Response.Headers["X-Cache"] = result.Outcome.ToString();

        if (result.Value is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Resource Not Found",
                Detail = result.Outcome == CacheLookupOutcome.NegativeHit
                    ? $"Resource '{id}' was not found (served from negative cache)."
                    : $"Resource '{id}' was not found in origin.",
                Instance = Request.Path
            });
        }

        return Ok(new ResourceResponse(
            Resource: result.Value,
            CacheOutcome: result.Outcome.ToString(),
            CacheKey: result.CacheKey,
            TtlSecondsApplied: result.TtlApplied?.TotalSeconds,
            ElapsedMs: result.ElapsedMs));
    }

    /// <summary>
    /// Updates or creates a resource in the simulated origin store and immediately updates Redis (Write-Through).
    /// </summary>
    /// <param name="id">Resource identifier.</param>
    /// <param name="request">Resource fields to save.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated resource.</returns>
    [HttpPut("{id}")]
    [ProducesResponseType(typeof(ResourceItem), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ResourceItem>> UpdateAsync(
        [FromRoute] string id,
        [FromBody] UpdateResourceRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await _cacheService.WriteThroughResourceAsync(
            id,
            request.Name,
            request.Description,
            request.Category,
            cancellationToken);

        Response.Headers["X-Cache"] = "WriteThrough";
        return Ok(updated);
    }
}
