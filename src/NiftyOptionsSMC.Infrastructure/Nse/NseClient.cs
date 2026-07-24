using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Infrastructure.Nse.Dto;
using NiftyOptionsSMC.Infrastructure.Resilience;

namespace NiftyOptionsSMC.Infrastructure.Nse;

/// <summary>Raised when a response looks like an Akamai block/challenge page or a stale-session response, not real data.</summary>
public sealed class NseBlockedException(string message) : Exception(message);

/// <summary>
/// Concrete <see cref="INseClient"/> against NSE's unofficial public endpoints (§3). All of
/// session priming, header handling, Brotli decoding, rate limiting, and retry/circuit
/// breaking live here — callers just await a typed response.
/// </summary>
public sealed class NseClient : INseClient
{
    private readonly NseSessionManager _sessionManager;
    private readonly ResiliencePipeline _resilience;
    private readonly SlidingWindowRateLimiter _rateLimiter;
    private readonly ILogger<NseClient> _logger;

    public NseClient(
        NseClientOptions options,
        NseSessionManager sessionManager,
        ILogger<NseClient> logger,
        ILoggerFactory loggerFactory)
    {
        options.Validate();
        _sessionManager = sessionManager;
        _logger = logger;
        _rateLimiter = new SlidingWindowRateLimiter(options.MaxRequestsPerSecond, TimeSpan.FromSeconds(1));
        _resilience = new ResiliencePipeline(
            new ResilienceOptions(),
            loggerFactory.CreateLogger("NiftyOptionsSMC.Infrastructure.Nse.ResiliencePipeline"),
            name: "NseClient");
    }

    /// <summary>Current circuit-breaker state, surfaced for <see cref="NseClientHealthCheck"/>.</summary>
    public CircuitBreakerState CircuitState => _resilience.State;

    private static void ValidateSymbol(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            throw new ArgumentException("Symbol cannot be null or whitespace.", nameof(symbol));
    }

    public async Task<OptionChainResponse> GetIndexOptionChainAsync(string symbol, CancellationToken ct = default)
    {
        ValidateSymbol(symbol);
        var body = await FetchRawAsync($"/api/option-chain-indices?symbol={Uri.EscapeDataString(symbol)}", ct).ConfigureAwait(false);
        return NseOptionChainMapper.ParseOptionChain(body);
    }

    public async Task<OptionChainResponse> GetEquityOptionChainAsync(string symbol, CancellationToken ct = default)
    {
        ValidateSymbol(symbol);
        var body = await FetchRawAsync($"/api/option-chain-equities?symbol={Uri.EscapeDataString(symbol)}", ct).ConfigureAwait(false);
        return NseOptionChainMapper.ParseOptionChain(body);
    }

    public async Task<HolidayMasterResponse> GetHolidayMasterAsync(CancellationToken ct = default)
    {
        var body = await FetchRawAsync("/api/holiday-master?type=trading", ct).ConfigureAwait(false);
        return NseOptionChainMapper.ParseHolidayMaster(body);
    }

    public async Task<MarketStatusResponse> GetMarketStatusAsync(CancellationToken ct = default)
    {
        var body = await FetchRawAsync("/api/marketStatus", ct).ConfigureAwait(false);
        return NseOptionChainMapper.ParseMarketStatus(body);
    }

    private async Task<string> FetchRawAsync(string relativeUrlWithQuery, CancellationToken ct)
    {
        await _rateLimiter.WaitForSlotAsync(ct).ConfigureAwait(false);

        return await _resilience.ExecuteAsync(
            action: async innerCt =>
            {
                var client = await _sessionManager.GetSessionClientAsync(innerCt).ConfigureAwait(false);

                using var response = await client.GetAsync(relativeUrlWithQuery, innerCt).ConfigureAwait(false);

                if (IsLikelyBlockedResponse(response))
                {
                    await _sessionManager.InvalidateAndRePrimeAsync(innerCt).ConfigureAwait(false);
                    throw new NseBlockedException(
                        $"NSE response for {relativeUrlWithQuery} looked blocked (status {(int)response.StatusCode}).");
                }

                var contentType = response.Content.Headers.ContentType?.MediaType;
                var body = await response.Content.ReadAsStringAsync(innerCt).ConfigureAwait(false);

                if (contentType is not null && !contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
                {
                    // Akamai bot-check/challenge pages come back as text/html even on an
                    // /api/* path (§3.3) — that's a session-needs-re-priming signal, not a
                    // real payload to attempt parsing as JSON.
                    await _sessionManager.InvalidateAndRePrimeAsync(innerCt).ConfigureAwait(false);
                    throw new NseBlockedException(
                        $"Expected JSON from {relativeUrlWithQuery} but content-type was '{contentType}'.");
                }

                response.EnsureSuccessStatusCode();
                _logger.LogDebug("NSE fetch succeeded: {Url} ({Bytes} bytes)", relativeUrlWithQuery, body.Length);
                return body;
            },
            isTransient: ex => ex is NseBlockedException or HttpRequestException or TaskCanceledException or JsonException or IOException,
            ct: ct).ConfigureAwait(false);
    }

    private static bool IsLikelyBlockedResponse(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.Forbidden
            or HttpStatusCode.Unauthorized
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.BadGateway;
}
