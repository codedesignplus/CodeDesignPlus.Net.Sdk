using CodeDesignPlus.Net.Core.Abstractions.Outbox;

namespace CodeDesignPlus.Net.PubSub.Abstractions;

/// <summary>
/// Un transporte que sabe enviar un evento ya serializado, que es lo que guarda la bandeja de salida (pendings/245).
/// </summary>
/// <remarks>
/// Lo implementa <c>CodeDesignPlus.Net.ServiceBus</c>. Con un transporte que no lo implementa, los eventos se publican
/// directo y la bandeja no se usa.
/// </remarks>
public interface IOutboxTransport
{
    /// <summary>
    /// Envía el mensaje a su destino, con el mismo identificador y el mismo cuerpo con que se encoló.
    /// </summary>
    /// <param name="message">El mensaje de la bandeja.</param>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>La tarea.</returns>
    Task SendAsync(OutboxMessage message, CancellationToken cancellationToken);

    /// <summary>
    /// Envía varios mensajes de una vez y dice cuáles no salieron (pendings/794).
    /// </summary>
    /// <remarks>
    /// Un transporte que sabe enviar en lote lo implementa; si no, se envían uno a uno con <see cref="SendAsync"/>. Un
    /// fallo de un mensaje no detiene a los demás: cada uno cuenta su intento por separado.
    /// </remarks>
    /// <param name="messages">Los mensajes de la bandeja, normalmente del mismo destino.</param>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>Los mensajes que no se enviaron, cada uno con su error; vacía si salieron todos.</returns>
    async Task<IReadOnlyList<OutboxSendFailure>> SendBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var failures = new List<OutboxSendFailure>();

        foreach (var message in messages)
        {
            try
            {
                await this.SendAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failures.Add(new OutboxSendFailure(message, exception));
            }
        }

        return failures;
    }
}
