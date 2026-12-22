using System.Security.Cryptography;
using System.Text;
using AegisRate.Application.Abstractions;
using AegisRate.Application.Options;
using AegisRate.Domain.RateLimiting;

namespace AegisRate.Application.RateLimiting;

/// <summary>
/// Represents a single resolved rate limit check to execute for a request.
/// </summary>
/// <param name="Strategy">The strategy being enforced.</param>
/// <param name="PartitionKey">The entity partition key for Redis.</param>
/// <param name="Rule">The rule defining limit and window duration.</param>
public sealed record ResolvedRateLimitCheck(
    RateLimitStrategy Strategy,
    string PartitionKey,
    RateLimitRule Rule);

/// <summary>
/// Resolves all applicable rate limit strategies and partition keys for an incoming request context.
/// </summary>
public static class RateLimitPolicyResolver
{
    /// <summary>
    /// Builds the ordered list of rate limit checks to evaluate for the given request.
    /// </summary>
    public static IReadOnlyList<ResolvedRateLimitCheck> Resolve(
        RateLimitingOptions options,
        RateLimitClientContext context,
        string httpMethod,
        string requestPath)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(context);

        var checks = new List<ResolvedRateLimitCheck>(6);

        if (options.Global.Enabled && options.Global.Limit > 0 && options.Global.WindowSeconds > 0)
        {
            checks.Add(new ResolvedRateLimitCheck(
                RateLimitStrategy.Global,
                "all",
                new RateLimitRule("global", options.Global.Limit, TimeSpan.FromSeconds(options.Global.WindowSeconds))));
        }

        if (options.PerTenant.Enabled && !string.IsNullOrWhiteSpace(context.TenantId))
        {
            checks.Add(new ResolvedRateLimitCheck(
                RateLimitStrategy.PerTenant,
                context.TenantId.Trim(),
                new RateLimitRule("per-tenant", options.PerTenant.Limit, TimeSpan.FromSeconds(options.PerTenant.WindowSeconds))));
        }

        if (options.PerApiKey.Enabled && !string.IsNullOrWhiteSpace(context.ApiKey))
        {
            // Hash API keys before storing them as Redis keys so raw credentials are never persisted or logged.
            checks.Add(new ResolvedRateLimitCheck(
                RateLimitStrategy.PerApiKey,
                HashIdentifier(context.ApiKey.Trim()),
                new RateLimitRule("per-api-key", options.PerApiKey.Limit, TimeSpan.FromSeconds(options.PerApiKey.WindowSeconds))));
        }

        if (options.PerUser.Enabled && !string.IsNullOrWhiteSpace(context.UserId))
        {
            checks.Add(new ResolvedRateLimitCheck(
                RateLimitStrategy.PerUser,
                context.UserId.Trim(),
                new RateLimitRule("per-user", options.PerUser.Limit, TimeSpan.FromSeconds(options.PerUser.WindowSeconds))));
        }

        if (options.PerIp.Enabled && !string.IsNullOrWhiteSpace(context.ClientIp))
        {
            checks.Add(new ResolvedRateLimitCheck(
                RateLimitStrategy.PerIp,
                context.ClientIp.Trim(),
                new RateLimitRule("per-ip", options.PerIp.Limit, TimeSpan.FromSeconds(options.PerIp.WindowSeconds))));
        }

        foreach (var endpointRule in options.EndpointRules)
        {
            var methodMatches = endpointRule.Method == "*" ||
                string.Equals(endpointRule.Method, httpMethod, StringComparison.OrdinalIgnoreCase);

            var pathMatches = requestPath.StartsWith(endpointRule.PathPrefix, StringComparison.OrdinalIgnoreCase);

            if (methodMatches && pathMatches && endpointRule.Limit > 0 && endpointRule.WindowSeconds > 0)
            {
                var identity = context.UserId ?? context.ClientIp ?? "anonymous";
                checks.Add(new ResolvedRateLimitCheck(
                    RateLimitStrategy.PerEndpoint,
                    $"{context.EndpointKey}:{identity}",
                    new RateLimitRule(endpointRule.Name, endpointRule.Limit, TimeSpan.FromSeconds(endpointRule.WindowSeconds))));
            }
        }

        return checks;
    }

    /// <summary>
    /// Computes a short SHA-256 hex digest so sensitive identifiers (such as API keys) are never stored raw in Redis keys or logs.
    /// </summary>
    public static string HashIdentifier(string rawValue)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawValue));
        return Convert.ToHexString(bytes.AsSpan(0, 16)).ToLowerInvariant();
    }
}
