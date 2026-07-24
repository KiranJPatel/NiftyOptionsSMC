using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Infrastructure.Persistence.Migrations;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

namespace NiftyOptionsSMC.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the SQLite persistence layer (§6), applies the schema migration
    /// immediately, and starts the periodic backup service (see
    /// <see cref="DatabaseBackupService"/>). The migration script is fully idempotent (every
    /// statement is <c>IF NOT EXISTS</c>), so running it eagerly here means a bad database
    /// file/permission problem fails the app at startup instead of on the Worker's first
    /// write, and every repository can assume the schema already exists the moment it's asked
    /// to do anything.
    /// </summary>
    public static IServiceCollection AddSqlitePersistence(
        this IServiceCollection services,
        Action<SqlitePersistenceOptions>? configure = null,
        Action<DatabaseBackupOptions>? configureBackup = null,
        Action<DataRetentionOptions>? configureRetention = null)
    {
        var options = new SqlitePersistenceOptions();
        configure?.Invoke(options);
        options.Validate();

        var backupOptions = new DatabaseBackupOptions();
        configureBackup?.Invoke(backupOptions);

        var retentionOptions = new DataRetentionOptions();
        configureRetention?.Invoke(retentionOptions);

        var factory = new SqliteConnectionFactory(options);
        using (var connection = factory.Open())
            SchemaMigration.Apply(connection);

        services.AddSingleton(options);
        services.AddSingleton(factory);
        services.AddSingleton(backupOptions);
        services.AddHostedService<DatabaseBackupService>();
        services.AddSingleton(retentionOptions);
        services.AddHostedService<DataRetentionService>();

        services.AddSingleton<IReferenceDataRepository, ReferenceDataRepository>();
        services.AddSingleton<IOptionChainRepository, OptionChainRepository>();
        services.AddSingleton<IGreeksRepository, GreeksRepository>();
        services.AddSingleton<IOiAnalyticsRepository, OiAnalyticsRepository>();
        services.AddSingleton<ISmcRepository, SmcRepository>();
        services.AddSingleton<IAlertRepository, AlertRepository>();
        services.AddSingleton<IMarketBiasRepository, MarketBiasRepository>();
        services.AddSingleton<IVpaSignalRepository, VpaSignalRepository>();
        services.AddSingleton<ISignalDefinitionProvider, SignalDefinitionProvider>();

        services.AddHealthChecks()
            .AddCheck<SqlitePersistenceHealthCheck>("sqlite", tags: ["sqlite", "persistence"]);

        return services;
    }
}
