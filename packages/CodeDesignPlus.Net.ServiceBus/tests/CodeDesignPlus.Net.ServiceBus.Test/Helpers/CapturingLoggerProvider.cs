using System.Collections.Concurrent;

namespace CodeDesignPlus.Net.ServiceBus.Test.Helpers;

/// <summary>
/// A log written through <see cref="CapturingLoggerProvider"/>, with its category.
/// </summary>
/// <param name="Category">The category of the logger.</param>
/// <param name="Level">The level of the log.</param>
/// <param name="Message">The rendered message.</param>
/// <param name="Properties">The structured properties of the message template.</param>
public sealed record CategorizedLog(string Category, LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Properties);

/// <summary>
/// Logger provider that keeps every log of every category in memory.
/// </summary>
/// <remarks>
/// Es seguro entre hilos: los oyentes de EventSource escriben desde los hilos del SDK de Azure.
/// </remarks>
public sealed class CapturingLoggerProvider : ILoggerProvider, ILoggerFactory
{
    /// <summary>
    /// Gets the logs written so far.
    /// </summary>
    public ConcurrentQueue<CategorizedLog> Logs { get; } = new();

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new CategoryLogger(categoryName, this.Logs);

    /// <inheritdoc/>
    public void AddProvider(ILoggerProvider provider)
    {
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private sealed class CategoryLogger(string category, ConcurrentQueue<CategorizedLog> logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var properties = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(x => x.Key, x => x.Value) ?? [];

            logs.Enqueue(new CategorizedLog(category, logLevel, formatter(state, exception), properties));
        }
    }
}
