# Build notes: zero-NuGet adaptation

The build spec's §4 "Default stack (V1)" names EF Core + SQLite, Polly, and Serilog. This
build substitutes hand-rolled equivalents for all three. This note explains why, what
changed, what didn't, and how to switch back if a future build environment allows it.

## Why

This was built inside a sandboxed dev container with outbound network access restricted to
an explicit domain allowlist (package registries for apt/npm/pip/cargo, GitHub, Anthropic's
own API). `nuget.org` / `api.nuget.org` are not on that list — confirmed directly:
`dotnet restore` against the default NuGet feed returns HTTP 403 from the egress proxy, for
a project with zero `<PackageReference>` items even (the SDK still needs to resolve the
implicit platform reference on the very first restore).

This is not a new problem for this codebase's author — every prior C#/.NET platform in this
series (Family Alpha Fund, the midcap/smallcap platform, the Nifty50 options SaaS, NiftyFnOSMC)
made the same call for the same reason: zero NuGet dependencies, SQLite via P/Invoke,
runtime DLL references only. This build continues that pattern rather than deviating from
it — §5 of the spec itself already anticipates this for the test project specifically
("Custom lightweight test runner (no heavyweight framework dependency)"), which reads as the
same constraint being anticipated for at least one project in this solution.

## What changed

| Spec's V1 default | This build uses instead | Why it's a fair substitute |
|---|---|---|
| EF Core + SQLite | Hand-written P/Invoke wrapper over `libsqlite3.so.0` (`DllImport`) | Same approach used in every prior platform in this series. Native SQLite is present in the build image already (`libsqlite3-dev` installs cleanly from the Ubuntu archive, which *is* on the allowlist). |
| Polly | `NiftyOptionsSMC.Infrastructure.Resilience.ResiliencePipeline` — retry with full-jitter exponential backoff + a 3-state (closed/open/half-open) circuit breaker | Same two behaviors §3.3/§3.5 actually require (retry-with-backoff, circuit-break on sustained failure); no third-party surface area. |
| Serilog | Built-in `Microsoft.Extensions.Logging` (`ILogger<T>`), via a `FrameworkReference`, plus `Infrastructure.Logging.JsonLinesFileLoggerProvider` — a small custom `ILoggerProvider` writing one JSON object per line to a daily-rolling file | `ILogger<T>` is the actual extension point Serilog itself plugs into; every call site already logs through it, so swapping in real Serilog later is a provider-registration change (`AddSerilog()`), not a rewrite. |
| xunit / NUnit / MSTest | Custom `TestRunner`/`Assert` in `tests/NiftyOptionsSMC.Tests/TestFramework` | Explicitly called for by §5's own comment on the Tests project. |

## What did *not* need to change

`Microsoft.AspNetCore.App` ships as a **shared framework** with the .NET SDK, not as NuGet
packages — Blazor Server, SignalR (server-side), Kestrel, MVC, `Microsoft.Extensions.Logging`,
`Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Hosting` (including
`BackgroundService`), and `System.Text.Json` are all available with **zero NuGet restores**,
even from a plain class library, by adding:

```xml
<ItemGroup>
  <FrameworkReference Include="Microsoft.AspNetCore.App" />
</ItemGroup>
```

This was verified directly in this environment (a class library referencing
`ILogger<T>`, `IServiceCollection`, `BackgroundService`, `IHttpClientFactory`, and
`Microsoft.AspNetCore.SignalR` all built and ran with `<PackageReference>` count = 0 and
`<packageSources><clear /></packageSources>` in `NuGet.Config`). Every `.csproj` in
`src/` outside `NiftyOptionsSMC.Domain` uses this.

Net effect: the dashboard (§10), its SignalR push updates, the Workers project's background
polling loops, and DI/logging throughout the app are all built exactly as the spec describes
them — nothing about the *architecture* changed, only the three items in the table above.

## How to build

```bash
dotnet build NiftyOptionsSMC.sln
```

`NuGet.Config` at the repo root clears all package sources, so this never attempts a network
call and never silently succeeds by pulling something unpinned. `dotnet test`-equivalent:

```bash
dotnet run --project tests/NiftyOptionsSMC.Tests/NiftyOptionsSMC.Tests.csproj
```

Exit code is `0` iff every test passed — safe to wire into CI as a gate.

## A second, separate sandbox constraint: no path to nseindia.com

This container's egress allowlist also doesn't include `nseindia.com`. That's unrelated to
the NuGet issue above but affects the same layer: the NSE HTTP client (§3) is implemented in
full — session priming, header handling, Brotli decoding, retry/circuit-breaking, rate
limiting — and its JSON-parsing/mapping logic is verified against saved response fixtures
(`tests/NiftyOptionsSMC.Tests/Nse.IntegrationFixtures/`).

What this constraint does *not* prevent: a full smoke test of the failure-handling path was
run against this exact sandbox's egress proxy, which returns real HTTP 403 responses for
`nseindia.com` (rather than a connection failure) — close enough to an actual Akamai block to
be a genuinely useful test. Starting the real host and watching the polling worker run
confirmed: 403 detection triggers session re-priming, retries back off with jitter as
designed, the circuit breaker's failure counting engages, and — most importantly — a
completely exhausted retry sequence is caught at the Worker's per-symbol loop level and
logged, never crashing the loop, the other symbol's loop, or the host. The dashboard also
stayed correctly responsive throughout, showing "no data yet" rather than erroring.

What genuinely still needs the real deployment environment: a live *successful* fetch (a real
200 with real option-chain JSON) has not been seen by this client code yet, and neither has a
live Telegram send (`TelegramWebhookAlertChannel` — `api.telegram.org` is equally outside this
sandbox's allowlist). Both are opt-in, non-CI checks anyway (§12 priority 4's own framing) —
do them early in whatever environment picks this up next, since they're the two things a
blocked sandbox structurally cannot verify no matter how good the fixtures are.

## If a future environment *does* have NuGet access

The Application layer's interfaces (`INseClient`, `IOptionChainRepository`,
`IOiAnalyticsRepository`, etc.) don't know or care whether Infrastructure is backed by
hand-rolled P/Invoke SQLite or EF Core — swapping the persistence implementation for real EF
Core + `Microsoft.Data.Sqlite`, swapping `ResiliencePipeline` for Polly, or swapping the
custom logger provider for real Serilog are all Infrastructure-layer-only changes. Nothing
in Domain, Application, Workers, or Web would need to change.
