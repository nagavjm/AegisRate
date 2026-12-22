namespace AegisRate.Domain.RateLimiting;

/// <summary>
/// Pure, deterministic Sliding Window Counter calculation matching the atomic Redis Lua script logic.
/// </summary>
public static class SlidingWindowCalculator
{
    private const double Epsilon = 1e-9;

    /// <summary>
    /// Computes the overlap weight for the previous window based on elapsed time in the current window.
    /// </summary>
    /// <param name="windowMs">Duration of a single window in milliseconds.</param>
    /// <param name="elapsedMs">Elapsed milliseconds within the current window.</param>
    /// <returns>A value clamped to the inclusive range [0.0, 1.0].</returns>
    public static double CalculatePreviousWindowWeight(long windowMs, long elapsedMs)
    {
        if (windowMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowMs), windowMs, "Window duration must be positive.");
        }

        var raw = (double)(windowMs - elapsedMs) / windowMs;
        return Math.Clamp(raw, 0.0, 1.0);
    }

    /// <summary>
    /// Computes the effective weighted count for the Sliding Window Counter algorithm.
    /// </summary>
    public static double CalculateWeightedCount(long currentWindowCount, long previousWindowCount, double previousWindowWeight)
    {
        return currentWindowCount + (previousWindowCount * previousWindowWeight);
    }

    /// <summary>
    /// Calculates the Unix epoch millisecond start timestamp of the window containing <paramref name="utcNow"/>.
    /// </summary>
    public static (long CurrentWindowStartMs, long PreviousWindowStartMs, long ElapsedMs, DateTimeOffset ResetAtUtc) GetWindowBoundaries(
        DateTimeOffset utcNow,
        TimeSpan window)
    {
        var windowMs = (long)window.TotalMilliseconds;
        if (windowMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(window), window, "Window duration must be at least 1 millisecond.");
        }

        var nowMs = utcNow.ToUnixTimeMilliseconds();
        var currentWindowStartMs = (nowMs / windowMs) * windowMs;
        var previousWindowStartMs = currentWindowStartMs - windowMs;
        var elapsedMs = nowMs - currentWindowStartMs;
        var resetAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(currentWindowStartMs + windowMs);

        return (currentWindowStartMs, previousWindowStartMs, elapsedMs, resetAtUtc);
    }

    /// <summary>
    /// Evaluates a single request against the provided previous and current window counters without mutating external state.
    /// </summary>
    public static SlidingWindowDecision Evaluate(
        RateLimitRule rule,
        long currentWindowCount,
        long previousWindowCount,
        long elapsedMs,
        DateTimeOffset resetAtUtc)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var windowMs = (long)rule.Window.TotalMilliseconds;
        var weight = CalculatePreviousWindowWeight(windowMs, elapsedMs);
        var weightedBefore = CalculateWeightedCount(currentWindowCount, previousWindowCount, weight);
        var weightedIfAllowed = weightedBefore + 1.0;

        if (weightedIfAllowed <= rule.Limit + Epsilon)
        {
            var newCurrent = currentWindowCount + 1;
            var remaining = Math.Max(0, (long)Math.Floor(rule.Limit - weightedIfAllowed + Epsilon));
            return new SlidingWindowDecision(
                IsAllowed: true,
                Limit: rule.Limit,
                CurrentWindowCount: newCurrent,
                PreviousWindowCount: previousWindowCount,
                PreviousWindowWeight: weight,
                WeightedCount: weightedIfAllowed,
                Remaining: remaining,
                RetryAfter: TimeSpan.Zero,
                ResetAtUtc: resetAtUtc);
        }

        var retryAfterMs = CalculateRetryAfterMs(rule.Limit, currentWindowCount, previousWindowCount, weight, windowMs, elapsedMs);
        return new SlidingWindowDecision(
            IsAllowed: false,
            Limit: rule.Limit,
            CurrentWindowCount: currentWindowCount,
            PreviousWindowCount: previousWindowCount,
            PreviousWindowWeight: weight,
            WeightedCount: weightedBefore,
            Remaining: 0,
            RetryAfter: TimeSpan.FromMilliseconds(retryAfterMs),
            ResetAtUtc: resetAtUtc);
    }

    /// <summary>
    /// Estimates the minimum milliseconds to wait before the weighted count drops enough to admit one request.
    /// </summary>
    public static long CalculateRetryAfterMs(
        int limit,
        long currentWindowCount,
        long previousWindowCount,
        double previousWindowWeight,
        long windowMs,
        long elapsedMs)
    {
        var remainingInWindowMs = Math.Max(1L, windowMs - elapsedMs);
        if (previousWindowCount <= 0)
        {
            return remainingInWindowMs;
        }

        var overflow = (currentWindowCount + 1.0 + (previousWindowCount * previousWindowWeight)) - limit;
        if (overflow <= 0)
        {
            return 1;
        }

        var estimatedMs = (long)Math.Ceiling((overflow / previousWindowCount) * windowMs);
        return Math.Clamp(estimatedMs, 1L, remainingInWindowMs);
    }
}
