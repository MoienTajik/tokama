using Microsoft.Extensions.Logging;

namespace Tokama.Tests.Shared.Ai;

/// <summary>
/// Keeps every log line of every category (so the <c>System.Net.Http</c> loggers are included), each as its formatted
/// message plus the <c>ToString()</c> of any exception attached.
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _lines = [];
    private readonly List<string> _categories = [];
    private readonly List<LogLevel> _levels = [];
    private readonly Lock _lock = new();

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_lock)
            {
                return [.. _lines];
            }
        }
    }

    public IReadOnlyList<string> Categories
    {
        get
        {
            lock (_lock)
            {
                return [.. _categories];
            }
        }
    }

    /// <summary>The level of each entry of <see cref="Lines"/>.</summary>
    public IReadOnlyList<LogLevel> Levels
    {
        get
        {
            lock (_lock)
            {
                return [.. _levels];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Add(string category, LogLevel level, string line)
    {
        lock (_lock)
        {
            _categories.Add(category);
            _levels.Add(level);
            _lines.Add(line);
        }
    }

    private sealed class CapturingLogger(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Add(category, logLevel, $"{category}: {formatter(state, exception)} {exception}");
    }
}
