namespace AegisRate.Domain.Common;

/// <summary>
/// Base exception type for domain-level invariant violations in AegisRate.
/// </summary>
public abstract class DomainException : Exception
{
    /// <summary>
    /// Initializes a new instance of <see cref="DomainException"/>.
    /// </summary>
    /// <param name="message">A human-readable description of the error.</param>
    protected DomainException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of <see cref="DomainException"/> with an inner exception.
    /// </summary>
    /// <param name="message">A human-readable description of the error.</param>
    /// <param name="innerException">The underlying cause of the error.</param>
    protected DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
