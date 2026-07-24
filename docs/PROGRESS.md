# Progress vs. §15 build order

Status as of this session. §15 direct-instructions build order, in order:

- [x] **1. NSE HTTP client** (§3) — `src/NiftyOptionsSMC.Infrastructure/Nse/`
  - Session priming + cookie jar, realistic browser headers, Brotli decoding (native, zero NuGet)
  - `ResiliencePipeline`: retry w/ full-jitter exponential backoff + 3-state circuit breaker
  - `SlidingWindowRateLimiter`: exchange-side hard-throttle safety net (§3.5)
  - All four endpoints implemented: option-chain-indices, option-chain-equities, holiday-master, marketStatus
  - JSON mapping isolated in `NseOptionChainMapper`, independently tested against saved fixtures
  - **Live-smoke-tested this session** (see below) — every failure-handling path (session
    priming, 403 detection, retry/backoff, circuit breaker, per-symbol fault isolation) was
    exercised against real HTTP 403 responses from this sandbox's egress proxy (which blocks
    nseindia.com) and behaved exactly as designed: no crash, clean per-cycle error logging,
    next tick retried normally. A live *successful* fetch still can't be verified from this
    sandbox — that needs the real deployment environment (see `docs/BUILD-NOTES.md`).

- [x] **2. Persistence schema** (§6) — `src/NiftyOptionsSMC.Infrastructure/Persistence/`
  - `Sqlite/`: a hand-written P/Invoke wrapper over `libsqlite3.so.0`
    (`NativeMethods`/`SqliteConnection`/`SqliteCommand`/`SqliteDataReader`) — WAL mode +
    `busy_timeout` + `foreign_keys=ON` set on every connection open. Connections are opened
    per-operation (cheap for a local file; sidesteps every question about the native
    library's threading mode).
  - `Migrations/SchemaMigration.cs`: one idempotent DDL script (every statement
    `IF NOT EXISTS`) covering every §6 table plus `MarketBiasSnapshots` (new — persists the
    DecisionSupport composite reading so the dashboard has real history to read).
  - Eight repository implementations (`ReferenceDataRepository`, `OptionChainRepository`,
    `GreeksRepository`, `OiAnalyticsRepository`, `SmcRepository`, `AlertRepository`,
    `MarketBiasRepository`, `SignalDefinitionProvider`), all against the `Application`-layer
    interfaces defined earlier — nothing outside `Infrastructure.Persistence` knows these are
    backed by raw SQLite rather than EF Core.
  - `SqlitePersistenceHealthCheck` wired into `/health/ready`.
  - **31 new tests**: migration idempotency, full CRUD round-trips for every repository
    (including foreign-key enforcement — one test's first draft actually violated a FK and
    the guard correctly rejected it), and `MarketBiasConfigFactory`'s seed/load round-trip
    against `SignalDefinitions`.

- [x] **3. OI analytics engine (§7) + its test suite (§12 priority 1)** —
  `src/NiftyOptionsSMC.Application/OiAnalytics/`. All six sub-formulas implemented and
  covered by hand-verified fixtures:
  - §7.1 PCR, §7.2 Max Pain, §7.3 OI boundary/writer-exit signals (incl. the CallItm/PutItm
    asymmetric far-strike offsets, preserved as literally specified), §7.4 build-up matrix,
    §7.5 edge ranking, §7.6 Black-Scholes-Merton pricing/Greeks + Newton-Raphson/bisection IV
    solver (delta/gamma/theta/vega computed in-house, since NSE reports none of them).
  - Every calculator validates its `StrikeOiRow` inputs (positive strike, non-negative
    OI/price levels) before doing any arithmetic.
  - **Now wired into the live pipeline** (`OiAnalyticsPollingWorker`) rather than only
    reachable via the standalone `OptionChainBiasAnalyzer` — see below.

- [x] **Decision-support layer** (not a numbered §15 phase; sits on top of step 3) —
  `src/NiftyOptionsSMC.Application/DecisionSupport/`:
  - `MarketBiasCalculator`: combines PCR, Max Pain proximity, OI boundary skew, writer-exit
    behavior, the build-up aggregate, and the ITM continuation flags into one config-driven,
    tanh-normalized composite score in [-1, 1], with a per-factor rationale string. Every
    weight/sensitivity is a named field, and the two most-debated heuristics (PCR-direction
    convention, Max Pain "magnet") can be zero-weighted out.
  - `MarketBiasConfigFactory`: closes the loop with `SignalDefinitions` — seeds documented
    defaults on first run, loads back whatever an operator has since edited, without a
    rebuild. This is the one piece of "optimize for informed decisions" that most directly
    matters for a production deployment: the weights are live-tunable data, not code.
  - `OptionChainBiasAnalyzer`: the standalone (no-persistence-required) pipeline — raw
    `OptionChainResponse` → §7 primitives → `MarketBiasCalculator` — used by the
    `/api/diagnostics/bias/{symbol}` endpoint.
  - **The build-up factor is now populated with real data**, not always empty. See the
    Worker entry below — this only became possible once persistence (step 2) landed.

- [x] **7. Alerts** (§9) — `src/NiftyOptionsSMC.Infrastructure/Alerting/`
  - `AlertsHub` + `SignalRAlertChannel`: a real SignalR endpoint (`/hubs/alerts`) any external
    client can connect to; always on, no config needed.
  - `TelegramWebhookAlertChannel`: calls Telegram's actual `sendMessage` Bot API (not a
    generic webhook — Telegram's real API isn't one). Silently inert until a bot
    token/chat id are configured (`Alerting:Telegram` in `appsettings.json`) — a fund that
    doesn't use Telegram never has to touch this class.
  - `AlertDispatcher`: fires only on a non-Neutral bias reading above a configurable
    confidence threshold (`Alerting:Thresholds:MinConfidenceToAlert`, default 0.5) — every
    poll cycle firing an alert would be noise, not signal. Every channel is independently
    try/caught (one channel failing never blocks another) and every send attempt, success or
    failure, is persisted via `AlertRepository` for an audit trail.
  - **Not implemented**: a `DesktopToast` channel — there's no desktop app target in this
    topology to toast to, so the enum value exists but nothing implements it. Not a gap;
    just not applicable to a server deployment.
  - 4 new tests covering the notability threshold, per-channel failure isolation, and the
    persisted audit trail.

- [x] **6. Dashboard** (§10) — `src/NiftyOptionsSMC.Web/Components/Pages/Dashboard.razor`
  - Reads live from the repositories above (latest bias reading, OI analytics, spot/expiry)
    for every active symbol, with a "why?" disclosure showing every bias factor's
    contribution and rationale — the explainability `MarketBiasCalculator` was built for is
    now actually visible to a human, not just present in the API response.
  - Refreshes automatically via `IDashboardUpdateNotifier`, a plain in-process C# event the
    Worker raises after each successful poll cycle — deliberately *not* a second SignalR
    connection from within the same server process (a Blazor Server component is already
    server-side code on a live circuit; a separate client connection back to its own
    process's hub would be redundant). The genuinely-external-facing SignalR hub
    (`AlertsHub`, above) is a different, intentionally separate thing.
  - Shows the last 20 dispatched alerts (channel, status, payload).
  - Handles the empty-data state honestly ("no data yet — waiting for the first poll cycle")
    rather than crashing — confirmed by smoke test, since this sandbox can't produce real
    poll data (see below).

- [x] **Production hardening / "final production ready" pass**:
  - `ResiliencePipeline`: config validation at construction, `Random.Shared` for jitter,
    public `CircuitBreakerState` for health reporting.
  - `NseClientOptions`/`SqlitePersistenceOptions`/`ResilienceOptions`/`AlertThresholds`/
    `OiAnalyticsPollingWorkerOptions`: every options type validates itself and is checked at
    DI-registration time — a bad `appsettings.json` value fails the app at startup, not
    mid-poll.
  - `OiAnalyticsPollingWorker`: one independent polling loop per symbol (staggered start),
    each wrapped so a bad cycle (NSE error, a malformed strike, anything) is logged and
    retried next tick — never takes down its own loop or any other symbol's.
  - **The Web host is fully wired**: NSE + SQLite + alerting + the polling worker + a custom
    JSON-lines file logger (this build's Serilog-file-sink replacement, plugging into the
    same `ILogger<T>` Serilog itself would use) all registered in `Program.cs`, config-bound
    from `appsettings.json`. `/health/live` and `/health/ready` (NSE circuit + SQLite
    reachability) both wired and smoke-tested.
  - **Full-stack smoke test performed this session**: started the real host, hit
    `/health/live` (200), `/health/ready` (200), `/` (200), `/dashboard` (200), confirmed the
    SQLite file was created with the schema + seeded `SignalDefinitions` + registered
    symbols, and watched the polling worker correctly detect, log, and recover from real
    HTTP 403 responses (this sandbox's only reachable "NSE" response, since nseindia.com
    isn't on the egress allowlist) without the host or dashboard crashing.

- [ ] **4. SMC/ICT structure engine** (§8) — not started. Domain entities
  (`SmcStructureEvent`) and the repository interface (`ISmcRepository`, with a working
  implementation) exist; the actual detection logic (BOS/CHoCH/order blocks/FVGs/liquidity
  sweeps/AMD phases) does not.

- [ ] **5. Confluence layer** (§8) — not started. `ConfluenceSignal` entity and
  `ISmcRepository.InsertConfluenceSignalAsync` exist and work; the actual price-tolerance
  matching logic between OI analytics levels and SMC structure levels does not exist yet —
  it depends on step 4 landing first.

- [ ] **8. Deferred AI phase** — correctly not started; every earlier phase must land first
  per the spec's own sequencing.

- [x] **Volume Price Analysis — new this session** (`Application/VolumePriceAnalysis/`,
  per Anna Coulling's *A Complete Guide to Volume Price Analysis* / Wyckoff / Tom Williams'
  VSA terminology):
  - `PriceVolumeBar`/`VpaThresholds`/`BarClassifier`: the primitives — spread, volume, and
    close-position classification against a rolling lookback, every multiple
    config-driven rather than hardcoded (same anti-hardcoding rule as everywhere else).
  - `VolumePriceAnalyzer`: the pattern engine — No Demand, No Supply, Stopping Volume,
    Buying/Selling Climax, Upthrust, Spring, Effort-vs-Result divergence, Test. 15 hand-built
    fixtures, one per pattern (plus edge cases), all matching the implementation on the first
    run — each fixture was constructed directly from the pattern's textbook definition
    (e.g. "narrow-spread up bar on low volume" for No Demand), not reverse-engineered from
    the code.
  - `BarAggregator`: builds synthetic OHLCV bars from the polling snapshots already being
    persisted — **an honest, load-bearing limitation, not a detail**: there's no true
    intra-interval high/low (only two point-in-time spot readings per bar), and "volume" is
    the poll-to-poll delta in total *option* turnover across the chain, not the underlying
    index's own volume (an index has none). Documented prominently in the README, not buried.
  - Wired into `MarketBiasCalculator` as a seventh, independently zero-able factor
    (`VpaWeight`), and into the live Worker pipeline: bars are built from
    `GetRecentSnapshotsBySymbolAsync` (a new symbol-only query, deliberately not filtered by
    expiry, so the bar series stays continuous across an expiry rollover), classified, and
    non-`None` signals are persisted to a new `VpaSignals` table and shown on the dashboard.
  - A VPA failure (an edge case in bar construction, say) is caught independently and never
    takes down the rest of the poll cycle — OI analytics/bias/alerting have already
    succeeded by the point VPA runs and stay usable even if VPA itself throws.
  - 33 new tests across classification boundaries, every named pattern, bar aggregation
    (including the cumulative-volume-reset floor-at-zero edge case), the new repository, and
    the `MarketBiasCalculator` factor-isolation checks.
  - **Optimization while touching this area**: the new `GetRecentSnapshotsBySymbolAsync`
    query (symbol-only, not symbol+expiry) wasn't well served by the existing
    `(SymbolId, ExpiryDate, CapturedAtUtc)` index, so a dedicated
    `(SymbolId, CapturedAtUtc DESC)` index was added alongside it rather than left to scan.

- [x] **Second hardening pass — this session** (same ask, pushed further rather than repeated):
  - **Alert cooldown/hysteresis**: `AlertThresholds.CooldownPeriod` (default 15 min) — without
    this, a bias that stayed Bullish for an hour would have fired a near-identical alert
    every single 60-second poll cycle. Direction *changes* always bypass the cooldown; only
    repeat same-direction alerts are suppressed. Tracked per-symbol in-memory via
    `TimeProvider`-injected, deterministically-testable logic (4 new tests).
  - **`BiasTrendAnalyzer`** (`Application/DecisionSupport/`): a genuinely new decision-quality
    signal made possible by persistence — classifies each reading as Strengthening/
    Weakening/Reversing/Steady against its own recent history, not just a snapshot in
    isolation. Wired into the Worker's log line, the alert payload's facts, and the
    dashboard (a badge + rationale next to the bias card). 7 new tests.
  - **`DatabaseBackupService`**: periodic `VACUUM INTO` backups (default every 24h, retains
    last 7) — safe to run alongside the Worker's writes since `VACUUM INTO` only needs a read
    lock and writes to a new file, unlike an in-place `VACUUM`. 4 new tests, including a real
    `VACUUM INTO` exercised against a real temp database.
  - **Full-stack smoke-tested again** after all of the above: health checks, dashboard, and
    the worker's 403-handling path all still green; the `data/backups` directory now created
    correctly at startup.

- [x] **Third hardening pass — this session** (same ask again; audited for real gaps rather
  than repeating prior work, and found several):
  - **Stale/replayed NSE response detection** — a genuine, previously-unnoticed correctness
    gap: NSE's own `records.timestamp` field was fetched but never used. Two consecutive
    polls returning byte-identical data (routine outside market hours) were being treated as
    a fresh data point, which would have corrupted VPA's volume-delta calculation (a delta of
    0 from "no new data" looks identical to a delta of 0 from "genuinely quiet trading," but
    means something different) and could have produced false No Demand/No Supply signals from
    replayed data, not real market behavior. Fixed by persisting NSE's own timestamp
    (`OptionChainSnapshots.NseReportedTimestamp`) and skipping the entire rest of a poll cycle
    when it matches the previous one. Required genuine schema evolution — SQLite's
    `ALTER TABLE ADD COLUMN` has no `IF NOT EXISTS` form, so a small, reusable
    `SchemaEvolution.EnsureColumnExists` helper (checks `PRAGMA table_info` first) was built
    so this and future column additions are safe against both a fresh database and an
    existing deployed one. Verified with a genuine integration test — `PollOnceAsync` was made
    `internal` + `InternalsVisibleTo`'d to the test project specifically so this could be
    tested against real `TempSqliteDatabase`-backed repositories and a fake `INseClient`,
    not just asserted to work. 10 new tests (5 schema-evolution + 5 worker-integration).
  - **Signal accuracy tracker** (`SignalAccuracyCalculator`) — the main "informed decisions"
    addition this round: retrospectively evaluates this platform's own historical bias calls
    against what the underlying actually did afterward, and shows the resulting hit rate on
    the dashboard *with* its sample size and an explicit reliability caveat (a rate from a
    handful of observations is flagged as such, not presented as a bare, falsely-authoritative
    percentage). A new `IMarketBiasRepository.GetRecentWithSpotAsync` join query supplies the
    (timestamp, direction, spot) history in one query rather than N+1 lookups. 13 new tests
    (11 calculator + 1 repository join + factor-isolation coverage), including hand-verified
    hit/miss arithmetic and the "trailing readings with no future yet" exclusion (not scored
    as misses).
  - **Diagnostics endpoint secured** — this was previously just a code comment
    ("put it behind whatever auth this deployment uses"), which is exactly the kind of gap
    that doesn't count as done. Now: a constant-time-compared API key gate
    (`Diagnostics:ApiKey`) that leaves the endpoint returning 503 (unreachable) rather than
    open when unconfigured, plus a 10-req/min rate limit (ASP.NET Core's in-box limiter, zero
    NuGet) independent of NSE's own throttling, plus basic input hygiene on the caller-supplied
    symbol before it becomes an outbound NSE call. **Smoke-tested against a real running
    host**: confirmed 401 with no/wrong key, 400 on a malformed symbol, 429 once the rate
    limit's window filled, and a correctly-authenticated request passing all the way through
    to the (sandboxed) NSE call. 6 new tests for the constant-time comparer itself.
  - **Dockerfile + .dockerignore added** — multi-stage build (SDK → aspnet runtime), the
    runtime stage explicitly installs `libsqlite3-0` (the one native dependency this build's
    zero-NuGet SQLite layer needs, and *not* guaranteed present on the base image — exactly
    the kind of thing that builds fine and fails at container startup if assumed rather than
    verified), runs as a non-root user, and the build stage runs the full test suite as a
    build-time gate. **Honestly caveated as unverified**: this sandbox has no Docker daemon,
    so the Dockerfile itself was never actually built. What *was* verified directly: the exact
    `dotnet publish` command the build stage runs, and running the resulting published
    binary standalone (`dotnet NiftyOptionsSMC.Web.dll`), which started cleanly and answered
    `/health/live` — the two things most likely to silently break, confirmed working.
  - **Secrets handling documented** — a new README section on environment-variable/
    `dotnet user-secrets` config, since `Alerting:Telegram:BotToken` and `Diagnostics:ApiKey`
    are real secrets that should never be committed to `appsettings.json`.
  - **Full-stack smoke-tested again**, including the new security layer specifically (see
    above) — not just the usual health/dashboard/worker-resilience check repeated.

- [x] **Fourth pass — this session**. This exact request had now been made four times
  running. Rather than pad with marginal changes, this pass specifically audited earlier
  *claims* against what the code actually does, and found two real gaps:
  - **Bias config was not actually live** — `SignalDefinitions` was documented (in this
    project's own README, two sessions ago) as "editable... without a rebuild," but
    `resolvedBiasConfig` was read once at process startup and frozen into a singleton for the
    Worker's entire lifetime. Editing a weight mid-run had zero effect until a full restart,
    which quietly broke the entire point of storing these as live, operator-tunable data.
    Fixed: the Worker now re-reads `SignalDefinitions` at the top of every poll cycle (a local
    SQLite read, cheap enough to not need its own throttling), with a safe fallback to the
    last-known config if the refresh itself fails for any reason. Verified with a real
    integration test — `PollOnceAsync` edits `SignalDefinitions` *between* two poll cycles via
    the exact same mechanism an operator would use, and asserts the second cycle's score
    reflects the change. (This test caught its own first-draft bug: an initial version used
    hand-typed `SignalDefinitions` key strings that didn't match `MarketBiasConfigFactory`'s
    actual constants, which would have made the test pass for the wrong reason — fixed to use
    the real `*Key` constants instead, so it can't silently drift out of sync with a future
    rename.)
  - **No data retention policy — genuinely addressed, not just documented as a gap.**
    Unbounded raw-table growth (a poll every ~60s across multiple symbols, forever) is a real,
    classic production database problem. Implementing it properly required first fixing a
    real design tension: `MarketBiasSnapshots` (meant to be kept forever — it's the
    lightweight summary history the trend/accuracy features read) had a hard
    `FOREIGN KEY REFERENCES OptionChainSnapshots(SnapshotId)`, which — under this codebase's
    `PRAGMA foreign_keys=ON` — makes every referenced raw snapshot permanently un-prunable.
    Since a bias reading is computed on *every* poll cycle, that FK would have made retention
    a no-op for exactly the rows that matter. Fixed in two parts: (1) denormalized the
    snapshot's own spot price onto `MarketBiasSnapshots.Spot` (so trend/accuracy queries never
    need the raw table at all — `GetRecentWithSpotAsync` went from a JOIN to a plain SELECT),
    and (2) a genuine SQLite table-rebuild migration (`MarketBiasSnapshotsMigration`) that
    relaxes the FK for real, existing, already-deployed databases — following SQLite's own
    documented safe procedure (`PRAGMA foreign_keys=OFF` *before* the transaction, since
    that pragma is a documented no-op if toggled inside one; rebuild; `PRAGMA foreign_key_check`
    before committing; restore `foreign_keys=ON` unconditionally via `finally`, even on the
    exception path). `DataRetentionService` itself defaults to **disabled** — unlike backups,
    deleting historical data is a one-way door, and a research use of old option-chain data
    months from now is exactly what a silently-enabled-by-default policy would foreclose; an
    operator turns it on deliberately. 7 new tests for the migration specifically (including
    building a real old-shape database by hand — FK and all — and proving the migration
    preserves every row, correctly backfills Spot, and the FK is genuinely gone afterward, not
    just assumed) plus 4 for the retention service itself (including the one that actually
    matters: `MarketBiasSnapshots`/`VpaSignals`/`Alerts` all survive pruning of their old
    parent snapshot, while the raw snapshot itself is confirmed actually gone).
  - Full-stack smoke-tested again afterward — clean startup, migration ran silently (correctly
    detected as unnecessary on a fresh database), no regressions in the NSE resilience path.

## Solution-wide status

- `dotnet build NiftyOptionsSMC.sln` → **0 errors, 0 warnings** (`TreatWarningsAsErrors` on).
- `dotnet run --project tests/NiftyOptionsSMC.Tests` → **192/192 passing**.
- Full host smoke-tested this session, including the new API-key/rate-limiting layer against
  a real running instance (401/400/429 all confirmed, not just asserted).
- `dotnet publish` (the Dockerfile's build command) and the resulting published binary both
  verified directly; the Dockerfile itself is unverified (no Docker daemon in this sandbox).
- Zero NuGet packages anywhere in the solution (see `docs/BUILD-NOTES.md`).

## What's genuinely production-ready vs. what still needs the real environment

**Ready:** persistence (schema, migrations, repositories, FK integrity, WAL mode, safe schema
evolution for existing databases), the OI analytics + VPA + decision-support pipeline end to
end (including stale-data detection), alerting (dispatch logic, cooldown, audit trail,
per-channel fault isolation), the dashboard (including the accuracy track record), health
checks, config validation, structured logging, and now basic security (auth + rate limiting)
on the one caller-facing endpoint that triggers outbound calls. All independently tested (182
tests) and smoke-tested together as a running host, including the security layer specifically.

**Still needs the real deployment environment, not more work here:** a live-data run against
actual nseindia.com (every failure-handling path was verified against real 403s, but a real
200 with real option-chain JSON has not been seen by this exact client code yet), a live
Telegram send if that channel gets configured, and an actual Docker build (this sandbox has
no daemon — `dotnet publish` and the published binary were verified directly instead). Do all
three early in whatever environment picks this up next.

**Still open from the original spec, not part of this session's ask:** the SMC/ICT engine and
confluence layer (§8, §15 phases 4–5) and stock-level (equity) option chains — the Worker is
index-only (NIFTY/BANKNIFTY) by design for this phase.
