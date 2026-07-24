using Microsoft.Extensions.Logging;

namespace NiftyOptionsSMC.Infrastructure.Resilience;

/// <summary>
/// Tunables for <see cref="ResiliencePipeline"/>. §3.3/§3.5 make retry/backoff/circuit-
/// breaking a hard requirement around every NSE HTTP call, not an optional nicety — sessions
/// go stale, Brotli decoding regressions recur, and IP/geo blocking is a live possibility.
/// </summary>
public sealed record ResilienceOptions
{
    public int MaxRetries { get; init; } = 4;
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Consecutive failures (after retries are exhausted) before the circuit opens.</summary>
    public int CircuitBreakerFailureThreshold { get; init; } = 5;

    /// <summary>How long the circuit stays open before allowing one trial (half-open) call.</summary>
    public TimeSpan CircuitBreakerOpenDuration { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Fail-fast config validation — called on construction so a bad setting (e.g. a negative
    /// retry count from a mis-typed config file) surfaces at startup, not on the first real
    /// call under load.
    /// </summary>
    public void Validate()
    {
        if (MaxRetries < 0)
            throw new ArgumentOutOfRangeException(nameof(MaxRetries), MaxRetries, "MaxRetries cannot be negative.");
        if (BaseDelay <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(BaseDelay), BaseDelay, "BaseDelay must be positive.");
        if (MaxDelay < BaseDelay)
            throw new ArgumentOutOfRangeException(nameof(MaxDelay), MaxDelay, "MaxDelay cannot be less than BaseDelay.");
        if (CircuitBreakerFailureThreshold <= 0)
            throw new ArgumentOutOfRangeException(nameof(CircuitBreakerFailureThreshold), CircuitBreakerFailureThreshold, "CircuitBreakerFailureThreshold must be positive.");
        if (CircuitBreakerOpenDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(CircuitBreakerOpenDuration), CircuitBreakerOpenDuration, "CircuitBreakerOpenDuration must be positive.");
    }
}

/// <summary>Thrown when a call is rejected because the circuit breaker is open.</summary>
public sealed class CircuitOpenException(TimeSpan retryAfter)
    : Exception($"Circuit breaker is open; retry after {retryAfter.TotalSeconds:F0}s.")
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Public so callers (e.g. a health check) can report on it without reaching into internals.
/// </summary>
public enum CircuitBreakerState { Closed, Open, HalfOpen }

/// <summary>
/// A small, self-contained retry + circuit-breaker pipeline — this project's stand-in for
/// Polly (see /docs/BUILD-NOTES.md for why: this sandbox cannot restore NuGet packages).
/// Retries use exponential backoff with full jitter; the circuit breaker trips after
/// <see cref="ResilienceOptions.CircuitBreakerFailureThreshold"/> consecutive exhausted
/// retry sequences and only allows a single half-open trial call once the cool-down elapses.
/// One instance should be shared across calls to the same logical endpoint/dependency.
/// </summary>
public sealed class ResiliencePipeline
{
    private readonly ResilienceOptions _options;
    private readonly ILogger _logger;
    private readonly string _name;
    private readonly object _lock = new();
    private CircuitBreakerState _state = CircuitBreakerState.Closed;
    private int _consecutiveFailures;
    private DateTime _openedAtUtc;

    public ResiliencePipeline(ResilienceOptions options, ILogger logger, string name)
    {
        options.Validate();
        _options = options;
        _logger = logger;
        _name = name;
    }

    /// <summary>Current circuit state, exposed read-only for health checks / diagnostics.</summary>
    public CircuitBreakerState State
    {
        get { lock (_lock) { return _state; } }
    }

    /// <summary>Consecutive failures observed since the circuit last closed, for diagnostics.</summary>
    public int ConsecutiveFailures
    {
        get { lock (_lock) { return _consecutiveFailures; } }
    }

    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> action,
        Func<Exception, bool>? isTransient = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        isTransient ??= _ => true;

        ThrowIfCircuitOpen();

        Exception? lastException = null;

        for (int attempt = 0; attempt <= _options.MaxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var result = await action(ct).ConfigureAwait(false);
                OnSuccess();
                return result;
            }
            catch (Exception ex) when (isTransient(ex) && attempt < _options.MaxRetries)
            {
                lastException = ex;
                var delay = ComputeJitteredDelay(attempt);
                _logger.LogWarning(
                    "[{PipelineName}] attempt {Attempt}/{MaxRetries} failed: {Message}. Retrying in {DelayMs}ms.",
                    _name, attempt + 1, _options.MaxRetries + 1, ex.Message, delay.TotalMilliseconds);
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                lastException = ex;
                break;
            }
        }

        OnFailure();
        throw new InvalidOperationException($"[{_name}] all retry attempts exhausted.", lastException);
    }

    private TimeSpan ComputeJitteredDelay(int attempt)
    {
        double exponential = _options.BaseDelay.TotalMilliseconds * Math.Pow(2, attempt);
        double capped = Math.Min(exponential, _options.MaxDelay.TotalMilliseconds);

        // Random.Shared (net6.0+) is thread-safe by design — no manual locking needed, unlike
        // a private `Random` instance shared across concurrent callers.
        double jittered = Random.Shared.NextDouble() * capped; // full jitter: uniform(0, capped)

        return TimeSpan.FromMilliseconds(jittered);
    }

    private void ThrowIfCircuitOpen()
    {
        lock (_lock)
        {
            if (_state == CircuitBreakerState.Open)
            {
                var elapsed = DateTime.UtcNow - _openedAtUtc;
                if (elapsed < _options.CircuitBreakerOpenDuration)
                    throw new CircuitOpenException(_options.CircuitBreakerOpenDuration - elapsed);

                _state = CircuitBreakerState.HalfOpen;
                _logger.LogInformation("[{PipelineName}] circuit breaker entering half-open trial.", _name);
            }
        }
    }

    private void OnSuccess()
    {
        lock (_lock)
        {
            if (_state != CircuitBreakerState.Closed)
                _logger.LogInformation("[{PipelineName}] circuit breaker closing after successful trial.", _name);

            _state = CircuitBreakerState.Closed;
            _consecutiveFailures = 0;
        }
    }

    private void OnFailure()
    {
        lock (_lock)
        {
            _consecutiveFailures++;

            if (_state == CircuitBreakerState.HalfOpen || _consecutiveFailures >= _options.CircuitBreakerFailureThreshold)
            {
                _state = CircuitBreakerState.Open;
                _openedAtUtc = DateTime.UtcNow;
                _logger.LogError(
                    "[{PipelineName}] circuit breaker OPEN after {Failures} consecutive failures. Cooling down for {Seconds}s.",
                    _name, _consecutiveFailures, _options.CircuitBreakerOpenDuration.TotalSeconds);
            }
        }
    }
}
