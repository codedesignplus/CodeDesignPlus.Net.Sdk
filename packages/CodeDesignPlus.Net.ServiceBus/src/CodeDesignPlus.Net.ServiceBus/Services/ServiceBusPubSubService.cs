using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.Observability.Abstractions;

namespace CodeDesignPlus.Net.ServiceBus.Services;

/// <summary>
/// Service to publish and subscribe to domain events using Azure Service Bus topics and subscriptions.
/// </summary>
public class ServiceBusPubSubService : IServiceBusPubSub
{
    /// <summary>
    /// Largest payload the Standard tier accepts for a single message, in bytes.
    /// </summary>
    public const int MaxMessageSizeBytes = 256 * 1024;

    /// <summary>
    /// Reason recorded on a message dead-lettered because the handler rejected it on business grounds.
    /// </summary>
    public const string ReasonBusinessError = "BusinessError";

    /// <summary>
    /// Reason recorded on a message dead-lettered because it exhausted its retries.
    /// </summary>
    public const string ReasonMaxRetriesExceeded = "MaxRetriesExceeded";

    private readonly ILogger<ServiceBusPubSubService> logger;
    private readonly IServiceProvider serviceProvider;
    private readonly IDomainEventResolver domainEventResolverService;
    private readonly IServiceBusClientProvider clientProvider;
    private readonly ISubscriptionNameResolver subscriptionNameResolver;
    private readonly IEntityProvisioner entityProvisioner;
    private readonly CoreOptions coreOptions;
    private readonly ServiceBusOptions serviceBusOptions;
    private readonly IActivityService activityService;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceBusPubSubService"/> class.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="serviceProvider">The service provider.</param>
    /// <param name="domainEventResolverService">The domain event resolver service.</param>
    /// <param name="clientProvider">The Azure Service Bus client provider.</param>
    /// <param name="subscriptionNameResolver">The subscription name resolver.</param>
    /// <param name="entityProvisioner">The entity provisioner.</param>
    /// <param name="coreOptions">The core options.</param>
    /// <param name="serviceBusOptions">The Azure Service Bus options.</param>
    /// <param name="activityService">The activity service for distributed tracing (optional).</param>
    public ServiceBusPubSubService(ILogger<ServiceBusPubSubService> logger, IServiceProvider serviceProvider, IDomainEventResolver domainEventResolverService, IServiceBusClientProvider clientProvider, ISubscriptionNameResolver subscriptionNameResolver, IEntityProvisioner entityProvisioner, IOptions<CoreOptions> coreOptions, IOptions<ServiceBusOptions> serviceBusOptions, IActivityService activityService = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(domainEventResolverService);
        ArgumentNullException.ThrowIfNull(clientProvider);
        ArgumentNullException.ThrowIfNull(subscriptionNameResolver);
        ArgumentNullException.ThrowIfNull(entityProvisioner);
        ArgumentNullException.ThrowIfNull(coreOptions);
        ArgumentNullException.ThrowIfNull(serviceBusOptions);

        this.logger = logger;
        this.serviceProvider = serviceProvider;
        this.domainEventResolverService = domainEventResolverService;
        this.clientProvider = clientProvider;
        this.subscriptionNameResolver = subscriptionNameResolver;
        this.entityProvisioner = entityProvisioner;
        this.coreOptions = coreOptions.Value;
        this.serviceBusOptions = serviceBusOptions.Value;
        this.activityService = activityService;

        this.logger.LogInformation("ServiceBusPubSubService initialized.");
    }

    /// <summary>
    /// Publishes a domain event asynchronously.
    /// </summary>
    /// <param name="event">The domain event to publish.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous publish operation.</returns>
    public Task PublishAsync(IDomainEvent @event, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(@event);

        this.logger.LogInformation("Publishing event: {TEvent}.", @event.GetType().Name);

        return this.PrivatePublishAsync(@event, cancellationToken);
    }

    /// <summary>
    /// Publishes a list of domain events asynchronously.
    /// </summary>
    /// <param name="event">The list of domain events to publish.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous publish operation.</returns>
    public Task PublishAsync(IReadOnlyList<IDomainEvent> @event, CancellationToken cancellationToken)
    {
        var tasks = @event.Select(x => this.PublishAsync(x, cancellationToken));

        return Task.WhenAll(tasks);
    }

    /// <summary>
    /// Envía un mensaje de la bandeja de salida a su topic, con el identificador y el cuerpo con que se encoló.
    /// </summary>
    /// <param name="message">El mensaje de la bandeja.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous send operation.</returns>
    /// <exception cref="ServiceBusPubSubException">The body exceeds the size accepted by Azure Service Bus.</exception>
    public async Task SendAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var activity = this.StartOutboxActivity(message);

        await this.SendAsync(message.Topic, message.EventName, message.Id, message.AggregateId, Encoding.UTF8.GetBytes(message.Body), activity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Envía mensajes de la bandeja en lotes de Service Bus, uno o varios por topic, con el identificador y el cuerpo con
    /// que se encolaron (pendings/794).
    /// </summary>
    /// <remarks>
    /// Un lote que no cabe en el tamaño que admite Service Bus se parte en varios. Si un envío falla, fallan los mensajes de
    /// ese lote y los demás siguen; un mensaje que no cabe ni solo en un lote falla por su cuenta. Ese fallo, y el de un cuerpo que pasa
    /// de <see cref="MaxMessageSizeBytes"/>, va marcado como permanente: reintentarlo no lo haría caber. Cada mensaje conserva su
    /// span de publicación, colgado de la traza con la que se encoló.
    /// </remarks>
    /// <param name="messages">Los mensajes de la bandeja.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>Los mensajes que no se enviaron, cada uno con su error; vacía si salieron todos.</returns>
    public async Task<IReadOnlyList<OutboxSendFailure>> SendBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var failures = new List<OutboxSendFailure>();

        foreach (var topic in messages.GroupBy(x => x.Topic))
        {
            failures.AddRange(await this.SendTopicBatchAsync(topic.Key, [.. topic], cancellationToken).ConfigureAwait(false));
        }

        return failures;
    }

    /// <summary>
    /// Envía en lotes los mensajes de un topic y devuelve los que no salieron.
    /// </summary>
    private async Task<List<OutboxSendFailure>> SendTopicBatchAsync(string topic, IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken)
    {
        var failures = new List<OutboxSendFailure>();
        var resolved = new HashSet<Guid>();
        var inBatch = new List<(OutboxMessage Message, Activity Activity)>();
        ServiceBusMessageBatch batch = null;

        // Permanente es lo que daría igual en cada intento: el cuerpo no cabe en Service Bus (Kappali pendings/748).
        void Fail(OutboxMessage message, Activity activity, Exception exception, bool permanent = false)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.Stop();

            failures.Add(new OutboxSendFailure(message, exception) { Permanent = permanent });
            resolved.Add(message.Id);
        }

        async Task FlushAsync(ServiceBusSender sender)
        {
            try
            {
                await sender.SendMessagesAsync(batch, cancellationToken).ConfigureAwait(false);

                foreach (var (message, activity) in inBatch)
                {
                    activity?.SetStatus(ActivityStatusCode.Ok);
                    activity?.Stop();

                    resolved.Add(message.Id);
                }

                this.logger.LogInformation("{Count} outbox message(s) published to {Topic}.", inBatch.Count, topic);
            }
            catch (Exception exception)
            {
                foreach (var (message, activity) in inBatch)
                {
                    Fail(message, activity, exception);
                }
            }

            inBatch.Clear();
            batch.Dispose();
            batch = null;
        }

        try
        {
            await this.entityProvisioner.EnsureTopicAsync(topic, cancellationToken).ConfigureAwait(false);

            var sender = this.clientProvider.GetSender(topic);

            foreach (var message in messages)
            {
                var activity = this.StartOutboxActivity(message);
                var body = Encoding.UTF8.GetBytes(message.Body);

                AddProducerTags(activity, topic, message.EventName, message.Id, message.AggregateId);

                if (body.Length > MaxMessageSizeBytes)
                {
                    Fail(message, activity, TooLarge(message.EventName, body.Length), permanent: true);

                    continue;
                }

                var serviceBusMessage = this.CreateMessage(message.EventName, message.Id, body, activity);

                batch ??= await sender.CreateMessageBatchAsync(cancellationToken).ConfigureAwait(false);

                if (!batch.TryAddMessage(serviceBusMessage) && batch.Count > 0)
                {
                    // El lote está lleno: sale el que hay y el mensaje abre uno nuevo.
                    await FlushAsync(sender).ConfigureAwait(false);

                    batch = await sender.CreateMessageBatchAsync(cancellationToken).ConfigureAwait(false);

                    if (!batch.TryAddMessage(serviceBusMessage))
                    {
                        Fail(message, activity, DoesNotFit(message.EventName, body.Length), permanent: true);

                        continue;
                    }
                }
                else if (batch.Count == 0)
                {
                    // Ni solo cabe: el cuerpo más las propiedades pasan del máximo del lote.
                    Fail(message, activity, DoesNotFit(message.EventName, body.Length), permanent: true);

                    continue;
                }

                inBatch.Add((message, activity));
            }

            if (batch is not null && batch.Count > 0)
            {
                await FlushAsync(sender).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            // No se pudo crear el topic, pedir el emisor o abrir un lote: lo que no salió ni falló ya, falla con este error.
            foreach (var (message, activity) in inBatch)
            {
                Fail(message, activity, exception);
            }

            foreach (var message in messages.Where(x => !resolved.Contains(x.Id)))
            {
                Fail(message, null, exception);
            }
        }
        finally
        {
            batch?.Dispose();
        }

        return failures;
    }

    /// <summary>
    /// Abre el span de publicación de un mensaje de la bandeja, colgado de la traza con la que se encoló.
    /// </summary>
    private Activity StartOutboxActivity(OutboxMessage message)
    {
        var parentContext = this.activityService?.ExtractFromHeaders(message.Headers.ToDictionary(x => x.Key, x => (object)x.Value));

        return this.activityService?.StartActivity($"publish {message.Topic}", ActivityKind.Producer, parentContext);
    }

    /// <summary>
    /// Publishes a domain event to its topic.
    /// </summary>
    /// <param name="event">The domain event to publish.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous publish operation.</returns>
    private async Task PrivatePublishAsync(IDomainEvent @event, CancellationToken cancellationToken)
    {
        var topic = this.domainEventResolverService.GetKeyDomainEvent(@event.GetType());

        var activity = this.activityService?.StartActivity($"publish {topic}", ActivityKind.Producer);

        this.activityService?.Inject(activity, @event);

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(@event));

        await this.SendAsync(topic, @event.GetType().Name, @event.EventId, @event.AggregateId, body, activity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a serialized event to its topic, creating the topic if it does not exist.
    /// </summary>
    /// <param name="topic">The topic of the event.</param>
    /// <param name="eventName">The name of the event class.</param>
    /// <param name="eventId">The identifier of the event, used as the message identifier.</param>
    /// <param name="aggregateId">The aggregate that raised the event.</param>
    /// <param name="body">The serialized event.</param>
    /// <param name="activity">The producer activity, if diagnostics are enabled.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous send operation.</returns>
    private async Task SendAsync(string topic, string eventName, Guid eventId, Guid aggregateId, byte[] body, Activity activity, CancellationToken cancellationToken)
    {
        AddProducerTags(activity, topic, eventName, eventId, aggregateId);

        // Standard corta en 256 KB y devuelve un error generico del transporte. Se comprueba antes para que el
        // mensaje diga que evento fue y cuanto ocupaba, que es lo unico accionable.
        if (body.Length > MaxMessageSizeBytes)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Message too large");
            activity?.Stop();

            throw TooLarge(eventName, body.Length);
        }

        try
        {
            await this.entityProvisioner.EnsureTopicAsync(topic, cancellationToken).ConfigureAwait(false);

            var message = this.CreateMessage(eventName, eventId, body, activity);

            await this.clientProvider.GetSender(topic).SendMessageAsync(message, cancellationToken).ConfigureAwait(false);

            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);

            throw;
        }
        finally
        {
            activity?.Stop();
        }

        this.logger.LogInformation("Event {TEvent} published", eventName);
    }

    /// <summary>
    /// Pone en el span de publicación el destino y la identidad del evento.
    /// </summary>
    private static void AddProducerTags(Activity activity, string topic, string eventName, Guid eventId, Guid aggregateId)
    {
        activity?.AddTag("messaging.system", "servicebus");
        activity?.AddTag("messaging.operation.type", "publish");
        activity?.AddTag("messaging.destination.name", topic);
        activity?.AddTag("event.type", eventName);
        activity?.AddTag("event.id", eventId.ToString());
        activity?.AddTag("event.aggregate_id", aggregateId.ToString());
    }

    /// <summary>
    /// Arma el mensaje de Service Bus de un evento serializado, con las cabeceras de la traza y del origen.
    /// </summary>
    private ServiceBusMessage CreateMessage(string eventName, Guid eventId, byte[] body, Activity activity)
    {
        var message = new ServiceBusMessage(body)
        {
            MessageId = eventId.ToString(),
            CorrelationId = Guid.NewGuid().ToString(),
            Subject = eventName,
            ContentType = "application/json"
        };

        var headers = new Dictionary<string, object>();
        this.activityService?.InjectToHeaders(activity, headers);

        foreach (var header in headers)
            message.ApplicationProperties[header.Key] = header.Value;

        message.ApplicationProperties["x-cdp-business"] = this.coreOptions.Business;
        message.ApplicationProperties["x-cdp-microservice"] = this.coreOptions.AppName;

        return message;
    }

    /// <summary>
    /// El error de un evento que pasa del tamaño que admite Service Bus.
    /// </summary>
    private static ServiceBusPubSubException TooLarge(string eventName, int length) => new($"The event {eventName} serializes to {length} bytes and exceeds the {MaxMessageSizeBytes} bytes accepted by Azure Service Bus.");

    /// <summary>
    /// El error de un evento que, con sus propiedades, no cabe solo en un lote de Service Bus.
    /// </summary>
    private static ServiceBusPubSubException DoesNotFit(string eventName, int length) => new($"The event {eventName} ({length} bytes) does not fit alone in an Azure Service Bus batch.");

    /// <summary>
    /// Subscribes to a domain event asynchronously.
    /// </summary>
    /// <typeparam name="TEvent">The type of the domain event.</typeparam>
    /// <typeparam name="TEventHandler">The type of the event handler.</typeparam>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous subscribe operation.</returns>
    public async Task SubscribeAsync<TEvent, TEventHandler>(CancellationToken cancellationToken)
        where TEvent : IDomainEvent
        where TEventHandler : IEventHandler<TEvent>
    {
        var topic = this.domainEventResolverService.GetKeyDomainEvent<TEvent>();
        var subscription = this.subscriptionNameResolver.GetSubscriptionName(typeof(TEventHandler));

        await this.entityProvisioner.EnsureSubscriptionAsync(topic, subscription, cancellationToken).ConfigureAwait(false);

        var processor = this.clientProvider.GetProcessor(topic, subscription);

        processor.ProcessMessageAsync += this.ReceivedEventAsync<TEvent, TEventHandler>;
        processor.ProcessErrorAsync += arguments =>
        {
            this.logger.LogError(arguments.Exception, "Error on the {Source} of the subscription {Subscription} of the topic {Topic}.", arguments.ErrorSource, subscription, topic);

            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(cancellationToken).ConfigureAwait(false);

        this.logger.LogInformation("Subscribed to event: {TEvent} on subscription {Subscription} of topic {Topic}.", typeof(TEvent).Name, subscription, topic);
    }

    /// <summary>
    /// Processes the received event.
    /// </summary>
    /// <typeparam name="TEvent">The type of the domain event.</typeparam>
    /// <typeparam name="TEventHandler">The type of the event handler.</typeparam>
    /// <param name="arguments">The arguments of the received message.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async Task ReceivedEventAsync<TEvent, TEventHandler>(ProcessMessageEventArgs arguments)
        where TEvent : IDomainEvent
        where TEventHandler : IEventHandler<TEvent>
    {
        Activity activity = null;
        TEvent @event = default;

        var cancellationToken = arguments.CancellationToken;

        var topic = this.domainEventResolverService.GetKeyDomainEvent<TEvent>();
        var subscription = this.subscriptionNameResolver.GetSubscriptionName(typeof(TEventHandler));

        try
        {
            this.logger.LogDebug("Processing event: {TEvent}.", typeof(TEvent).Name);

            using var scope = this.serviceProvider.CreateScope();

            var context = scope.ServiceProvider.GetRequiredService<IEventContext>();

            @event = JsonSerializer.Deserialize<TEvent>(arguments.Message.Body.ToString());

            var parentContext = this.activityService?.Extract(@event);

            if (parentContext?.ActivityContext == default && arguments.Message.ApplicationProperties != null)
                parentContext = this.activityService?.ExtractFromHeaders(new Dictionary<string, object>(arguments.Message.ApplicationProperties));

            activity = this.activityService?.StartActivity($"consume {typeof(TEvent).Name}", ActivityKind.Consumer, parentContext);

            activity?.AddTag("messaging.system", "servicebus");
            activity?.AddTag("messaging.operation.type", "process");
            activity?.AddTag("messaging.destination.name", topic);
            activity?.AddTag("messaging.destination.subscription.name", subscription);
            activity?.AddTag("event.type", typeof(TEvent).Name);
            activity?.AddTag("event.id", @event.EventId.ToString());
            activity?.AddTag("event.aggregate_id", @event.AggregateId.ToString());

            if (@event is ITenant tenant && tenant.Tenant != Guid.Empty)
                activity?.AddTag(TenantTelemetry.IdKey, tenant.Tenant.ToString());

            context.SetCurrentDomainEvent(@event);

            await scope.ServiceProvider.InitializeEventScopeAsync(@event, cancellationToken).ConfigureAwait(false);

            var eventHandler = scope.ServiceProvider.GetRequiredService<TEventHandler>();

            await eventHandler.HandleAsync(@event, cancellationToken).ConfigureAwait(false);

            await arguments.CompleteMessageAsync(arguments.Message, cancellationToken).ConfigureAwait(false);

            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        catch (Exception exception)
        {
            await this.HandleFailureAsync<TEvent>(arguments, exception, activity, new FailedDelivery(topic, subscription, @event), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            activity?.Stop();
        }
    }

    /// <summary>
    /// Decides whether a failed message is retried or dead-lettered, and waits before retrying.
    /// </summary>
    /// <typeparam name="TEvent">The type of the domain event.</typeparam>
    /// <param name="arguments">The arguments of the received message.</param>
    /// <param name="exception">The exception raised while processing the message.</param>
    /// <param name="activity">The activity of the current consumption, if any.</param>
    /// <param name="delivery">Where the message came from and the event it carried, to say in the logs which one failed.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <remarks>
    /// Cada registro dice la suscripcion, el topico y el evento, y el scope le pone la copropiedad: sin eso, quien ve
    /// mensajes en el dead-letter no sabe de que topico ni de que copropiedad son (Kappali pendings/763).
    /// </remarks>
    private async Task HandleFailureAsync<TEvent>(ProcessMessageEventArgs arguments, Exception exception, Activity activity, FailedDelivery delivery, CancellationToken cancellationToken)
    {
        using var tenantScope = this.logger.BeginScope(TenantTelemetry.GetLogScope(delivery.Tenant));

        // Solo una regla de negocio rechaza igual en cada intento. Una CodeDesignPlusException de infraestructura
        // (un proveedor que no responde) sigue el camino del reintento con espera, como cualquier otro fallo.
        var isBusinessError = exception is CodeDesignPlusException { IsBusinessError: true };

        activity?.SetStatus(ActivityStatusCode.Error, exception.Message);

        if (isBusinessError)
            this.logger.LogWarning(exception, "Business error processing event: {TEvent} | {Message}. Sending to DLQ. Subscription {Subscription} of topic {Topic}, event {EventId}.", typeof(TEvent).Name, exception.Message, delivery.Subscription, delivery.Topic, delivery.EventId);
        else
            this.logger.LogError(exception, "Infrastructure error processing event: {TEvent} | {Message}. Subscription {Subscription} of topic {Topic}, event {EventId}.", typeof(TEvent).Name, exception.Message, delivery.Subscription, delivery.Topic, delivery.EventId);

        var deliveryCount = arguments.Message.DeliveryCount;
        var maxRetries = this.serviceBusOptions.MaxRetry;

        if (isBusinessError || deliveryCount >= maxRetries)
        {
            this.logger.LogError(
                "Event {TEvent} sent to DLQ. Reason: {Reason}. Delivery count: {DeliveryCount}/{MaxRetries}. Subscription {Subscription} of topic {Topic}, event {EventId}.",
                typeof(TEvent).Name,
                isBusinessError ? "Business error (non-retryable)" : "Max retries exceeded",
                deliveryCount,
                maxRetries,
                delivery.Subscription,
                delivery.Topic,
                delivery.EventId
            );

            await arguments.DeadLetterMessageAsync(
                arguments.Message,
                isBusinessError ? ReasonBusinessError : ReasonMaxRetriesExceeded,
                exception.Message,
                cancellationToken).ConfigureAwait(false);

            return;
        }

        var delay = this.GetRetryDelay(deliveryCount);

        this.logger.LogWarning(
            "Event {TEvent} will be retried in {Delay}. Delivery count: {DeliveryCount}/{MaxRetries}. Subscription {Subscription} of topic {Topic}, event {EventId}.",
            typeof(TEvent).Name,
            delay,
            deliveryCount + 1,
            maxRetries,
            delivery.Subscription,
            delivery.Topic,
            delivery.EventId
        );

        // La espera transcurre aqui, con el bloqueo del mensaje retenido y renovandose solo. Reprogramar una
        // copia y completar el original seria mas barato en concurrencia, pero completar y reprogramar no son
        // atomicos: una caida entre ambos pierde el evento.
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);

        await arguments.AbandonMessageAsync(arguments.Message, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Computes the exponential backoff applied before the next delivery.
    /// </summary>
    /// <param name="deliveryCount">The number of times the broker already delivered the message.</param>
    /// <returns>The delay to wait before abandoning the message.</returns>
    /// <remarks>
    /// Sin esta espera los reintentos se consumen en milisegundos y un fallo pasajero de un segundo agota las
    /// entregas antes de que el origen se recupere.
    /// </remarks>
    public TimeSpan GetRetryDelay(int deliveryCount)
    {
        var exponent = Math.Min(Math.Max(deliveryCount - 1, 0), 30);

        var delay = (double)this.serviceBusOptions.RetryIntervalMs * Math.Pow(2, exponent);

        var capped = Math.Min(delay, this.serviceBusOptions.MaxRetryIntervalMs);

        // Sin dispersion, todas las replicas que fallaron a la vez reintentan a la vez y vuelven a tumbar el
        // recurso que se estaba recuperando.
        var jitter = capped * 0.2 * Random.Shared.NextDouble();

        return TimeSpan.FromMilliseconds(capped + jitter);
    }

    /// <summary>
    /// Unsubscribes from a domain event asynchronously.
    /// </summary>
    /// <typeparam name="TEvent">The type of the domain event.</typeparam>
    /// <typeparam name="TEventHandler">The type of the event handler.</typeparam>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous unsubscribe operation.</returns>
    public async Task UnsubscribeAsync<TEvent, TEventHandler>(CancellationToken cancellationToken)
        where TEvent : IDomainEvent
        where TEventHandler : IEventHandler<TEvent>
    {
        var topic = this.domainEventResolverService.GetKeyDomainEvent<TEvent>();
        var subscription = this.subscriptionNameResolver.GetSubscriptionName(typeof(TEventHandler));

        var processor = this.clientProvider.FindProcessor(topic, subscription);

        if (processor is not null && processor.IsProcessing)
        {
            await processor.StopProcessingAsync(cancellationToken).ConfigureAwait(false);

            this.logger.LogInformation("Unsubscribed from event: {TEvent}.", typeof(TEvent).Name);
        }
    }
}
