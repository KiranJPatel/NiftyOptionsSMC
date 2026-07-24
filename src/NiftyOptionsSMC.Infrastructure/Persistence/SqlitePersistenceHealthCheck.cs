using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace NiftyOptionsSMC.Infrastructure.Persistence;

/// <summary>Verifies the database file can actually be opened and a trivial query executed — catches
/// a locked file, a corrupted database, or a permissions problem at the readiness level rather than
/// letting it surface as a confusing 500 on the first real request.</summary>
public sealed class SqlitePersistenceHealthCheck(SqliteConnectionFactory factory) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var conn = factory.Open();
            using var cmd = conn.CreateCommand("SELECT 1;");
            using var reader = cmd.ExecuteReader();
            reader.Read();
            return Task.FromResult(HealthCheckResult.Healthy("SQLite database is reachable."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("SQLite database is not reachable.", ex));
        }
    }
}
