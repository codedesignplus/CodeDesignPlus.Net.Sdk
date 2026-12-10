using System.Collections.Concurrent;
using CodeDesignPlus.Net.Core.Abstractions.Outbox;

namespace CodeDesignPlus.Net.PubSub.Test.Helpers.Services;

/// <summary>
/// Un transporte que solo sabe enviar de a uno, como uno que no implementa el envío en lote: el despachador cae al envío
/// uno a uno (pendings/794).
/// </summary>
/// <param name="send">Qué hace con cada mensaje; sin valor, lo da por enviado.</param>
public sealed class SingleSendTransport(Func<OutboxMessage, Task>? send = null) : IOutboxTransport
{
    /// <summary>
    /// Lo que se le pidió enviar, en orden.
    /// </summary>
    public ConcurrentQueue<OutboxMessage> Sent { get; } = new();

    public async Task SendAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        this.Sent.Enqueue(message);

        if (send is not null)
        {
            await send(message);
        }
    }
}
