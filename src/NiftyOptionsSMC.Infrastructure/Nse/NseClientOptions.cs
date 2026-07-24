namespace NiftyOptionsSMC.Infrastructure.Nse;

/// <summary>
/// Configuration for the NSE HTTP client. Every tunable here is deliberately a setting, not
/// a literal buried in the client code — §3.5 explicitly flags the polling cadence as "a
/// default, not a constant" because NSE's own throttling behavior has moved before and may
/// move again.
/// </summary>
public sealed record NseClientOptions
{
    public string BaseAddress { get; init; } = "https://www.nseindia.com";

    /// <summary>
    /// A realistic desktop browser UA (§3.3). NSE's Akamai-fronted endpoints are far more
    /// likely to block requests carrying an obviously non-browser UA (e.g. the default
    /// `HttpClient`/`curl` one).
    /// </summary>
    public string UserAgent { get; init; } =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";

    public string AcceptLanguage { get; init; } = "en-US,en;q=0.9";

    /// <summary>Path hit first to collect session cookies, notably Akamai's bm_sv (§3.3).</summary>
    public string SessionPrimingPath { get; init; } = "/option-chain";

    /// <summary>Sent as the Referer header on subsequent API calls (§3.3).</summary>
    public string RefererPath { get; init; } = "/option-chain";

    /// <summary>
    /// Proactive session refresh age. §3.3 documents sessions going stale after "a few
    /// hours" even without an intervening failure — this forces a re-prime before that
    /// happens rather than waiting to detect a block first.
    /// </summary>
    public TimeSpan SessionMaxAge { get; init; } = TimeSpan.FromHours(3);

    /// <summary>Exchange-side hard throttle ceiling (§3.5) — a safety net, not the primary pacing mechanism.</summary>
    public int MaxRequestsPerSecond { get; init; } = 3;

    public TimeSpan HttpTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Fail-fast config validation, called when the client is registered (see
    /// <see cref="InfrastructureServiceCollectionExtensions.AddNseInfrastructure"/>) so a bad
    /// setting surfaces at startup rather than on the first poll.
    /// </summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(BaseAddress) || !Uri.TryCreate(BaseAddress, UriKind.Absolute, out _))
            throw new ArgumentException("BaseAddress must be a valid absolute URI.", nameof(BaseAddress));
        if (string.IsNullOrWhiteSpace(UserAgent))
            throw new ArgumentException("UserAgent cannot be empty — NSE's Akamai front-end is far more likely to block a blank/default UA.", nameof(UserAgent));
        if (string.IsNullOrWhiteSpace(SessionPrimingPath) || !SessionPrimingPath.StartsWith('/'))
            throw new ArgumentException("SessionPrimingPath must be a root-relative path (e.g. '/option-chain').", nameof(SessionPrimingPath));
        if (SessionMaxAge <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(SessionMaxAge), SessionMaxAge, "SessionMaxAge must be positive.");
        if (MaxRequestsPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxRequestsPerSecond), MaxRequestsPerSecond, "MaxRequestsPerSecond must be positive.");
        if (HttpTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(HttpTimeout), HttpTimeout, "HttpTimeout must be positive.");
    }
}
