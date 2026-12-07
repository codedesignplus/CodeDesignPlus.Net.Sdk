using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CodeDesignPlus.Net.ServiceBus.Services;

/// <summary>
/// El micro no está listo hasta que termina la primera consulta de los topics con suscripciones (pendings/794).
/// </summary>
/// <remarks>
/// Si esa consulta falla, el micro queda listo igual y publica todo: un fallo de la API de administración no debe
/// impedir un despliegue.
/// </remarks>
/// <param name="index">El índice de topics con suscripciones.</param>
public sealed class TopicSubscriberIndexHealthCheck(TopicSubscriberIndex index) : IHealthCheck
{
    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!index.Attempted)
            return Task.FromResult(HealthCheckResult.Unhealthy("Waiting for the first read of the topics with subscriptions."));

        return Task.FromResult(index.Known
            ? HealthCheckResult.Healthy("Events whose topic has no subscriptions are not published.")
            : HealthCheckResult.Healthy("The topics with subscriptions are unknown: every event is published."));
    }
}
