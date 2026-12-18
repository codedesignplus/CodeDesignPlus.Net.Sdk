namespace CodeDesignPlus.Net.ServiceBus.Diagnostics;

/// <summary>
/// Listens to the event source of the AMQP transport used by Azure Service Bus.
/// </summary>
/// <remarks>
/// <c>AzureEventSourceListener</c> solo se suscribe a las fuentes que llevan el rasgo <c>AzureEventSource</c>, y la de
/// <c>Microsoft.Azure.Amqp</c> no lo lleva: sin este oyente no se verían la apertura de la conexión, de la sesión y de
/// los enlaces, ni sus cierres.
/// </remarks>
internal sealed class AmqpEventListener : EventListener
{
    /// <summary>
    /// Name of the event source of <c>Microsoft.Azure.Amqp</c>.
    /// </summary>
    public const string EventSourceName = "Microsoft-Azure-Amqp";

    // Los inicializadores corren antes que el constructor base, que ya avisa de las fuentes existentes: hasta que
    // este constructor termina, las fuentes se apartan aquí y se habilitan al final.
    private readonly List<EventSource> pending = [];
    private readonly Lock sync = new();
    private readonly Action<EventWrittenEventArgs> onEvent;
    private readonly EventLevel level;
    private bool initialized;

    /// <summary>
    /// Initializes a new instance of the <see cref="AmqpEventListener"/> class.
    /// </summary>
    /// <param name="onEvent">The callback that receives each event.</param>
    /// <param name="level">The level from which the events are received.</param>
    public AmqpEventListener(Action<EventWrittenEventArgs> onEvent, EventLevel level)
    {
        ArgumentNullException.ThrowIfNull(onEvent);

        this.onEvent = onEvent;
        this.level = level;

        lock (this.sync)
        {
            this.initialized = true;

            foreach (var eventSource in this.pending)
            {
                this.EnableEvents(eventSource, this.level);
            }

            this.pending.Clear();
        }
    }

    /// <summary>
    /// Enables the AMQP event source when it is created.
    /// </summary>
    /// <param name="eventSource">The event source that was created.</param>
    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        base.OnEventSourceCreated(eventSource);

        if (eventSource.Name != EventSourceName)
        {
            return;
        }

        lock (this.sync)
        {
            if (!this.initialized)
            {
                this.pending.Add(eventSource);

                return;
            }
        }

        this.EnableEvents(eventSource, this.level);
    }

    /// <summary>
    /// Forwards the event to the callback.
    /// </summary>
    /// <param name="eventData">The event that was written.</param>
    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventSource.Name != EventSourceName)
        {
            return;
        }

        this.onEvent(eventData);
    }
}
