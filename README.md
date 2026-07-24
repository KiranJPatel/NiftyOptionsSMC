# NiftyOptionsSMC

NIFTY/BANKNIFTY option-chain analytics: OI analytics (PCR, Max Pain, writer-exit signals),
Black-Scholes-Merton Greeks, Volume Price Analysis (Coulling/Wyckoff), a signal accuracy
track record, and SMC/ICT structure detection (planned) — combined into a composite,
explainable bias reading. Polled live from NSE, persisted to SQLite, surfaced on a real-time
Blazor Server dashboard, and pushed out through configurable alert channels.

Clean Architecture, **zero NuGet packages** (see `docs/BUILD-NOTES.md` for why and how).

## Quick start

```bash
dotnet build NiftyOptionsSMC.sln      # 0 errors, 0 warnings, no network access required
dotnet run --project tests/NiftyOptionsSMC.Tests   # 192/192 tests, exit code 0
dotnet run --project src/NiftyOptionsSMC.Web       # starts the dashboard + polling worker
```

Then open `http://localhost:<port>/dashboard`. On first run the worker registers
NIFTY/BANKNIFTY, seeds `SignalDefinitions` with documented default bias weights, and starts
polling — the dashboard will read "no data yet" until the first successful poll lands.

Health endpoints: `/health/live` (process up, no dependency checks) and `/health/ready`
(NSE circuit-breaker state + SQLite reachability).

### Docker

```bash
docker build -t niftyoptionssmc .
docker run -p 8080:8080 \
  -v niftyoptionssmc-data:/app/data \
  -v niftyoptionssmc-logs:/app/logs \
  -e Diagnostics__ApiKey="<your-secret>" \
  niftyoptionssmc
```

The image build runs the full test suite (`dotnet test`) and fails the build if anything
regresses. **Not independently verified in this build environment** — this sandbox has no
Docker daemon — but `dotnet publish` (the exact command the Dockerfile's build stage runs)
and the resulting published binary were both exercised directly here and confirmed working
(`dotnet NiftyOptionsSMC.Web.dll` starts cleanly and answers `/health/live`). Build and run it
once in a real Docker environment before depending on it in production.

## Secrets

Never commit a real Telegram bot token or diagnostics API key into `appsettings.json`. Use
environment variables (Docker: `-e Alerting__Telegram__BotToken=...`; bare-metal/systemd:
an `EnvironmentFile=`) or `dotnet user-secrets` in development
(`dotnet user-secrets set "Diagnostics:ApiKey" "..." --project src/NiftyOptionsSMC.Web`).
ASP.NET Core's configuration system merges environment variables over `appsettings.json`
automatically — the double-underscore (`__`) is how a nested key like `Alerting:Telegram:BotToken`
is expressed as an environment variable name.

The diagnostics endpoint (`/api/diagnostics/bias/{symbol}`) is **unreachable by design**
until `Diagnostics:ApiKey` is set — it returns 503 rather than silently allowing
unauthenticated access, since every call triggers a live outbound NSE fetch. It's also
rate-limited (10 requests/minute) independent of NSE's own throttling, since that protects
NSE, not this process.

## Configuration

Everything below lives in `src/NiftyOptionsSMC.Web/appsettings.json` (or environment
variables / `appsettings.Development.json` / any other standard ASP.NET Core config source).
Nothing here is a compiled-in constant.

| Section | Key | Meaning |
|---|---|---|
| `NseClient` | `MaxRequestsPerSecond`, `SessionMaxAge`, ... | NSE HTTP client tuning (§3) |
| `Sqlite` | `DatabasePath`, `BusyTimeoutMs` | Where the database file lives |
| `Sqlite:Backup` | `Enabled`, `Interval`, `BackupDirectory`, `RetainCount` | Periodic `VACUUM INTO` backups (default: daily, keep last 7) |
| `Sqlite:DataRetention` | `Enabled` (default **false**), `Interval`, `RetentionDays` | Opt-in pruning of raw option-chain data older than N days — off by default since data deletion is irreversible; see below |
| `Worker` | `IndexSymbols`, `PollInterval`, `RiskFreeRate`, `DividendYield`, `BuildUpWindowStrikes`, `BiasTrendWindow` | The live polling pipeline |
| `Worker:VpaBarWindow`, `Worker:VpaThresholds` | bar count, volume/spread multiples, lookback | Volume Price Analysis (Coulling/Wyckoff) tuning — see below |
| `Alerting:Thresholds` | `MinConfidenceToAlert`, `CooldownPeriod` | How notable a reading must be to alert, and the minimum gap between repeat same-direction alerts |
| `Alerting:Telegram` | `BotToken`, `ChatId` | Optional secret — see "Secrets" above; leave both unset to leave Telegram alerts inert |
| `Diagnostics` | `ApiKey`, `HeaderName` | Optional secret — see "Secrets" above; leave `ApiKey` unset to leave the diagnostics endpoint disabled |
| `Logging:JsonLines` | `Directory`, `FilePrefix`, `MinimumLevel` | The structured file log sink |

The bias-scoring weights themselves (`Bias.Weight.Pcr`, `Bias.Sensitivity.MaxPainPoints`, ...,
`Bias.Weight.Vpa`) are **not** in `appsettings.json` — they live in the `SignalDefinitions`
SQLite table (the anti-hardcoding table, §6/§13), seeded with documented defaults on first run
and editable directly (e.g. `sqlite3 data/niftyoptionssmc.db "UPDATE SignalDefinitions SET Value='0' WHERE Key='Bias.Weight.MaxPain';"`
to disable the contested Max Pain heuristic entirely) **and take effect on the very next poll
cycle — no restart needed.** The Worker re-reads `SignalDefinitions` at the start of every
cycle rather than trusting a value cached at startup, specifically so this promise is actually
true rather than only true after a restart.

## Data retention

Raw option-chain data (every strike, every poll, forever) is this platform's only genuinely
unbounded-growth data. `Sqlite:DataRetention` can prune it — but **defaults to disabled**.
Unlike backups, deleting historical data is a one-way door, and a research use for old
option-chain data months from now is exactly what a silently-enabled-by-default policy would
foreclose; turn it on deliberately once you've decided that trade-off for your own deployment.
When enabled, it only ever touches the raw tables (`OptionChainSnapshots` and everything that
hangs off it) — the lightweight summary tables the dashboard's trend and accuracy features
actually read (`MarketBiasSnapshots`, `VpaSignals`, `Alerts`) are self-contained and kept
forever regardless.

## Volume Price Analysis

Per Anna Coulling's *A Complete Guide to Volume Price Analysis* (itself building on Richard
Wyckoff's methodology and Tom Williams' VSA terminology): No Demand, No Supply, Stopping
Volume, Buying/Selling Climax, Upthrust, Spring, Effort-vs-Result divergence, and Test —
implemented as a pure, independently-testable classifier (`Application/VolumePriceAnalysis/`)
over any OHLCV bar series, and wired into the composite bias as a seventh, independently
zero-able factor.

**Be aware of how the live pipeline feeds it, because it's a real limitation, not a detail:**
this platform polls a REST endpoint every ~60s rather than streaming ticks, so there is no
true intra-interval high/low — each bar's High/Low is just Max/Min(Open, Close) across two
point-in-time spot readings. And "Volume" is the poll-to-poll *delta* in total option
turnover across the whole chain, not the underlying index's own volume — an index has none,
since it isn't itself a traded instrument. This is a reasonable participation proxy, not
literally what Coulling's book describes (which assumes one instrument's own OHLCV). If a
future build ingests real NIFTY futures candles, that series should feed
`VolumePriceAnalyzer` directly instead of `BarAggregator`'s synthetic bars.

Every poll also compares NSE's own reported response timestamp against the previous one for
that symbol — a stale/replayed response (common outside market hours) is skipped entirely
rather than fed into VPA's volume-delta calculation as if it were genuine new data, which
would otherwise risk a false No Demand/No Supply reading from data that never actually changed.

## Signal accuracy — closing the loop

The dashboard shows each symbol's own historical track record: of its last ~100 non-Neutral
bias calls, what fraction were followed by the underlying actually moving the predicted
direction over the next few poll cycles (`Application/DecisionSupport/SignalAccuracyCalculator.cs`).
This is a **retrospective read on the indicator's own recent performance, not a predictive
guarantee** — the sample-size caveat shown alongside the hit rate is not decorative; a rate
computed from a handful of observations is not a reliable statistic, and the UI says so
explicitly rather than presenting a bare percentage.

## Architecture

```
Domain            entities, enums, value objects — no dependencies
Application       interfaces (INseClient, I*Repository), OI analytics formulas (§7),
                  Volume Price Analysis, DecisionSupport (composite bias, trend, accuracy)
Infrastructure    NSE HTTP client, SQLite persistence, alerting, logging — implements
                  every Application interface
Workers           OiAnalyticsPollingWorker — the live fetch→persist→analyze→alert loop
Web               Blazor Server dashboard + health checks + a gated diagnostic endpoint
```

See `docs/BUILD-NOTES.md` for the zero-NuGet rationale and `docs/PROGRESS.md` for exactly
what's built vs. still open against the original build spec's phase order.

## Known limitations

- **Index-only** (NIFTY/BANKNIFTY). Stock-level chains use a different endpoint
  (`INseClient.GetEquityOptionChainAsync`, already implemented) but aren't wired into the
  Worker yet.
- **SMC/ICT structure detection and the confluence layer are not implemented.** The bias
  reading today is OI-analytics-only plus Volume Price Analysis (`SignalTier.OiOnly`);
  `SmcStructureEvent`/`ConfluenceSignal` entities and their repositories exist and are ready
  for that engine. See `docs/PROGRESS.md`.
- **VPA runs on synthetic bars, not real OHLCV** — see the "Volume Price Analysis" section
  above. The pattern-detection logic itself is fixture-tested against hand-built bars
  matching each pattern's textbook definition; what's *not* verified is how often real,
  noisy synthetic bars actually produce each pattern in practice.
- **The Dockerfile is untested in this build environment** (no Docker daemon available) —
  see the "Docker" section above for exactly what was and wasn't verified.
- The diagnostics endpoint and the Telegram alert channel have not been exercised against
  live NSE/Telegram from this build environment — see `docs/BUILD-NOTES.md` for why, and
  what *has* been verified (fixtures, a live smoke test of the resilience/circuit-breaker
  path and of the auth/rate-limiting layer against real HTTP responses, and 182 passing tests).
- This is a technical indicator readout, not investment advice — every heuristic weight is
  independently zero-able for exactly that reason, and the accuracy tracker's own caveats
  make the same point about its hit-rate number.
