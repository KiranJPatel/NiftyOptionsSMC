namespace NiftyOptionsSMC.Infrastructure.Resilience;

/// <summary>
/// A defense-in-depth safety net against NSE's exchange-side hard throttle of roughly
/// 3 requests/second (§3.5, BennyThadikaran/NseIndiaApi). The *primary* pacing mechanism is
/// each symbol's 60-second polling interval in the Workers project — this limiter exists so
/// that a burst (startup, multiple symbols refreshing at once, a retry storm) can never
/// exceed the exchange-side ceiling even if a higher layer's pacing logic has a bug.
/// </summary>
public sealed class SlidingWindowRateLimiter(int maxRequests, TimeSpan window)
{
    private readonly Queue<DateTime> _timestamps = new();
    private readonly object _lock = new();

    public async Task WaitForSlotAsync(CancellationToken ct = default)
    {
        while (true)
        {
            TimeSpan waitTime;

            lock (_lock)
            {
                var now = DateTime.UtcNow;
                while (_timestamps.Count > 0 && now - _timestamps.Peek() > window)
                    _timestamps.Dequeue();

                if (_timestamps.Count < maxRequests)
                {
                    _timestamps.Enqueue(now);
                    return;
                }

                waitTime = window - (now - _timestamps.Peek());
            }

            if (waitTime > TimeSpan.Zero)
                await Task.Delay(waitTime, ct).ConfigureAwait(false);
        }
    }
}
