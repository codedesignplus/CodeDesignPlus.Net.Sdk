using Microsoft.Extensions.Hosting;

namespace CodeDesignPlus.Net.ServiceBus.Services;

/// <summary>
/// Consulta los topics con suscripciones al arrancar y los refresca cada <see cref="ServiceBusOptions.SubscriberIndexRefreshSeconds"/> (pendings/794).
/// </summary>
/// <param name="index">El índice que se refresca.</param>
/// <param name="options">Las opciones de Service Bus.</param>
public sealed class TopicSubscriberIndexBackgroundService(TopicSubscriberIndex index, IOptions<ServiceBusOptions> options) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.SubscriberIndexRefreshSeconds));

        try
        {
            do
            {
                await index.RefreshAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // El micro se detiene.
        }
    }
}
