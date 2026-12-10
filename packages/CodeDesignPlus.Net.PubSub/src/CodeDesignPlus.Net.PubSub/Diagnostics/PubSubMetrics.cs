using System.Diagnostics.Metrics;

namespace CodeDesignPlus.Net.PubSub.Diagnostics;

/// <summary>
/// Las métricas de la publicación de eventos.
/// </summary>
public static class PubSubMetrics
{
    /// <summary>
    /// El nombre del medidor, el que hay que agregar al proveedor de métricas de OpenTelemetry.
    /// </summary>
    public const string MeterName = "CodeDesignPlus.Net.PubSub";

    /// <summary>
    /// El nombre de la métrica de los pendientes de la bandeja de salida (pendings/794).
    /// </summary>
    public const string OutboxPendingName = "codedesignplus.outbox.pending";

    /// <summary>
    /// El nombre de la métrica de la antigüedad, en segundos, del pendiente más viejo de la bandeja (pendings/794).
    /// </summary>
    public const string OutboxOldestPendingAgeName = "codedesignplus.outbox.oldest_pending_age";

    /// <summary>
    /// El nombre de la métrica de los mensajes de la bandeja que agotaron sus intentos (pendings/794).
    /// </summary>
    public const string OutboxFailedName = "codedesignplus.outbox.failed";

    private static readonly Meter Meter = new(MeterName);

    private static OutboxStatsSample outboxStats;
    private static int outboxInstrumentsCreated;

    /// <summary>
    /// Los eventos que no se publicaron porque su destino no tiene suscriptores (pendings/794).
    /// </summary>
    public static readonly Counter<long> EventsSkipped = Meter.CreateCounter<long>(
        "codedesignplus.pubsub.events.skipped",
        unit: "{event}",
        description: "Events not published because their topic has no subscribers.");

    /// <summary>
    /// Las veces que la lista de destinos dijo que uno no tenía suscriptores y el destino, consultado solo, sí los tenía
    /// (pendings/794).
    /// </summary>
    /// <remarks>
    /// Cada una es un evento que, sin la confirmación, se habría descartado en silencio. Si sube, la lista del broker no es
    /// de fiar para ese destino.
    /// </remarks>
    public static readonly Counter<long> SubscriberIndexContradicted = Meter.CreateCounter<long>(
        "codedesignplus.pubsub.subscriber_index.contradicted",
        unit: "{topic}",
        description: "Times the topic list reported no subscribers and the topic itself had some.");

    /// <summary>
    /// Guarda la última lectura de la bandeja de salida, la que devolverán sus métricas, y la primera vez crea las métricas
    /// (pendings/794).
    /// </summary>
    /// <remarks>
    /// Las métricas se crean con la primera lectura y no antes: un proceso sin bandeja, o que todavía no la ha leído, no
    /// reporta ceros que una alerta tomaría por una bandeja vacía. Quien recoge las métricas solo lee este valor; la base la
    /// consulta el refresco periódico.
    /// </remarks>
    /// <param name="stats">La lectura.</param>
    internal static void RecordOutboxStats(OutboxStatsSample stats)
    {
        ArgumentNullException.ThrowIfNull(stats);

        Volatile.Write(ref outboxStats, stats);

        if (Interlocked.Exchange(ref outboxInstrumentsCreated, 1) == 1)
        {
            return;
        }

        Meter.CreateObservableGauge(OutboxPendingName, () => Observe(x => x.Pending), unit: "{event}", description: "Outbox messages waiting to be sent, for the first time or for a retry.");
        Meter.CreateObservableGauge(OutboxOldestPendingAgeName, () => Observe(x => x.OldestPendingAgeSeconds), unit: "s", description: "Age of the oldest pending outbox message; 0 when there are none.");
        Meter.CreateObservableGauge(OutboxFailedName, () => Observe(x => x.Failed), unit: "{event}", description: "Outbox messages that exhausted their attempts and are no longer retried.");
    }

    /// <summary>
    /// El valor de una métrica de la bandeja según la última lectura.
    /// </summary>
    private static IEnumerable<Measurement<T>> Observe<T>(Func<OutboxStatsSample, T> value) where T : struct
    {
        var stats = Volatile.Read(ref outboxStats);

        return stats is null ? [] : [new Measurement<T>(value(stats))];
    }
}

/// <summary>
/// Una lectura de la bandeja de salida tal como la publican sus métricas (pendings/794).
/// </summary>
/// <param name="Pending">Cuántos mensajes esperan a ser enviados.</param>
/// <param name="OldestPendingAgeSeconds">Cuántos segundos lleva esperando el pendiente más viejo; cero si no hay.</param>
/// <param name="Failed">Cuántos mensajes agotaron sus intentos.</param>
internal sealed record OutboxStatsSample(long Pending, double OldestPendingAgeSeconds, long Failed);
