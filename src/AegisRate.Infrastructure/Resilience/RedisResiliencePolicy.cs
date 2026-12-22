using AegisRate.Application.Options;
using AegisRate.Domain.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace AegisRate.Infrastructure.Resilience;

/// <summary>
/// State of the Redis circuit breaker.
/// </summary>
public enum CircuitState
{
    /// <summary>Normal operation; requests are sent to Redis.</summary>
    Closed = 0,

    /// <summary>Circuit tripped; requests fast-fail without calling Redis.</summary>
    Open = 1,

    /// <summary>Probe state after break duration; a single request tests Redis recovery.</summary>
    HalfOpen = 2
}

/// <summary>
/// Executes Redis operations with bounded retries, per-attempt timeouts, and a circuit breaker.
/// </summary>
public interface IRedisResiliencePolicy
{
    /// <summary>
    /// Gets the current circuit breaker state.
    /// </summary>
    CircuitState State { get; }

    /// <summary>
    /// Executes an asynchronous Redis operation protected by timeout, retry, and circuit breaker policies.
    /// </summary>
    Task<T> ExecuteAsync<T>(
        string operationName,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default thread-safe implementation of <see cref="IRedisResiliencePolicy"/>.
/// </summary>
public sealed class RedisResiliencePolicy : IRedisResiliencePolicy
{
    private readonly ResilienceOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RedisResiliencePolicy> _logger;
    private readonly object _stateLock = new();

    private CircuitState _state = CircuitState.Closed;
    private int _consecutiveFailures;
    private DateTimeOffset _openedUntilUtc;

    /// <summary>
    /// Initializes a new instance of <see cref="RedisResiliencePolicy"/>.
    /// </summary>
    public RedisResiliencePolicy(
        IOptions<ResilienceOptions> options,
        TimeProvider timeProvider,
        ILogger<RedisResiliencePolicy> logger)
    {
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public CircuitState State
    {
        get
        {
            lock (_stateLock)
            {
                return GetEffectiveStateLocked(_timeProvider.GetUtcNow());
            }
        }
    }

    /// <inheritdoc />
    public async Task<T> ExecuteAsync<T>(
        string operationName,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        ArgumentNullException.ThrowIfNull(action);

        EnsureCircuitAllowsCall(operationName);

        var maxRetries = Math.Max(0, _options.MaxRetryAttempts);
        var timeoutMs = Math.Max(50, _options.OperationTimeoutMs);
        var baseDelayMs = Math.Max(10, _options.RetryBaseDelayMs);

        Exception? lastException = null;

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(timeoutMs);

            try
            {
                var result = await action(attemptCts.Token).ConfigureAwait(false);
                RecordSuccess(operationName);
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Propagate caller-initiated cancellation immediately without tripping the circuit breaker.
                throw;
            }
            catch (OperationCanceledException ex)
            {
                lastException = new TimeoutException(
                    $"Redis operation '{operationName}' timed out after {timeoutMs} ms.", ex);
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                lastException = ex;
            }

            if (attempt < maxRetries)
            {
                var delayMs = baseDelayMs * (1 << Math.Min(attempt, 6));
                _logger.LogWarning(
                    lastException,
                    "Redis operation {OperationName} failed on attempt {Attempt}/{MaxAttempts}; retrying in {DelayMs} ms.",
                    operationName,
                    attempt + 1,
                    maxRetries + 1,
                    delayMs);

                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }
        }

        RecordFailure(operationName, lastException!);
        throw lastException!;
    }

    private void EnsureCircuitAllowsCall(string operationName)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            var effectiveState = GetEffectiveStateLocked(now);
            if (effectiveState == CircuitState.Open)
            {
                throw new RedisCircuitOpenException(
                    $"Redis circuit breaker is open until {_openedUntilUtc:O}; fast-failing '{operationName}'.");
            }

            if (effectiveState == CircuitState.HalfOpen && _state == CircuitState.Open)
            {
                _state = CircuitState.HalfOpen;
                _logger.LogInformation("Redis circuit breaker transitioned to HalfOpen for probe operation {OperationName}.", operationName);
            }
        }
    }

    private CircuitState GetEffectiveStateLocked(DateTimeOffset now)
    {
        if (_state == CircuitState.Open && now >= _openedUntilUtc)
        {
            return CircuitState.HalfOpen;
        }

        return _state;
    }

    private void RecordSuccess(string operationName)
    {
        lock (_stateLock)
        {
            if (_state != CircuitState.Closed)
            {
                _logger.LogInformation("Redis circuit breaker closed after successful operation {OperationName}.", operationName);
            }

            _state = CircuitState.Closed;
            _consecutiveFailures = 0;
        }
    }

    private void RecordFailure(string operationName, Exception exception)
    {
        var threshold = Math.Max(1, _options.CircuitBreakerFailureThreshold);
        var breakDuration = TimeSpan.FromSeconds(Math.Max(1, _options.CircuitBreakerBreakDurationSeconds));
        var now = _timeProvider.GetUtcNow();

        lock (_stateLock)
        {
            _consecutiveFailures++;

            if (_state == CircuitState.HalfOpen || _consecutiveFailures >= threshold)
            {
                _state = CircuitState.Open;
                _openedUntilUtc = now + breakDuration;
                _logger.LogError(
                    exception,
                    "Redis circuit breaker opened for {BreakSeconds}s after {FailureCount} failure(s) on {OperationName}.",
                    breakDuration.TotalSeconds,
                    _consecutiveFailures,
                    operationName);
            }
        }
    }
}
