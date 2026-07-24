using NiftyOptionsSMC.Application.Abstractions;

namespace NiftyOptionsSMC.Tests.Workers;

/// <summary>A controllable <see cref="INseClient"/> stand-in — returns whatever response the test sets before each call, so a test can simulate NSE returning the same (stale) or different (fresh) payload across successive polls.</summary>
internal sealed class FakeNseClient : INseClient
{
    public OptionChainResponse? NextIndexResponse { get; set; }

    public Task<OptionChainResponse> GetIndexOptionChainAsync(string symbol, CancellationToken ct = default) =>
        Task.FromResult(NextIndexResponse ?? throw new InvalidOperationException("NextIndexResponse was not set before this call."));

    public Task<OptionChainResponse> GetEquityOptionChainAsync(string symbol, CancellationToken ct = default) =>
        throw new NotSupportedException("Not used by these tests.");

    public Task<HolidayMasterResponse> GetHolidayMasterAsync(CancellationToken ct = default) =>
        throw new NotSupportedException("Not used by these tests.");

    public Task<MarketStatusResponse> GetMarketStatusAsync(CancellationToken ct = default) =>
        throw new NotSupportedException("Not used by these tests.");
}
