using Microsoft.Extensions.Logging;

namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// Reusable test double for <see cref="ILogger{T}"/>: records every log entry (level, rendered
/// message, exception) together with a snapshot of the structured properties from both the log
/// state and any active <c>BeginScope</c> state. Lets tests assert on structured values (status
/// code, elapsed ms, correlation id) and verify that forbidden text (e.g. header values) never
/// appears in any message.
/// </summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly List<object> _scopes = [];

    public List<LogEntry> Entries { get; } = [];

    public IDisposable BeginScope<TState>(TState state) where TState : notnull
    {
        _scopes.Add(state);
        return new Scope(() => _scopes.Remove(state));
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var properties = new Dictionary<string, object?>();

        foreach (var scope in _scopes)
        {
            CopyProperties(scope, properties);
        }

        CopyProperties(state, properties);

        Entries.Add(new LogEntry(logLevel, formatter(state, exception), exception, properties));
    }

    private static void CopyProperties(object? source, IDictionary<string, object?> into)
    {
        if (source is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var pair in pairs)
            {
                into[pair.Key] = pair.Value;
            }
        }
        else if (source is IEnumerable<KeyValuePair<string, object>> objectPairs)
        {
            foreach (var pair in objectPairs)
            {
                into[pair.Key] = pair.Value;
            }
        }
    }

    private sealed class Scope(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}

/// <summary>A single captured log record.</summary>
public sealed record LogEntry(
    LogLevel Level,
    string Message,
    Exception? Exception,
    IReadOnlyDictionary<string, object?> Properties);
