using Microsoft.Extensions.DependencyInjection;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Infrastructure.Nse;

namespace NiftyOptionsSMC.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Registers the NSE HTTP integration (§3) plus its health check. Singleton lifetimes are
    /// deliberate: the session manager owns a single long-lived cookie jar (§3.3), and the
    /// rate limiter/circuit breaker inside <see cref="NseClient"/> need shared state across
    /// every call, not a fresh instance per request.
    ///
    /// Options are validated immediately (fail-fast) so a bad setting surfaces at startup
    /// rather than on the first poll cycle.
    /// </summary>
    public static IServiceCollection AddNseInfrastructure(this IServiceCollection services, Action<NseClientOptions>? configure = null)
    {
        var options = new NseClientOptions();
        configure?.Invoke(options);
        options.Validate();

        services.AddSingleton(options);
        services.AddSingleton<NseSessionManager>();
        services.AddSingleton<NseClient>();
        services.AddSingleton<INseClient>(sp => sp.GetRequiredService<NseClient>());

        services.AddHealthChecks()
            .AddCheck<NseClientHealthCheck>("nse", tags: ["nse", "external-dependency"]);

        return services;
    }
}
