using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// Keeps every log entry of a test server, at every level and with its values and scopes, so a test can
/// search them for values that must never be logged.
/// </summary>
internal sealed class CapturedLogs : ILoggerProvider, ISupportExternalScope
{
    private readonly ConcurrentQueue<string> _entries = new();
    private IExternalScopeProvider? _scopes;

    public IReadOnlyCollection<string> Entries => _entries;

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    private sealed class Logger(CapturedLogs logs, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => logs._scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var entry = new StringBuilder($"{logLevel} {category}: {formatter(state, exception)}");

            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                foreach (var (key, value) in values)
                {
                    entry.Append($" | {key}={value}");
                }
            }

            if (exception is not null)
            {
                entry.Append(" | ").Append(exception);
            }

            logs._scopes?.ForEachScope((scope, builder) => builder.Append(" | scope=").Append(scope), entry);
            logs._entries.Enqueue(entry.ToString());
        }
    }
}
