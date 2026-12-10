namespace CodeDesignPlus.Net.ServiceBus.Services;

/// <summary>
/// Sabe qué topics del namespace tienen suscripciones, preguntándoselo a Service Bus (pendings/794).
/// </summary>
/// <remarks>
/// <para>
/// Una sola consulta trae todos los topics con su número de suscripciones (<c>GetTopicsRuntimePropertiesAsync</c>, una
/// llamada por cada cien topics). Mientras no se sabe, o si la última consulta falló, la respuesta es que sí hay
/// suscriptores y se publica todo: un fallo de la API de administración nunca debe perder un evento con consumidor.
/// </para>
/// <para>
/// Esa lista no es de fiar para decir que no: el 2026-12-10 trajo cero suscripciones en seis topics que, consultados uno por
/// uno, las tenían, y sus eventos se perdieron. Por eso solo se descarta con un cero confirmado: un topic que la lista no
/// trae se publica, y uno que trae con cero se consulta solo (<c>GetTopicRuntimePropertiesAsync</c>) antes de responder.
/// El cero confirmado se recuerda <see cref="ServiceBusOptions.SubscriberIndexConfirmedZeroSeconds"/>; si la confirmación
/// encuentra suscripciones, falla o no llega a tiempo, el topic se publica hasta el siguiente refresco de la lista.
/// </para>
/// </remarks>
/// <param name="clientProvider">El proveedor del cliente de administración.</param>
/// <param name="options">Las opciones de Service Bus.</param>
/// <param name="coreOptions">Las opciones del micro, para reconocer sus propios topics en el registro.</param>
/// <param name="logger">El registro.</param>
/// <param name="timeProvider">El reloj con que vencen las confirmaciones; el del sistema si no se da.</param>
public sealed class TopicSubscriberIndex(IServiceBusClientProvider clientProvider, IOptions<ServiceBusOptions> options, IOptions<CoreOptions> coreOptions, ILogger<TopicSubscriberIndex> logger, TimeProvider timeProvider = null) : ITopicSubscriberIndex
{
    private readonly ServiceBusOptions options = options.Value;
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly string ownPrefix = $"{coreOptions.Value.Business}.{coreOptions.Value.AppName}.".ToLowerInvariant();
    private readonly ConcurrentDictionary<string, Confirmation> confirmations = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<bool>>> pendingConfirmations = new(StringComparer.OrdinalIgnoreCase);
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
    public ValueTask<bool> HasSubscribersAsync(string topic, CancellationToken cancellationToken)
    {
        var counts = this.subscriptionCounts;

        if (counts is null || string.IsNullOrEmpty(topic))
        {
            return ValueTask.FromResult(true);
        }

        // Un topic que la lista no trae cuenta como con suscriptores: puede haberlo omitido, y si de verdad no existe,
        // publicar es lo que se hacía antes del índice.
        if (!counts.TryGetValue(topic, out var count) || count > 0)
        {
            return ValueTask.FromResult(true);
        }

        if (this.confirmations.TryGetValue(topic, out var confirmation) && confirmation.ExpiresAt > this.clock.GetUtcNow())
        {
            return ValueTask.FromResult(confirmation.HasSubscribers);
        }

        return new ValueTask<bool>(this.ConfirmAsync(topic, cancellationToken));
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

            this.ForgetConfirmationsContradictedBy(counts);

            this.subscriptionCounts = counts;

            this.LogCounts(counts, wasKnown);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            this.subscriptionCounts = null;

            this.confirmations.Clear();

            logger.LogWarning(exception, "Could not read the subscriptions of the Service Bus topics: every event is published until the next refresh in {Seconds} s.", this.options.SubscriberIndexRefreshSeconds);
        }
        finally
        {
            this.attempted = true;
        }
    }

    /// <summary>
    /// Une a quienes preguntan a la vez por el mismo topic en una sola consulta, que no depende del token de ninguno.
    /// </summary>
    private async Task<bool> ConfirmAsync(string topic, CancellationToken cancellationToken)
    {
        var pending = this.pendingConfirmations.GetOrAdd(topic, x => new Lazy<Task<bool>>(() => this.ConfirmCoreAsync(x)));

        try
        {
            return await pending.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.pendingConfirmations.TryRemove(new KeyValuePair<string, Lazy<Task<bool>>>(topic, pending));
        }
    }

    /// <summary>
    /// Consulta el topic solo. Recuerda el cero confirmado; cualquier otra respuesta publica hasta el siguiente refresco.
    /// </summary>
    private async Task<bool> ConfirmCoreAsync(string topic)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(this.options.SubscriberIndexConfirmTimeoutMs));

        try
        {
            var properties = await clientProvider.AdministrationClient.GetTopicRuntimePropertiesAsync(topic, timeout.Token).ConfigureAwait(false);

            var count = properties.Value.SubscriptionCount;

            if (count == 0)
            {
                this.Remember(topic, hasSubscribers: false, TimeSpan.FromSeconds(this.options.SubscriberIndexConfirmedZeroSeconds));

                return false;
            }

            PubSubMetrics.SubscriberIndexContradicted.Add(1, new KeyValuePair<string, object>("messaging.destination.name", topic));

            logger.LogWarning("The Service Bus topic list reported no subscriptions for {Topic}, but the topic itself has {Count}: its events are published.", topic, count);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not confirm that the Service Bus topic {Topic} has no subscriptions: its events are published until the next refresh in {Seconds} s.", topic, this.options.SubscriberIndexRefreshSeconds);
        }

        this.Remember(topic, hasSubscribers: true, TimeSpan.FromSeconds(this.options.SubscriberIndexRefreshSeconds));

        return true;
    }

    /// <summary>
    /// Guarda la respuesta de una confirmación hasta que vence.
    /// </summary>
    /// <remarks>
    /// El «sí» también se guarda, hasta el siguiente refresco, para que un topic que la lista reporta mal, o una API de
    /// administración caída, no cueste una consulta en cada publicación. Equivocarse con un «sí» solo publica de más.
    /// </remarks>
    private void Remember(string topic, bool hasSubscribers, TimeSpan duration)
    {
        this.confirmations[topic] = new Confirmation(hasSubscribers, this.clock.GetUtcNow().Add(duration));
    }

    /// <summary>
    /// Olvida los «sí» (valen hasta el refresco) y los ceros de los topics que la lista nueva ya no trae con cero.
    /// </summary>
    private void ForgetConfirmationsContradictedBy(Dictionary<string, int> counts)
    {
        foreach (var confirmation in this.confirmations)
        {
            if (confirmation.Value.HasSubscribers || !counts.TryGetValue(confirmation.Key, out var count) || count > 0)
            {
                this.confirmations.TryRemove(confirmation);
            }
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

        logger.Log(level, "Service Bus topics read: {Total} in the namespace; {Own} of this microservice, {WithSubscribers} with subscribers and {WithoutSubscribers} without (their events are not published once each topic confirms it).", counts.Count, own.Count, ownWithSubscribers, own.Count - ownWithSubscribers);
    }

    /// <summary>
    /// La respuesta de una confirmación y hasta cuándo vale.
    /// </summary>
    private sealed record Confirmation(bool HasSubscribers, DateTimeOffset ExpiresAt);
}
