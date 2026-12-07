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

    private static readonly Meter Meter = new(MeterName);

    /// <summary>
    /// Los eventos que no se publicaron porque su destino no tiene suscriptores (pendings/794).
    /// </summary>
    public static readonly Counter<long> EventsSkipped = Meter.CreateCounter<long>(
        "codedesignplus.pubsub.events.skipped",
        unit: "{event}",
        description: "Events not published because their topic has no subscribers.");
}
