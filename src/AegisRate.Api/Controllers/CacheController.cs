using AegisRate.Application.Abstractions;
using AegisRate.Application.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace AegisRate.Api.Controllers;

/// <summary>
/// Provides targeted cache invalidation for cached resources.
/// </summary>
[ApiController]
[Route("api/cache")]
[Produces("application/json")]
public sealed class CacheController : ControllerBase
{
    private readonly IDistributedCacheService _cacheService;

    /// <summary>
    /// Initializes a new instance of <see cref="CacheController"/>.
    /// </summary>
    public CacheController(IDistributedCacheService cacheService)
    {
        _cacheService = cacheService;
    }

    /// <summary>
    /// Invalidates a single resource entry in Redis (targeted cache invalidation).
    /// </summary>
    /// <param name="id">Identifier of the resource whose cache entry should be removed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Whether a cached key was found and removed.</returns>
    [HttpDelete("{id}")]
    [ProducesResponseType(typeof(CacheInvalidationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<CacheInvalidationResponse>> InvalidateAsync(
        [FromRoute] string id,
        CancellationToken cancellationToken)
    {
        var invalidated = await _cacheService.InvalidateResourceAsync(id, cancellationToken);
        return Ok(new CacheInvalidationResponse(id, invalidated));
    }
}
