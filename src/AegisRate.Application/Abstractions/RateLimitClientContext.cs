namespace AegisRate.Application.Abstractions;

/// <summary>
/// Captures the client and request identifiers extracted for rate limit evaluation.
/// </summary>
/// <param name="ClientIp">Resolved client IP address.</param>
/// <param name="UserId">Authenticated user identifier (if present).</param>
/// <param name="ApiKey">API key identifier (hashed or masked before keying/logging).</param>
/// <param name="TenantId">Tenant identifier (if present).</param>
/// <param name="EndpointKey">Normalized endpoint key (e.g., <c>POST:/api/login</c>).</param>
public sealed record RateLimitClientContext(
    string? ClientIp,
    string? UserId,
    string? ApiKey,
    string? TenantId,
    string EndpointKey);
