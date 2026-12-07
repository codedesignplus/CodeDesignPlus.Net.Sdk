namespace CodeDesignPlus.Net.ServiceBus.Services;

/// <summary>
/// Sabe qué topics del namespace tienen suscripciones, preguntándoselo a Service Bus (pendings/794).
/// </summary>
/// <remarks>
/// Una sola consulta trae todos los topics con su número de suscripciones (<c>GetTopicsRuntimePropertiesAsync</c>, una
/// llamada por cada cien topics). Mientras no se sabe, o si la última consulta falló, la respuesta es que sí hay
/// suscriptores y se publica todo: un fallo de la API de administración nunca debe perder un evento con consumidor.
/// </remarks>
/// <param name="clientProvider">El proveedor del cliente de administración.</param>
/// <param name="options">Las opciones de Service Bus.</param>
/// <param name="coreOptions">Las opciones del micro, para reconocer sus propios topics en el registro.</param>
/// <param name="logger">El registro.</param>
public sealed class TopicSubscriberIndex(IServiceBusClientProvider clientProvider, IOptions<ServiceBusOptions> options, IOptions<CoreOptions> coreOptions, ILogger<TopicSubscriberIndex> logger) : ITopicSubscriberIndex
{
    private readonly ServiceBusOptions options = options.Value;
    private readonly string ownPrefix = $"{coreOptions.Value.Business}.{coreOptions.Value.AppName}.".ToLowerInvariant();
    private volatile IReadOnlyDictionary<string, int> subscriptionCounts;
    private volatile bool attempted;

    /// <summary>
    /// Gets a value indicating whether the first query has finished, well or not.
    /// </summary>
    public bool Attempted => this.attempted;

    /// <summary>
    /// Gets a value indicating whether the last query succeeded, so the answers come from Service Bus.
    /// </summary>
    public bool Known => this.subscriptionCounts is not null;

    /// <inheritdoc />
    public bool HasSubscribers(string topic)
    {
        var counts = this.subscriptionCounts;

        if (counts is null || string.IsNullOrEmpty(topic))
            return true;

        // Un topic que no existe todavía no tiene suscripciones: el primer envío lo crearía y el mensaje se descartaría.
        return counts.TryGetValue(topic, out var count) && count > 0;
    }

    /// <summary>
    /// Consulta los topics y sus suscripciones. Si falla, se olvida lo que sabía y se vuelve a publicar todo.
    /// </summary>
    /// <param name="cancellationToken">El token de parada del micro.</param>
    /// <returns>La tarea.</returns>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        timeout.CancelAfter(TimeSpan.FromSeconds(this.options.SubscriberIndexTimeoutSeconds));

        try
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            await foreach (var topic in clientProvider.AdministrationClient.GetTopicsRuntimePropertiesAsync(timeout.Token).ConfigureAwait(false))
                counts[topic.Name] = topic.SubscriptionCount;

            var wasKnown = this.Known;

            this.subscriptionCounts = counts;

            this.LogCounts(counts, wasKnown);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            this.subscriptionCounts = null;

            logger.LogWarning(exception, "Could not read the subscriptions of the Service Bus topics: every event is published until the next refresh in {Seconds} s.", this.options.SubscriberIndexRefreshSeconds);
        }
        finally
        {
            this.attempted = true;
        }
    }

    /// <summary>
    /// Deja en el registro cuántos topics propios tienen suscriptores: en el primer resultado como información, después
    /// solo como depuración.
    /// </summary>
    private void LogCounts(Dictionary<string, int> counts, bool wasKnown)
    {
        var own = counts.Where(x => x.Key.StartsWith(this.ownPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
        var ownWithSubscribers = own.Count(x => x.Value > 0);
        var level = wasKnown ? LogLevel.Debug : LogLevel.Information;

        logger.Log(level, "Service Bus topics read: {Total} in the namespace; {Own} of this microservice, {WithSubscribers} with subscribers and {WithoutSubscribers} without (their events are not published).", counts.Count, own.Count, ownWithSubscribers, own.Count - ownWithSubscribers);
    }
}
