using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class GreeksRepository(SqliteConnectionFactory factory) : IGreeksRepository
{
    public Task InsertManyAsync(IReadOnlyList<ComputedGreek> greeks, CancellationToken ct = default) => Task.Run(() =>
    {
        if (greeks.Count == 0)
            return;

        using var conn = factory.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand("""
            INSERT INTO ComputedGreeks (StrikeRowId, Delta, Gamma, Theta, Vega, ModelVersion, ComputedAtUtc)
            VALUES (@StrikeRowId, @Delta, @Gamma, @Theta, @Vega, @ModelVersion, @ComputedAtUtc);
            """);

        foreach (var greek in greeks)
        {
            cmd.BindInt64("@StrikeRowId", greek.StrikeRowId);
            cmd.BindDouble("@Delta", greek.Delta);
            cmd.BindDouble("@Gamma", greek.Gamma);
            cmd.BindDouble("@Theta", greek.Theta);
            cmd.BindDouble("@Vega", greek.Vega);
            cmd.BindText("@ModelVersion", greek.ModelVersion);
            cmd.BindDateTime("@ComputedAtUtc", greek.ComputedAtUtc);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }, ct);

    public Task<IReadOnlyList<ComputedGreek>> GetForSnapshotAsync(long snapshotId, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT g.ComputedGreekId, g.StrikeRowId, g.Delta, g.Gamma, g.Theta, g.Vega, g.ModelVersion, g.ComputedAtUtc
            FROM ComputedGreeks g
            JOIN OptionChainStrikeRows r ON r.StrikeRowId = g.StrikeRowId
            WHERE r.SnapshotId = @SnapshotId;
            """);
        cmd.BindInt64("@SnapshotId", snapshotId);
        using var reader = cmd.ExecuteReader();

        var result = new List<ComputedGreek>();
        while (reader.Read())
        {
            result.Add(new ComputedGreek
            {
                ComputedGreekId = reader.GetInt64(0),
                StrikeRowId = reader.GetInt64(1),
                Delta = reader.GetDouble(2),
                Gamma = reader.GetDouble(3),
                Theta = reader.GetDouble(4),
                Vega = reader.GetDouble(5),
                ModelVersion = reader.GetString(6),
                ComputedAtUtc = reader.GetDateTime(7),
            });
        }

        return (IReadOnlyList<ComputedGreek>)result;
    }, ct);
}
