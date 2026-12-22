namespace AegisRate.Domain.RateLimiting;

/// <summary>
/// Defines a rate limiting window rule.
/// </summary>
public sealed record RateLimitRule
{
    /// <summary>
    /// Initializes a new instance of <see cref="RateLimitRule"/>.
    /// </summary>
    /// <param name="name">Logical name of the rule (e.g., <c>per-ip</c>, <c>global</c>).</param>
    /// <param name="limit">Maximum allowed requests within the window.</param>
    /// <param name="window">Duration of a single counting window.</param>
    public RateLimitRule(string name, int limit, TimeSpan window)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Rule name must not be empty.", nameof(name));
        }

        if (limit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be greater than zero.");
        }

        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), window, "Window duration must be greater than zero.");
        }

        Name = name.Trim();
        Limit = limit;
        Window = window;
    }

    /// <summary>
    /// Gets the logical rule name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the maximum number of requests allowed per window.
    /// </summary>
    public int Limit { get; }

    /// <summary>
    /// Gets the duration of a single counting window.
    /// </summary>
    public TimeSpan Window { get; }
}
