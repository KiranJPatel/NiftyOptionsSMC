using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Infrastructure;
using NiftyOptionsSMC.Infrastructure.Alerting;
using NiftyOptionsSMC.Infrastructure.Logging;
using NiftyOptionsSMC.Infrastructure.Persistence;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Web.Components;
using NiftyOptionsSMC.Web.Security;
using NiftyOptionsSMC.Workers;

var builder = WebApplication.CreateBuilder(args);

// --- Logging -----------------------------------------------------------------------------
// No Serilog (see docs/BUILD-NOTES.md) — console output for interactive/terminal use, plus a
// custom structured JSON-lines file provider (this project's Serilog-file-sink equivalent)
// for anything that needs to survive past the terminal scrollback.
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff ";
    options.SingleLine = true;
    options.IncludeScopes = true;
});
var jsonLoggerOptions = new NiftyOptionsSMC.Infrastructure.Logging.JsonLinesFileLoggerOptions();
builder.Configuration.GetSection("Logging:JsonLines").Bind(jsonLoggerOptions);
builder.Logging.AddProvider(new JsonLinesFileLoggerProvider(jsonLoggerOptions));

// --- NSE integration -----------------------------------------------------------------------
builder.Services.AddNseInfrastructure(options => builder.Configuration.GetSection("NseClient").Bind(options));

// --- Persistence ---------------------------------------------------------------------------
var sqliteOptions = new SqlitePersistenceOptions();
builder.Configuration.GetSection("Sqlite").Bind(sqliteOptions);
builder.Services.AddSqlitePersistence(
    configure: options => builder.Configuration.GetSection("Sqlite").Bind(options),
    configureBackup: options => builder.Configuration.GetSection("Sqlite:Backup").Bind(options),
    configureRetention: options => builder.Configuration.GetSection("Sqlite:DataRetention").Bind(options));

// --- Bias config: seed SignalDefinitions with documented defaults, then load the (possibly
// operator-edited) values back — a one-time synchronous read at startup, same "block briefly,
// fail fast" precedent as the schema migration itself. Uses its own short-lived connection
// factory/provider pair rather than partially building the DI container early.
MarketBiasConfig resolvedBiasConfig;
{
    var seedFactory = new SqliteConnectionFactory(sqliteOptions);
    var seedProvider = new SignalDefinitionProvider(seedFactory);
    MarketBiasConfigFactory.SeedDefaultsAsync(seedProvider).GetAwaiter().GetResult();
    resolvedBiasConfig = MarketBiasConfigFactory.FromSignalDefinitionsAsync(seedProvider).GetAwaiter().GetResult();
}

// --- Alerting ------------------------------------------------------------------------------
builder.Services.AddAlerting(
    configureThresholds: options => builder.Configuration.GetSection("Alerting:Thresholds").Bind(options),
    configureTelegram: options => builder.Configuration.GetSection("Alerting:Telegram").Bind(options));

// --- The live polling pipeline: fetch -> persist -> Greeks -> OI analytics -> bias -> alert ---
builder.Services.AddOiAnalyticsPolling(
    configure: options => builder.Configuration.GetSection("Worker").Bind(options),
    biasConfig: resolvedBiasConfig);

// --- Diagnostics endpoint security ----------------------------------------------------------
// The diagnostic endpoint triggers a live outbound NSE fetch on every call, so it gets both a
// shared-secret gate (ApiKeyAuthMiddleware — unreachable at all until Diagnostics:ApiKey is
// set) and a rate limit, independent of NSE's own throttling (which protects NSE; this
// protects this process from being used as an open, unauthenticated NSE-fetch proxy).
var diagnosticsApiKeyOptions = new DiagnosticsApiKeyOptions();
builder.Configuration.GetSection("Diagnostics").Bind(diagnosticsApiKeyOptions);
builder.Services.AddSingleton(diagnosticsApiKeyOptions);

builder.Services.AddRateLimiter(rateLimiterOptions =>
{
    rateLimiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    rateLimiterOptions.AddFixedWindowLimiter("diagnostics", opt =>
    {
        opt.PermitLimit = 10;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueLimit = 0; // reject immediately over the limit rather than queuing -- a
                             // queued diagnostics request just delays an already-slow NSE
                             // round trip further, with no benefit to the caller.
    });
});

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();
app.UseRateLimiter();

// Liveness: is the process itself up and answering HTTP at all — no dependency checks run.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

// Readiness: runs every registered check — NSE circuit-breaker state and SQLite reachability.
app.MapHealthChecks("/health/ready");

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// The §9 SignalR alert channel's endpoint — any client (a separate tool, not this dashboard,
// which uses the simpler in-process IDashboardUpdateNotifier since it's already server-side
// code) can connect here to receive pushed alerts.
app.MapHub<AlertsHub>("/hubs/alerts");

// Diagnostic endpoint exercising the full pipeline this project builds — raw NSE fetch → §7
// OI analytics → the composite bias reading — against a live chain, independent of the
// Worker's own polling cadence. Gated behind ApiKeyAuthMiddleware (unreachable until
// Diagnostics:ApiKey is configured — see appsettings.json's comment on that section for how
// to set it via an environment variable instead of a committed secret) and rate-limited to
// 10 requests/minute, since every call triggers a live outbound NSE fetch.
var diagnostics = app.MapGroup("/api/diagnostics")
    .RequireRateLimiting("diagnostics")
    .AddEndpointFilter(async (context, next) =>
    {
        var httpContext = context.HttpContext;
        var apiKeyOptions = httpContext.RequestServices.GetRequiredService<DiagnosticsApiKeyOptions>();

        if (string.IsNullOrEmpty(apiKeyOptions.ApiKey))
        {
            httpContext.RequestServices.GetRequiredService<ILogger<Program>>()
                .LogWarning("Diagnostics API key is not configured; rejecting request to {Path}. Set Diagnostics:ApiKey to enable this endpoint.", httpContext.Request.Path);
            return Results.Problem("Diagnostics endpoint is not configured (no API key set).", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (!httpContext.Request.Headers.TryGetValue(apiKeyOptions.HeaderName, out var provided) || !ApiKeyComparer.IsValidKey(provided.ToString(), apiKeyOptions.ApiKey))
            return Results.Problem($"Missing or invalid {apiKeyOptions.HeaderName} header.", statusCode: StatusCodes.Status401Unauthorized);

        return await next(context);
    });

diagnostics.MapGet("/bias/{symbol}", async (
    string symbol,
    string? expiry,
    INseClient nseClient,
    CancellationToken ct) =>
{
    // The polling Worker only ever fetches its own configured index symbols; this ad-hoc
    // diagnostic endpoint accepts a caller-supplied symbol, so it gets its own basic input
    // hygiene rather than relying solely on NseClient's non-empty check — this is the
    // request's first line of defense before it becomes an outbound HTTP call to NSE.
    if (string.IsNullOrWhiteSpace(symbol) || symbol.Length > 20 || !symbol.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        return Results.BadRequest("Symbol must be a short alphanumeric (plus '-') NSE index code, e.g. NIFTY or BANKNIFTY.");

    var chain = await nseClient.GetIndexOptionChainAsync(symbol, ct);
    var targetExpiry = expiry ?? chain.Records.ExpiryDates.FirstOrDefault()
        ?? throw new InvalidOperationException("Chain response contained no expiry dates.");

    var analysis = OptionChainBiasAnalyzer.Analyze(chain, targetExpiry, resolvedBiasConfig);
    return Results.Ok(analysis);
});

app.Run();
