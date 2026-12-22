using AegisRate.Domain.RateLimiting;

namespace AegisRate.Application.Abstractions;

/// <summary>
/// Evaluates requests against distributed Sliding Window Counter rules.
/// </summary>
public interface ISlidingWindowRateLimiter
{
    /// <summary>
    /// Atomically evaluates and, when allowed, increments the counter for the specified partition and rule.
    /// </summary>
    /// <param name="partitionKey">Unique identifier for the rate-limited entity (e.g., IP, user ID, API key, tenant ID).</param>
    /// <param name="rule">The rate limit rule specifying limit and window duration.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A <see cref="SlidingWindowDecision"/> describing whether the request is allowed and updated metrics.</returns>
    Task<SlidingWindowDecision> EvaluateAsync(
        string partitionKey,
        RateLimitRule rule,
        CancellationToken cancellationToken = default);
}
