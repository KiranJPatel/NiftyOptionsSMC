namespace NiftyOptionsSMC.Infrastructure.Persistence;

/// <summary>Tunables for the SQLite persistence layer.</summary>
public sealed record SqlitePersistenceOptions
{
    /// <summary>
    /// Path to the database file, relative to the working directory unless absolute. The
    /// containing directory is created automatically if it doesn't exist.
    /// </summary>
    public string DatabasePath { get; init; } = "data/niftyoptionssmc.db";

    public int BusyTimeoutMs { get; init; } = 5000;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(DatabasePath))
            throw new ArgumentException("DatabasePath cannot be empty.", nameof(DatabasePath));
        if (BusyTimeoutMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(BusyTimeoutMs), BusyTimeoutMs, "BusyTimeoutMs must be positive.");
    }
}

/// <summary>
/// Opens a fresh <see cref="Sqlite.SqliteConnection"/> per call rather than sharing one
/// connection across threads. SQLite connections are cheap to open/close (this is a local
/// file, not a network round trip), and WAL mode (set on every open — see
/// <see cref="Sqlite.SqliteConnection.Open"/>) keeps concurrent reads fast even while the
/// Worker is mid-write — so this sidesteps every question about the native library's
/// threading mode entirely rather than needing to reason about it.
/// </summary>
public sealed class SqliteConnectionFactory
{
    private readonly SqlitePersistenceOptions _options;

    public SqliteConnectionFactory(SqlitePersistenceOptions options)
    {
        options.Validate();
        _options = options;

        string? directory = Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
    }

    public Sqlite.SqliteConnection Open() => Sqlite.SqliteConnection.Open(_options.DatabasePath, _options.BusyTimeoutMs);
}
