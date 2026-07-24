namespace NiftyOptionsSMC.Infrastructure.Persistence.Migrations;

/// <summary>
/// The entire schema as one idempotent script (every statement is <c>IF NOT EXISTS</c>) —
/// safe to run on every startup rather than needing a separate "has this migration already
/// run" bookkeeping table. This is the right amount of migration machinery for a
/// single-writer, single-file SQLite deployment; a multi-migration version-tracked history
/// would be over-engineering here.
///
/// Column types follow SQLite's type affinity rules (INTEGER/REAL/TEXT), not a rigid
/// ADO.NET type system — dates/times are stored as ISO-8601 TEXT (see
/// <see cref="Sqlite.SqliteCommand.BindDateTime"/>/<c>BindDateOnly</c>), which sorts
/// correctly as text and keeps the schema legible with any generic SQLite browser.
/// </summary>
public static class SchemaMigration
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS Symbols (
            SymbolId    INTEGER PRIMARY KEY AUTOINCREMENT,
            Code        TEXT NOT NULL UNIQUE,
            SymbolType  TEXT NOT NULL,
            IsActive    INTEGER NOT NULL DEFAULT 1
        );

        CREATE TABLE IF NOT EXISTS LotSizes (
            LotSizeId       INTEGER PRIMARY KEY AUTOINCREMENT,
            SymbolId        INTEGER NOT NULL REFERENCES Symbols(SymbolId),
            LotSizeValue    INTEGER NOT NULL,
            EffectiveFrom   TEXT NOT NULL,
            EffectiveTo     TEXT NULL,
            SourceCircular  TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_LotSizes_SymbolId_EffectiveFrom ON LotSizes(SymbolId, EffectiveFrom);

        CREATE TABLE IF NOT EXISTS ExpiryConventions (
            ExpiryConventionId INTEGER PRIMARY KEY AUTOINCREMENT,
            SymbolId           INTEGER NOT NULL REFERENCES Symbols(SymbolId),
            ContractType       TEXT NOT NULL,
            ExpiryWeekday      INTEGER NOT NULL,
            EffectiveFrom      TEXT NOT NULL,
            EffectiveTo        TEXT NULL,
            SourceCircular     TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_ExpiryConventions_SymbolId_ContractType ON ExpiryConventions(SymbolId, ContractType, EffectiveFrom);

        CREATE TABLE IF NOT EXISTS TradingHolidays (
            HolidayId    INTEGER PRIMARY KEY AUTOINCREMENT,
            HolidayDate  TEXT NOT NULL,
            Segment      TEXT NOT NULL,
            Description  TEXT NOT NULL,
            UNIQUE(HolidayDate, Segment)
        );

        CREATE TABLE IF NOT EXISTS OptionChainSnapshots (
            SnapshotId              INTEGER PRIMARY KEY AUTOINCREMENT,
            SymbolId                INTEGER NOT NULL REFERENCES Symbols(SymbolId),
            ExpiryDate              TEXT NOT NULL,
            CapturedAtUtc           TEXT NOT NULL,
            UnderlyingValue         REAL NOT NULL,
            NseReportedTimestamp    TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS IX_OptionChainSnapshots_Symbol_Expiry_Captured
            ON OptionChainSnapshots(SymbolId, ExpiryDate, CapturedAtUtc DESC);

        -- Serves GetRecentSnapshotsBySymbolAsync (WHERE SymbolId=? ORDER BY CapturedAtUtc DESC),
        -- which the Symbol+ExpiryDate+CapturedAtUtc index above does not serve well once
        -- ExpiryDate isn't part of the filter (e.g. querying across an expiry rollover for
        -- Volume Price Analysis's bar series, which cares about spot-price continuity, not
        -- which expiry happened to be nearest at each poll).
        CREATE INDEX IF NOT EXISTS IX_OptionChainSnapshots_Symbol_Captured
            ON OptionChainSnapshots(SymbolId, CapturedAtUtc DESC);

        CREATE TABLE IF NOT EXISTS OptionChainStrikeRows (
            StrikeRowId            INTEGER PRIMARY KEY AUTOINCREMENT,
            SnapshotId             INTEGER NOT NULL REFERENCES OptionChainSnapshots(SnapshotId),
            StrikePrice            REAL NOT NULL,
            OptionType             TEXT NOT NULL,
            OpenInterest           INTEGER NOT NULL,
            ChangeInOpenInterest   INTEGER NOT NULL,
            LastPrice              REAL NOT NULL,
            ImpliedVolatility      REAL NULL,
            TotalTradedVolume      INTEGER NOT NULL,
            BidPrice               REAL NULL,
            BidQty                 INTEGER NULL,
            AskPrice               REAL NULL,
            AskQty                 INTEGER NULL
        );
        CREATE INDEX IF NOT EXISTS IX_OptionChainStrikeRows_SnapshotId ON OptionChainStrikeRows(SnapshotId);

        CREATE TABLE IF NOT EXISTS ComputedGreeks (
            ComputedGreekId  INTEGER PRIMARY KEY AUTOINCREMENT,
            StrikeRowId      INTEGER NOT NULL REFERENCES OptionChainStrikeRows(StrikeRowId),
            Delta            REAL NOT NULL,
            Gamma            REAL NOT NULL,
            Theta            REAL NOT NULL,
            Vega             REAL NOT NULL,
            ModelVersion     TEXT NOT NULL,
            ComputedAtUtc    TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_ComputedGreeks_StrikeRowId ON ComputedGreeks(StrikeRowId);

        CREATE TABLE IF NOT EXISTS OiAnalyticsSnapshots (
            OiAnalyticsId          INTEGER PRIMARY KEY AUTOINCREMENT,
            SnapshotId             INTEGER NOT NULL REFERENCES OptionChainSnapshots(SnapshotId),
            Pcr                    REAL NOT NULL,
            MaxPainStrike          REAL NOT NULL,
            OiUpperBoundaryStrike  REAL NOT NULL,
            OiUpperBoundaryOi      INTEGER NOT NULL,
            OiLowerBoundaryStrike  REAL NOT NULL,
            OiLowerBoundaryOi      INTEGER NOT NULL,
            CallExits              INTEGER NOT NULL,
            PutExits               INTEGER NOT NULL,
            CallItm                INTEGER NOT NULL,
            PutItm                 INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_OiAnalyticsSnapshots_SnapshotId ON OiAnalyticsSnapshots(SnapshotId);

        CREATE TABLE IF NOT EXISTS SmcStructureEvents (
            SmcEventId     INTEGER PRIMARY KEY AUTOINCREMENT,
            SymbolId       INTEGER NOT NULL REFERENCES Symbols(SymbolId),
            Timeframe      TEXT NOT NULL,
            EventType      TEXT NOT NULL,
            Direction      TEXT NOT NULL,
            PriceLevel     REAL NOT NULL,
            DetectedAtUtc  TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_SmcStructureEvents_Symbol_Timeframe_Detected
            ON SmcStructureEvents(SymbolId, Timeframe, DetectedAtUtc DESC);

        CREATE TABLE IF NOT EXISTS ConfluenceSignals (
            ConfluenceId         INTEGER PRIMARY KEY AUTOINCREMENT,
            OiAnalyticsId        INTEGER NOT NULL REFERENCES OiAnalyticsSnapshots(OiAnalyticsId),
            SmcEventId           INTEGER NOT NULL REFERENCES SmcStructureEvents(SmcEventId),
            PriceToleranceUsed   REAL NOT NULL,
            StrengthScore        REAL NOT NULL,
            DetectedAtUtc        TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_ConfluenceSignals_DetectedAtUtc ON ConfluenceSignals(DetectedAtUtc DESC);

        CREATE TABLE IF NOT EXISTS SignalDefinitions (
            SignalDefinitionId  INTEGER PRIMARY KEY AUTOINCREMENT,
            Key                 TEXT NOT NULL UNIQUE,
            Value               TEXT NOT NULL,
            Description         TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS Alerts (
            AlertId     INTEGER PRIMARY KEY AUTOINCREMENT,
            Channel     TEXT NOT NULL,
            Payload     TEXT NOT NULL,
            SentAtUtc   TEXT NOT NULL,
            AckStatus   TEXT NOT NULL DEFAULT 'Sent'
        );
        CREATE INDEX IF NOT EXISTS IX_Alerts_SentAtUtc ON Alerts(SentAtUtc DESC);

        CREATE TABLE IF NOT EXISTS MarketBiasSnapshots (
            BiasSnapshotId  INTEGER PRIMARY KEY AUTOINCREMENT,
            SymbolId        INTEGER NOT NULL REFERENCES Symbols(SymbolId),
            SnapshotId      INTEGER NOT NULL,
            Direction       TEXT NOT NULL,
            Score           REAL NOT NULL,
            Confidence      REAL NOT NULL,
            Spot            REAL NOT NULL,
            FactorsJson     TEXT NOT NULL,
            CreatedAtUtc    TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_MarketBiasSnapshots_Symbol_Created ON MarketBiasSnapshots(SymbolId, CreatedAtUtc DESC);

        CREATE TABLE IF NOT EXISTS VpaSignals (
            VpaSignalId   INTEGER PRIMARY KEY AUTOINCREMENT,
            SymbolId      INTEGER NOT NULL REFERENCES Symbols(SymbolId),
            SignalType    TEXT NOT NULL,
            Direction     TEXT NULL,
            Rationale     TEXT NOT NULL,
            BarTimestamp  TEXT NOT NULL,
            OpenPrice     REAL NOT NULL,
            HighPrice     REAL NOT NULL,
            LowPrice      REAL NOT NULL,
            ClosePrice    REAL NOT NULL,
            Volume        INTEGER NOT NULL,
            DetectedAtUtc TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_VpaSignals_Symbol_Detected ON VpaSignals(SymbolId, DetectedAtUtc DESC);
        """;

    /// <summary>Runs the migration script against an already-open connection, then applies any
    /// column-level evolutions (see <see cref="SchemaEvolution"/>) and table-rebuild migrations
    /// (see <see cref="MarketBiasSnapshotsMigration"/>) needed by databases created under an
    /// earlier version of this schema.</summary>
    public static void Apply(Sqlite.SqliteConnection connection)
    {
        connection.ExecuteNonQuery(Sql);

        // Added after the initial release of this schema — a fresh database already has this
        // column from the CREATE TABLE above (the ALTER becomes a safe no-op via
        // SchemaEvolution's existence check); an existing deployment's database gets it added
        // in place, with a default that keeps NOT NULL satisfiable for pre-existing rows.
        SchemaEvolution.EnsureColumnExists(connection, "OptionChainSnapshots", "NseReportedTimestamp", "TEXT NOT NULL DEFAULT ''");

        // Relaxes MarketBiasSnapshots' FK to OptionChainSnapshots and denormalizes Spot onto
        // it — see MarketBiasSnapshotsMigration's own remarks for why. Must run after the
        // statements above: it reads from OptionChainSnapshots to backfill Spot, so that table
        // needs to already exist (it does, from the CREATE TABLE script) with real data intact.
        MarketBiasSnapshotsMigration.ApplyIfNeeded(connection);
    }
}
