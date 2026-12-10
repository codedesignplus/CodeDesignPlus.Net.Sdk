namespace CodeDesignPlus.Net.PubSub.Services;

/// <summary>
/// Lee cada cierto tiempo cómo está la bandeja de salida y lo deja para que lo publiquen sus métricas (pendings/794).
/// </summary>
/// <remarks>
/// Las métricas no consultan la base: devuelven lo que dejó la última lectura de este servicio. Corre en cada réplica y
/// todas leen la misma bandeja, así que reportan la misma cifra; las alertas toman el máximo por servicio. Si una lectura
/// falla, se avisa en el log y las métricas conservan la anterior.
/// </remarks>
internal sealed class OutboxStatsBackgroundService(IOptions<PubSubOptions> options, ILogger<OutboxStatsBackgroundService> logger, IOutboxStore store = null) : BackgroundService
{
    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.Outbox.StatsIntervalSeconds;

        if (store is null || interval == 0)
        {
            return;
        }

        // La primera lectura espera un intervalo: al arrancar, el despachador todavía puede estar creando el índice que la
        // hace barata.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(interval));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await this.RefreshAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // El proceso se apaga.
        }
    }

    /// <summary>
    /// Lee la bandeja y deja la lectura en las métricas. Si falla, lo avisa y deja la anterior.
    /// </summary>
    /// <param name="stoppingToken">El token de parada del proceso.</param>
    /// <returns>Si la lectura se hizo.</returns>
    internal async Task<bool> RefreshAsync(CancellationToken stoppingToken)
    {
        OutboxStats stats;

        try
        {
            stats = await store.GetStatsAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not read the outbox stats; the outbox metrics keep their last values.");

            return false;
        }

        var now = SystemClock.Instance.GetCurrentInstant();
        var age = stats.OldestPendingCreatedAt is { } oldest ? Math.Max(0, (now - oldest).TotalSeconds) : 0;

        PubSubMetrics.RecordOutboxStats(new OutboxStatsSample(stats.Pending, age, stats.Failed));

        return true;
    }
}
