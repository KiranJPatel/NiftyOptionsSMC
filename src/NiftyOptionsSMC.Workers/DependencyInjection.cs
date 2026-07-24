using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NiftyOptionsSMC.Application.DecisionSupport;

namespace NiftyOptionsSMC.Workers;

public static class WorkersServiceCollectionExtensions
{
    /// <summary>
    /// Registers the live OI-analytics polling worker (§15 phase 1 → 3 pipeline).
    /// </summary>
    /// <param name="configure">
    /// Binds the simple scalar options (symbols, poll interval, etc.) — works fine against
    /// <see cref="OiAnalyticsPollingWorkerOptions"/>'s init-only properties because
    /// <c>IConfiguration.Bind</c> sets them via reflection, which bypasses the C#-level
    /// init-only restriction. Do NOT try to override <see cref="OiAnalyticsPollingWorkerOptions.BiasConfig"/>
    /// with a `with` expression inside this callback — reassigning the callback's own local
    /// parameter reference doesn't change the object this method goes on to register. Use
    /// <paramref name="biasConfig"/> instead.
    /// </param>
    /// <param name="biasConfig">
    /// The resolved bias config (typically from <see cref="MarketBiasConfigFactory.FromSignalDefinitionsAsync"/>,
    /// since that's an async DB read that can't happen inside a synchronous <paramref name="configure"/>
    /// callback). When supplied, replaces whatever <paramref name="configure"/> set for BiasConfig.
    /// </param>
    public static IServiceCollection AddOiAnalyticsPolling(
        this IServiceCollection services,
        Action<OiAnalyticsPollingWorkerOptions>? configure = null,
        MarketBiasConfig? biasConfig = null)
    {
        var options = new OiAnalyticsPollingWorkerOptions();
        configure?.Invoke(options);

        if (biasConfig is not null)
            options = options with { BiasConfig = biasConfig };

        options.Validate();

        services.AddSingleton(options);
        services.AddHostedService<OiAnalyticsPollingWorker>();

        return services;
    }
}
