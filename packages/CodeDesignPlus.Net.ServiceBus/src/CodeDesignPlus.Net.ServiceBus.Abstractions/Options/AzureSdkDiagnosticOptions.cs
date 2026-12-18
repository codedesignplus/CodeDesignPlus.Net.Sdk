namespace CodeDesignPlus.Net.ServiceBus.Abstractions.Options;

/// <summary>
/// Options of the diagnostic that forwards the events of the Azure SDK (Service Bus and AMQP) to the logger.
/// </summary>
/// <remarks>
/// Es una herramienta para diagnósticos acotados: encendida en un solo pod y por un tiempo corto, deja ver cuánto tarda
/// cada paso al abrir la conexión y los enlaces AMQP (Kappali pendings/801). Apagada por defecto, porque en nivel
/// <see cref="EventLevel.Informational"/> o <see cref="EventLevel.Verbose"/> cada recepción de un procesador escribe
/// varios eventos.
/// </remarks>
public class AzureSdkDiagnosticOptions
{
    /// <summary>
    /// Gets or sets the level from which the events of the Azure SDK are forwarded; <see langword="null"/> turns it off.
    /// </summary>
    public EventLevel? AzureSdkEventLevel { get; set; }

    /// <summary>
    /// Gets or sets the level with which each forwarded event is written to the logger.
    /// </summary>
    /// <remarks>
    /// <see cref="LogLevel.Warning"/> por defecto porque es el nivel mínimo que aplica <c>CodeDesignPlus.Net.Logger</c>
    /// cuando el micro no define <c>Logger:Level</c>, que es lo habitual en producción: con un nivel menor, los eventos
    /// se descartarían antes de llegar a SigNoz.
    /// </remarks>
    public LogLevel LogLevel { get; set; } = LogLevel.Warning;

    /// <summary>
    /// Gets a value indicating whether the events of the Azure SDK are forwarded to the logger.
    /// </summary>
    public bool IsEnabled => this.AzureSdkEventLevel.HasValue;

    /// <summary>
    /// Validates the options and adds the failures to the results.
    /// </summary>
    /// <param name="results">The collection that receives the failed validation information.</param>
    public void Validate(ICollection<ValidationResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        if (this.AzureSdkEventLevel.HasValue && !Enum.IsDefined(this.AzureSdkEventLevel.Value))
        {
            results.Add(new ValidationResult($"The {nameof(this.AzureSdkEventLevel)} '{this.AzureSdkEventLevel}' is not a valid {nameof(EventLevel)}.", [nameof(this.AzureSdkEventLevel)]));
        }

        if (!Enum.IsDefined(this.LogLevel) || this.LogLevel == LogLevel.None)
        {
            results.Add(new ValidationResult($"The {nameof(this.LogLevel)} '{this.LogLevel}' cannot write the events: use a level between {LogLevel.Trace} and {LogLevel.Critical}.", [nameof(this.LogLevel)]));
        }
    }
}
