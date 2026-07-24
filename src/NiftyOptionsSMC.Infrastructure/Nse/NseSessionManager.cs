using System.Net;
using Microsoft.Extensions.Logging;

namespace NiftyOptionsSMC.Infrastructure.Nse;

/// <summary>
/// Owns the single long-lived <see cref="HttpClient"/>/cookie-jar pair used for every NSE
/// call. Deliberately does NOT go through <c>IHttpClientFactory</c>'s pooled-handler model —
/// that pool recycles handlers on its own schedule (default lifetime 2 minutes), which would
/// silently drop the primed session cookies out from under an in-flight polling loop. A
/// scraping client that depends on a specific cookie jar needs to own its handler lifetime
/// directly (§3.3: "session lifetime... build session renewal as a first-class, tested
/// behavior, not an afterthought").
/// </summary>
public sealed class NseSessionManager(NseClientOptions options, ILogger<NseSessionManager> logger) : IDisposable
{
    private readonly object _gate = new();
    private HttpClient? _httpClient;
    private DateTime _primedAtUtc = DateTime.MinValue;

    public async Task<HttpClient> GetSessionClientAsync(CancellationToken ct = default)
    {
        bool needsPriming;
        lock (_gate)
        {
            needsPriming = _httpClient is null || DateTime.UtcNow - _primedAtUtc > options.SessionMaxAge;
        }

        if (needsPriming)
            await PrimeAsync(ct).ConfigureAwait(false);

        lock (_gate)
        {
            return _httpClient!;
        }
    }

    /// <summary>Forces a fresh cookie jar and re-primes — called when a response looks blocked or stale.</summary>
    public Task InvalidateAndRePrimeAsync(CancellationToken ct = default)
    {
        logger.LogWarning("NSE session looked blocked or stale — invalidating and re-priming.");
        return PrimeAsync(ct);
    }

    private async Task PrimeAsync(CancellationToken ct)
    {
        var handler = new HttpClientHandler
        {
            CookieContainer = new CookieContainer(),
            UseCookies = true,
            // §3.3: NSE serves Brotli (`br`) responses; .NET's SocketsHttpHandler decodes
            // gzip/deflate/brotli natively since .NET 7 — no NuGet Brotli package needed, and
            // no risk of the "encoding issue" failure mode the spec calls out, because we
            // never have to hand-roll decompression.
            AutomaticDecompression = DecompressionMethods.All,
        };

        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(options.BaseAddress),
            Timeout = options.HttpTimeout,
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(options.AcceptLanguage);
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        client.DefaultRequestHeaders.Referrer = new Uri(options.BaseAddress.TrimEnd('/') + options.RefererPath);

        try
        {
            // §3.3: a cold request straight to the option-chain endpoint fails — GET the
            // landing/option-chain page first so Akamai's bm_sv (and any other session)
            // cookie lands in the jar before the real API call is made.
            using var primingResponse = await client.GetAsync(options.SessionPrimingPath, ct).ConfigureAwait(false);
            logger.LogInformation(
                "NSE session primed (priming request to {Path} returned {StatusCode}).",
                options.SessionPrimingPath, (int)primingResponse.StatusCode);
        }
        catch (Exception ex)
        {
            // A failed priming GET still leaves us with a client/cookie-jar pair — swallow
            // here and let the caller's resilience pipeline retry the real request, which
            // will trigger another priming attempt on its next transient-failure retry.
            logger.LogWarning(ex, "NSE session priming request threw; proceeding with an unprimed session.");
        }

        lock (_gate)
        {
            _httpClient?.Dispose();
            _httpClient = client;
            _primedAtUtc = DateTime.UtcNow;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _httpClient?.Dispose();
        }
    }
}
