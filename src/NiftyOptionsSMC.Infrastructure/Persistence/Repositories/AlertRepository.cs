using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class AlertRepository(SqliteConnectionFactory factory) : IAlertRepository
{
    public Task<long> InsertAsync(Alert alert, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO Alerts (Channel, Payload, SentAtUtc, AckStatus)
            VALUES (@Channel, @Payload, @SentAtUtc, @AckStatus);
            """);
        cmd.BindText("@Channel", alert.Channel.ToString());
        cmd.BindText("@Payload", alert.Payload);
        cmd.BindDateTime("@SentAtUtc", alert.SentAtUtc);
        cmd.BindText("@AckStatus", alert.AckStatus);
        return cmd.ExecuteInsertReturningRowId();
    }, ct);

    public Task<IReadOnlyList<Alert>> GetRecentAsync(int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT AlertId, Channel, Payload, SentAtUtc, AckStatus
            FROM Alerts ORDER BY SentAtUtc DESC LIMIT @Count;
            """);
        cmd.BindInt32("@Count", count);
        using var reader = cmd.ExecuteReader();

        var result = new List<Alert>();
        while (reader.Read())
        {
            result.Add(new Alert
            {
                AlertId = reader.GetInt64(0),
                Channel = Enum.Parse<AlertChannel>(reader.GetString(1)),
                Payload = reader.GetString(2),
                SentAtUtc = reader.GetDateTime(3),
                AckStatus = reader.GetString(4),
            });
        }

        return (IReadOnlyList<Alert>)result;
    }, ct);
}
