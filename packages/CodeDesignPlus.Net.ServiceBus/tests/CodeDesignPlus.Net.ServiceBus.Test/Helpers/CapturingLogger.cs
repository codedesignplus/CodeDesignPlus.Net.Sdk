using Microsoft.Extensions.Logging;

namespace CodeDesignPlus.Net.ServiceBus.Test.Helpers;

/// <summary>
/// A log written through <see cref="CapturingLogger{T}"/>, with the scopes that were open when it was written.
/// </summary>
/// <param name="Level">The level of the log.</param>
/// <param name="Message">The rendered message.</param>
/// <param name="Properties">The structured properties of the message template.</param>
/// <param name="Scopes">The properties of the scopes open when the log was written.</param>
public sealed record CapturedLog(LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Properties, IReadOnlyDictionary<string, object?> Scopes);

/// <summary>
/// Logger that keeps every log in memory, so a test can assert on its structured properties and scopes.
/// </summary>
/// <typeparam name="T">The category of the logger.</typeparam>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly List<object> scopes = [];

    /// <summary>
    /// Gets the logs written so far.
    /// </summary>
    public List<CapturedLog> Logs { get; } = [];

    /// <inheritdoc/>
    public IDisposable BeginScope<TState>(TState state) where TState : notnull
    {
        this.scopes.Add(state);

        return new Scope(() => this.scopes.Remove(state));
    }

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var properties = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(x => x.Key, x => x.Value) ?? [];

        var scoped = this.scopes
            .OfType<IEnumerable<KeyValuePair<string, object>>>()
            .SelectMany(x => x)
            .ToDictionary(x => x.Key, x => (object?)x.Value);

        this.Logs.Add(new CapturedLog(logLevel, formatter(state, exception), properties, scoped));
    }

    private sealed class Scope(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
