using System.Globalization;
using System.Security.Claims;
using AegisRate.Application.Abstractions;
using AegisRate.Application.Options;
using AegisRate.Application.RateLimiting;
using AegisRate.Domain.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Api.Middleware;

/// <summary>
/// ASP.NET Core middleware that enforces distributed Sliding Window Counter rate limits across configured strategies.
/// </summary>
public sealed class RateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RateLimitingMiddleware> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="RateLimitingMiddleware"/>.
    /// </summary>
    public RateLimitingMiddleware(
        RequestDelegate next,
        ILogger<RateLimitingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    /// <summary>
    /// Evaluates applicable rate limit policies for the current HTTP request.
    /// </summary>
    public async Task InvokeAsync(
        HttpContext context,
        ISlidingWindowRateLimiter rateLimiter,
        IOptions<RateLimitingOptions> optionsAccessor)
    {
        var options = optionsAccessor.Value;
        var path = context.Request.Path.Value ?? "/";

        if (!options.Enabled || IsExcludedPath(path, options.ExcludedPathPrefixes))
        {
            await _next(context);
            return;
        }

        var clientContext = ExtractClientContext(context, options);
        var checks = RateLimitPolicyResolver.Resolve(options, clientContext, context.Request.Method, path);

        if (checks.Count == 0)
        {
            await _next(context);
            return;
        }

        SlidingWindowDecision? tightestAllowed = null;
        RateLimitRule? tightestRule = null;

        try
        {
            foreach (var check in checks)
            {
                var decision = await rateLimiter.EvaluateAsync(
                    check.PartitionKey,
                    check.Rule,
                    context.RequestAborted);

                if (!decision.IsAllowed)
                {
                    WriteRateLimitHeaders(context.Response, decision, check.Rule);
                    var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(decision.RetryAfter.TotalSeconds));
                    context.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

                    _logger.LogWarning(
                        "Rate limit exceeded for rule {RuleName} (Strategy={Strategy}, Path={Path}, RetryAfterSeconds={RetryAfterSeconds}).",
                        check.Rule.Name,
                        check.Strategy,
                        path,
                        retryAfterSeconds);

                    context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    await context.Response.WriteAsJsonAsync(new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too Many Requests",
                        Detail = $"Rate limit exceeded for policy '{check.Rule.Name}'. Retry after {retryAfterSeconds} second(s).",
                        Instance = path
                    }, context.RequestAborted);
                    return;
                }

                if (tightestAllowed is null || decision.Remaining < tightestAllowed.Remaining)
                {
                    tightestAllowed = decision;
                    tightestRule = check.Rule;
                }
            }
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            if (options.FailureMode == RateLimitFailureMode.FailClosed)
            {
                _logger.LogError(ex, "Redis unavailable and FailureMode=FailClosed; rejecting request {Method} {Path}.", context.Request.Method, path);
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = "Service Unavailable",
                    Detail = "Rate limiting service is temporarily unavailable.",
                    Instance = path
                }, context.RequestAborted);
                return;
            }

            _logger.LogWarning(ex, "Redis unavailable and FailureMode=FailOpen; allowing request {Method} {Path}.", context.Request.Method, path);
            await _next(context);
            return;
        }

        if (tightestAllowed is not null && tightestRule is not null)
        {
            WriteRateLimitHeaders(context.Response, tightestAllowed, tightestRule);
        }

        await _next(context);
    }

    private static bool IsExcludedPath(string path, IEnumerable<string> excludedPrefixes)
    {
        foreach (var prefix in excludedPrefixes)
        {
            if (!string.IsNullOrWhiteSpace(prefix) &&
                path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static RateLimitClientContext ExtractClientContext(HttpContext context, RateLimitingOptions options)
    {
        var remoteIp = context.Connection.RemoteIpAddress?.ToString();
        var clientIp = ResolveClientIp(remoteIp, context.Request.Headers["X-Forwarded-For"].FirstOrDefault(), options.TrustedProxies);

        var userId = context.User?.Identity?.IsAuthenticated == true
            ? context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub")
            : null;

        var apiKey = context.Request.Headers.TryGetValue(options.ApiKeyHeaderName, out var apiKeyValues)
            ? apiKeyValues.FirstOrDefault()
            : null;

        var tenantId = context.User?.FindFirstValue("tenant_id")
            ?? context.User?.FindFirstValue("tid")
            ?? (context.Request.Headers.TryGetValue(options.TenantIdHeaderName, out var tenantValues)
                ? tenantValues.FirstOrDefault()
                : null);

        var endpointKey = $"{context.Request.Method.ToUpperInvariant()}:{(context.Request.Path.Value ?? "/").ToLowerInvariant()}";

        return new RateLimitClientContext(clientIp, userId, apiKey, tenantId, endpointKey);
    }

    /// <summary>
    /// Uses <c>X-Forwarded-For</c> only when the immediate remote peer is explicitly configured as a trusted proxy.
    /// </summary>
    public static string? ResolveClientIp(
        string? remoteIp,
        string? forwardedForHeader,
        IReadOnlyCollection<string> trustedProxies)
    {
        if (!string.IsNullOrWhiteSpace(remoteIp) &&
            !string.IsNullOrWhiteSpace(forwardedForHeader) &&
            trustedProxies.Contains(remoteIp, StringComparer.OrdinalIgnoreCase))
        {
            var firstHop = forwardedForHeader
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(firstHop))
            {
                return firstHop;
            }
        }

        return remoteIp;
    }

    private static void WriteRateLimitHeaders(
        HttpResponse response,
        SlidingWindowDecision decision,
        RateLimitRule rule)
    {
        var windowSeconds = (int)Math.Ceiling(rule.Window.TotalSeconds);
        response.Headers["RateLimit-Limit"] = decision.Limit.ToString(CultureInfo.InvariantCulture);
        response.Headers["RateLimit-Remaining"] = decision.Remaining.ToString(CultureInfo.InvariantCulture);
        response.Headers["RateLimit-Reset"] = decision.ResetAtUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        response.Headers["RateLimit-Policy"] = $"{decision.Limit};w={windowSeconds};name=\"{rule.Name}\"";
    }
}
