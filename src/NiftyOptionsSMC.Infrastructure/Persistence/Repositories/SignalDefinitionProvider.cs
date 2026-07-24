using System.Globalization;
using NiftyOptionsSMC.Application.Abstractions;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class SignalDefinitionProvider(SqliteConnectionFactory factory) : ISignalDefinitionProvider
{
    public async Task<string> GetValueAsync(string key, CancellationToken ct = default) =>
        await TryGetValueAsync(key, ct).ConfigureAwait(false)
        ?? throw new KeyNotFoundException($"SignalDefinitions key '{key}' was not found.");

    public async Task<double> GetDoubleAsync(string key, CancellationToken ct = default)
    {
        string raw = await GetValueAsync(key, ct).ConfigureAwait(false);
        return double.Parse(raw, CultureInfo.InvariantCulture);
    }

    public async Task<int> GetIntAsync(string key, CancellationToken ct = default)
    {
        string raw = await GetValueAsync(key, ct).ConfigureAwait(false);
        return int.Parse(raw, CultureInfo.InvariantCulture);
    }

    public Task<string?> TryGetValueAsync(string key, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("SELECT Value FROM SignalDefinitions WHERE Key = @Key;");
        cmd.BindText("@Key", key);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? reader.GetString(0) : null;
    }, ct);

    public async Task<double?> TryGetDoubleAsync(string key, CancellationToken ct = default)
    {
        string? raw = await TryGetValueAsync(key, ct).ConfigureAwait(false);
        return raw is null ? null : double.Parse(raw, CultureInfo.InvariantCulture);
    }

    public async Task<int?> TryGetIntAsync(string key, CancellationToken ct = default)
    {
        string? raw = await TryGetValueAsync(key, ct).ConfigureAwait(false);
        return raw is null ? null : int.Parse(raw, CultureInfo.InvariantCulture);
    }

    public Task SetAsync(string key, string value, string? description = null, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO SignalDefinitions (Key, Value, Description) VALUES (@Key, @Value, @Description)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value,
                Description = COALESCE(excluded.Description, SignalDefinitions.Description);
            """);
        cmd.BindText("@Key", key);
        cmd.BindText("@Value", value);
        cmd.BindText("@Description", description);
        cmd.ExecuteNonQuery();
    }, ct);
}
