using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace NiftyOptionsSMC.Infrastructure.Logging;

/// <summary>Tunables for <see cref="JsonLinesFileLoggerProvider"/>.</summary>
public sealed record JsonLinesFileLoggerOptions
{
    public string Directory { get; init; } = "logs";
    public string FilePrefix { get; init; } = "niftyoptionssmc";
    public LogLevel MinimumLevel { get; init; } = LogLevel.Information;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Directory))
            throw new ArgumentException("Directory cannot be empty.", nameof(Directory));
        if (string.IsNullOrWhiteSpace(FilePrefix))
            throw new ArgumentException("FilePrefix cannot be empty.", nameof(FilePrefix));
    }
}

/// <summary>
/// This project's Serilog replacement (see /docs/BUILD-NOTES.md — no NuGet access in this
/// sandbox). Plugs into the same <c>ILogger&lt;T&gt;</c> extension point Serilog itself uses,
/// so swapping in real Serilog later is a provider registration change, not a rewrite: every
/// call site logs through <c>ILogger&lt;T&gt;</c> already.
///
/// Writes one JSON object per line to a daily-rolling file — deliberately simple
/// (open-append-close per write, guarded by a single lock) rather than a buffered/async
/// sink. At this system's actual write volume (structured events on each poll cycle, not a
/// high-frequency tick stream) that simplicity is worth more than the throughput a proper
/// async sink would buy, and it means there's no in-memory queue that can lose events on an
/// ungraceful shutdown.
/// </summary>
public sealed class JsonLinesFileLoggerProvider : ILoggerProvider
{
    private readonly JsonLinesFileLoggerOptions _options;
    private readonly object _writeLock = new();

    public JsonLinesFileLoggerProvider(JsonLinesFileLoggerOptions options)
    {
        options.Validate();
        _options = options;
        System.IO.Directory.CreateDirectory(_options.Directory);
    }

    public ILogger CreateLogger(string categoryName) => new JsonLinesFileLogger(categoryName, this);

    internal void Write(string categoryName, LogLevel level, EventId eventId, string message, Exception? exception)
    {
        if (level < _options.MinimumLevel)
            return;

        var record = new
        {
            timestamp = DateTime.UtcNow.ToString("o"),
            level = level.ToString(),
            category = categoryName,
            eventId = eventId.Id,
            message,
            exception = exception?.ToString(),
        };

        string line = JsonSerializer.Serialize(record);
        string path = Path.Combine(_options.Directory, $"{_options.FilePrefix}-{DateTime.UtcNow:yyyyMMdd}.jsonl");

        lock (_writeLock)
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    public void Dispose()
    {
        // No unmanaged/buffered resources to flush — each write is already a complete,
        // synchronous append.
    }
}

internal sealed class JsonLinesFileLogger(string categoryName, JsonLinesFileLoggerProvider provider) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (!IsEnabled(logLevel))
            return;

        provider.Write(categoryName, logLevel, eventId, formatter(state, exception), exception);
    }
}

public static class JsonLinesFileLoggerExtensions
{
    public static ILoggingBuilder AddJsonLinesFile(this ILoggingBuilder builder, Action<JsonLinesFileLoggerOptions>? configure = null)
    {
        var options = new JsonLinesFileLoggerOptions();
        configure?.Invoke(options);
        builder.AddProvider(new JsonLinesFileLoggerProvider(options));
        return builder;
    }
}
