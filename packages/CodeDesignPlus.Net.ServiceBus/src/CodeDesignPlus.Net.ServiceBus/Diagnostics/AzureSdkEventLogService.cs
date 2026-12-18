namespace CodeDesignPlus.Net.ServiceBus.Diagnostics;

/// <summary>
/// Forwards the events of the Azure SDK (Service Bus, Azure Core, Azure Identity and the AMQP transport) to the logger.
/// </summary>
/// <remarks>
/// Solo se registra con <c>ServiceBus:Diagnostic:AzureSdkEventLevel</c> definido (Kappali pendings/801). Cada evento
/// sale con su fuente, nombre, identificador, nivel, la hora en que lo escribió el SDK, el mensaje y la carga, para
/// medir en SigNoz cuánto tarda cada paso al abrir la conexión y los enlaces.
/// </remarks>
/// <param name="options">The Azure Service Bus options.</param>
/// <param name="loggerFactory">The factory that creates the logger of the diagnostic category.</param>
public sealed class AzureSdkEventLogService(IOptions<ServiceBusOptions> options, ILoggerFactory loggerFactory) : IHostedService, IDisposable
{
    /// <summary>
    /// Category of the logger that receives the events of the Azure SDK.
    /// </summary>
    public const string LoggerCategory = "Azure.Messaging.ServiceBus.Diagnostics";

    private const string Template = "Azure SDK event {EventSource}/{EventName} ({EventId}, {EventLevel}) at {EventTimestamp}: {EventMessage} | {EventPayload}";

    private readonly AzureSdkDiagnosticOptions diagnostic = options.Value.Diagnostic;
    private readonly ILogger logger = loggerFactory.CreateLogger(LoggerCategory);
    private AzureEventSourceListener azureListener;
    private AmqpEventListener amqpListener;

    /// <summary>
    /// Starts listening to the events of the Azure SDK.
    /// </summary>
    /// <param name="cancellationToken">The token that signals the start was aborted.</param>
    /// <returns>A completed task.</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!this.diagnostic.IsEnabled || this.azureListener is not null)
        {
            return Task.CompletedTask;
        }

        var level = this.diagnostic.AzureSdkEventLevel!.Value;

        this.azureListener = new AzureEventSourceListener((eventData, _) => this.Write(eventData), level);
        this.amqpListener = new AmqpEventListener(this.Write, level);

        this.logger.Log(this.diagnostic.LogLevel, "Azure SDK events from level {AzureSdkEventLevel} are written to the category {LoggerCategory}", level, LoggerCategory);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops listening to the events of the Azure SDK.
    /// </summary>
    /// <param name="cancellationToken">The token that signals the stop is no longer graceful.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        this.Dispose();

        return Task.CompletedTask;
    }

    /// <summary>
    /// Disposes the listeners.
    /// </summary>
    public void Dispose()
    {
        this.azureListener?.Dispose();
        this.amqpListener?.Dispose();

        this.azureListener = null;
        this.amqpListener = null;
    }

    /// <summary>
    /// Writes an event of the Azure SDK to the logger.
    /// </summary>
    /// <param name="eventData">The event that was written.</param>
    private void Write(EventWrittenEventArgs eventData)
    {
        this.logger.Log(this.diagnostic.LogLevel, Template, eventData.EventSource.Name, eventData.EventName, eventData.EventId, eventData.Level, eventData.TimeStamp.ToString("O", CultureInfo.InvariantCulture), FormatMessage(eventData), FormatPayload(eventData));
    }

    /// <summary>
    /// Formats the message of the event with its payload, as the Azure SDK does.
    /// </summary>
    /// <param name="eventData">The event that was written.</param>
    /// <returns>The formatted message, or an empty string when the event has none.</returns>
    private static string FormatMessage(EventWrittenEventArgs eventData)
    {
        if (string.IsNullOrEmpty(eventData.Message))
        {
            return string.Empty;
        }

        if (eventData.Payload is null || eventData.Payload.Count == 0)
        {
            return eventData.Message;
        }

        try
        {
            return string.Format(CultureInfo.InvariantCulture, eventData.Message, eventData.Payload.Select(FormatValue).ToArray());
        }
        catch (FormatException)
        {
            return eventData.Message;
        }
    }

    /// <summary>
    /// Formats the payload of the event as <c>name=value</c> pairs.
    /// </summary>
    /// <param name="eventData">The event that was written.</param>
    /// <returns>The formatted payload, or an empty string when the event has none.</returns>
    private static string FormatPayload(EventWrittenEventArgs eventData)
    {
        if (eventData.Payload is null || eventData.Payload.Count == 0)
        {
            return string.Empty;
        }

        var names = eventData.PayloadNames;
        var pairs = new List<string>(eventData.Payload.Count);

        for (var index = 0; index < eventData.Payload.Count; index++)
        {
            var name = names is not null && index < names.Count ? names[index] : $"arg{index}";

            pairs.Add($"{name}={FormatValue(eventData.Payload[index])}");
        }

        return string.Join("; ", pairs);
    }

    /// <summary>
    /// Formats a value of the payload.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The formatted value.</returns>
    private static object FormatValue(object value) => value switch
    {
        null => string.Empty,
        byte[] bytes => Convert.ToHexString(bytes),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value
    };
}
