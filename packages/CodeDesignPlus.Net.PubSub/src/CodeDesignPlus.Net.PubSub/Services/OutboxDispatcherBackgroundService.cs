namespace CodeDesignPlus.Net.PubSub.Services;

/// <summary>
/// Envía al bus lo que espera en la bandeja de salida, lo reintenta con espera creciente si falla y deja como fallido, a
/// la vista, lo que agota sus intentos (pendings/245).
/// </summary>
/// <remarks>
/// Corre en cada réplica de cada entrypoint del micro. Reclama los mensajes por lotes antes de enviarlos, así que dos
/// réplicas no envían el mismo a la vez; si una muere a mitad, otra lo envía cuando vence el reclamo. Los del mismo
/// destino salen en un solo envío y lo enviado se borra (pendings/794). El envío es al menos una vez: si el proceso muere
/// después de enviar y antes de borrarlo, el mensaje sale dos veces con el mismo identificador, igual que cuando el bus
/// reintenta una entrega.
/// </remarks>
internal sealed class OutboxDispatcherBackgroundService(IOutboxSignal signal, IOptions<PubSubOptions> options, ILogger<OutboxDispatcherBackgroundService> logger, IOutboxStore store = null, IOutboxTransport transport = null) : BackgroundService
{
    /// <summary>
    /// El comienzo fijo del log de un mensaje que agotó sus intentos. La alerta de SigNoz lo busca: no se cambia.
    /// </summary>
    internal const string ExhaustedLogPrefix = "Outbox message exhausted";

    private readonly string owner = $"{Environment.MachineName}/{Guid.NewGuid():N}";

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (store is null || transport is null)
        {
            logger.LogWarning("The outbox dispatcher is not running: there is no {Store} or no {Transport}.", nameof(IOutboxStore), nameof(IOutboxTransport));

            return;
        }

        var outbox = options.Value.Outbox;

        await this.EnsureIndexesAsync(stoppingToken).ConfigureAwait(false);

        logger.LogInformation("Outbox dispatcher {Owner} started.", this.owner);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await this.DispatchPendingAsync(stoppingToken).ConfigureAwait(false);

                await signal.WaitAsync(TimeSpan.FromSeconds(outbox.PollingIntervalSeconds), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The outbox dispatcher could not read the outbox.");

                await Task.Delay(TimeSpan.FromSeconds(outbox.PollingIntervalSeconds), stoppingToken).ConfigureAwait(false);
            }
        }

        logger.LogInformation("Outbox dispatcher {Owner} stopped.", this.owner);
    }

    /// <summary>
    /// Envía por lotes los pendientes que ya toca enviar, hasta que no quede ninguno.
    /// </summary>
    /// <param name="stoppingToken">El token de parada del proceso.</param>
    /// <returns>Cuántos mensajes reclamó.</returns>
    internal async Task<int> DispatchPendingAsync(CancellationToken stoppingToken)
    {
        var outbox = options.Value.Outbox;
        var lease = Duration.FromSeconds(outbox.LeaseSeconds);
        var count = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            var messages = await store.LeaseBatchAsync(this.owner, (int)outbox.BatchSize, lease, stoppingToken).ConfigureAwait(false);

            if (messages.Count == 0)
            {
                break;
            }

            count += messages.Count;

            await this.DispatchAsync(messages, stoppingToken).ConfigureAwait(false);
        }

        return count;
    }

    /// <summary>
    /// Envía un lote reclamado, un envío por destino, borra lo que salió y anota lo que falló.
    /// </summary>
    private async Task DispatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken stoppingToken)
    {
        var sent = new List<Guid>();
        var failures = new List<OutboxSendFailure>();

        try
        {
            foreach (var topic in messages.GroupBy(x => x.Topic))
            {
                IReadOnlyList<OutboxMessage> group = [.. topic];
                var failed = await this.SendAsync(group, stoppingToken).ConfigureAwait(false);
                var failedIds = failed.Select(x => x.Message.Id).ToHashSet();

                failures.AddRange(failed);
                sent.AddRange(group.Where(x => !failedIds.Contains(x.Id)).Select(x => x.Id));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // El proceso se apaga: lo que ya salió se borra para no repetirlo; lo demás queda reclamado y otra réplica lo
            // envía cuando vence el reclamo.
            await this.DeleteSentOnShutdownAsync(sent).ConfigureAwait(false);

            throw;
        }

        // Si borrarlos falla, el reclamo vence y se vuelven a enviar: duplicados con el mismo identificador, nunca una
        // pérdida. Por eso no cuenta como intento fallido.
        await store.DeleteSentAsync(sent, stoppingToken).ConfigureAwait(false);

        foreach (var failure in failures)
        {
            await this.MarkFailedAsync(failure.Message, failure.Exception, failure.Permanent, stoppingToken).ConfigureAwait(false);
        }

        logger.LogDebug("Outbox dispatcher {Owner} sent {Sent} message(s); {Failed} failed.", this.owner, sent.Count, failures.Count);
    }

    /// <summary>
    /// Envía los mensajes de un destino con su plazo. Si el transporte falla entero, cada mensaje cuenta el fallo.
    /// </summary>
    private async Task<IReadOnlyList<OutboxSendFailure>> SendAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken stoppingToken)
    {
        IReadOnlyList<OutboxSendFailure> failures;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

            timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.PublishTimeoutSeconds));

            failures = await transport.SendBatchAsync(messages, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return [.. messages.Select(x => new OutboxSendFailure(x, exception))];
        }

        // Un transporte que no lanza al apagarse devuelve los mensajes como fallidos: no se anotan como intento.
        stoppingToken.ThrowIfCancellationRequested();

        return failures;
    }

    /// <summary>
    /// Borra lo que ya salió cuando el proceso se apaga, con un plazo propio porque el de parada ya venció. Si no lo
    /// logra, lo enviado sale otra vez al vencer el reclamo.
    /// </summary>
    private async Task DeleteSentOnShutdownAsync(IReadOnlyList<Guid> sent)
    {
        if (sent.Count == 0)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(options.Value.PublishTimeoutSeconds));

            await store.DeleteSentAsync(sent, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Outbox dispatcher {Owner} could not delete {Count} sent message(s) while stopping; they will be sent again.", this.owner, sent.Count);
        }
    }

    /// <summary>
    /// Anota un envío fallido: lo programa para más tarde con espera creciente o, si agotó los intentos o el fallo es
    /// permanente, lo deja como fallido y lo registra con el mensaje fijo de la alerta.
    /// </summary>
    /// <remarks>
    /// Un fallo permanente (un cuerpo que no cabe en el bus) daría lo mismo en cada intento: reintentarlo solo retrasaba
    /// horas la alerta (Kappali pendings/748).
    /// </remarks>
    private async Task MarkFailedAsync(OutboxMessage message, Exception exception, bool permanent, CancellationToken stoppingToken)
    {
        var outbox = options.Value.Outbox;
        var attempts = message.Attempts + 1;

        if (permanent || attempts >= outbox.MaxAttempts)
        {
            await store.MarkFailedAsync(message.Id, exception.Message, null, stoppingToken).ConfigureAwait(false);

            logger.LogError(exception, ExhaustedLogPrefix + ": {EventName} {EventId} of aggregate {AggregateId} to {Topic} failed {Attempts} attempts and will not be retried.", message.EventName, message.Id, message.AggregateId, message.Topic, attempts);

            return;
        }

        var delay = RetryDelay(attempts, outbox);

        await store.MarkFailedAsync(message.Id, exception.Message, SystemClock.Instance.GetCurrentInstant() + delay, stoppingToken).ConfigureAwait(false);

        logger.LogWarning(exception, "Outbox message {EventName} {EventId} to {Topic} failed attempt {Attempts}/{MaxAttempts}; retrying in {Delay}.", message.EventName, message.Id, message.Topic, attempts, outbox.MaxAttempts, delay);
    }

    /// <summary>
    /// La espera antes del reintento: la inicial, duplicada en cada fallo, hasta la máxima.
    /// </summary>
    /// <param name="attempts">Cuántos envíos fallidos lleva, contando el último.</param>
    /// <param name="outbox">Las opciones de la bandeja.</param>
    /// <returns>La espera.</returns>
    internal static Duration RetryDelay(int attempts, OutboxOptions outbox)
    {
        var seconds = outbox.InitialRetryDelaySeconds * Math.Pow(2, Math.Min(attempts - 1, 30));

        return Duration.FromSeconds(Math.Min(seconds, outbox.MaxRetryDelaySeconds));
    }

    /// <summary>
    /// Crea el índice de la bandeja. Si falla, el despachador sigue: sin índice se envía igual, solo más despacio.
    /// </summary>
    private async Task EnsureIndexesAsync(CancellationToken stoppingToken)
    {
        try
        {
            await store.EnsureIndexesAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Could not create the outbox indexes.");
        }
    }
}
