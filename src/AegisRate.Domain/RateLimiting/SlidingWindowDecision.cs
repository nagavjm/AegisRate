namespace AegisRate.Domain.RateLimiting;

/// <summary>
/// Represents the outcome of evaluating a request against a Sliding Window Counter rule.
/// </summary>
/// <param name="IsAllowed">True if the request is permitted; false if the rate limit is exceeded.</param>
/// <param name="Limit">Configured maximum requests per window.</param>
/// <param name="CurrentWindowCount">Request count in the current window after evaluation.</param>
/// <param name="PreviousWindowCount">Request count in the immediately preceding window.</param>
/// <param name="PreviousWindowWeight">Overlap weight applied to the previous window (0.0 to 1.0).</param>
/// <param name="WeightedCount">Effective weighted request count after evaluation.</param>
/// <param name="Remaining">Estimated remaining requests allowed in the current moment.</param>
/// <param name="RetryAfter">Suggested wait duration before retrying when rejected; <see cref="TimeSpan.Zero"/> when allowed.</param>
/// <param name="ResetAtUtc">UTC timestamp when the current window expires.</param>
public sealed record SlidingWindowDecision(
    bool IsAllowed,
    int Limit,
    long CurrentWindowCount,
    long PreviousWindowCount,
    double PreviousWindowWeight,
    double WeightedCount,
    long Remaining,
    TimeSpan RetryAfter,
    DateTimeOffset ResetAtUtc);
