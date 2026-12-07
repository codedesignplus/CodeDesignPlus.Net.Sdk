using System.Collections.Concurrent;
using CodeDesignPlus.Net.Core.Abstractions.Outbox;

namespace CodeDesignPlus.Net.PubSub.Test.Helpers.Services;

/// <summary>
/// Un transporte que envía en lote y anota cada envío (pendings/794).
/// </summary>
/// <param name="send">Qué devuelve cada envío; sin valor, que salieron todos.</param>
public sealed class BatchSendTransport(Func<IReadOnlyList<OutboxMessage>, Task<IReadOnlyList<OutboxSendFailure>>>? send = null) : IOutboxTransport
{
    /// <summary>
    /// Cada envío en lote, con sus mensajes.
    /// </summary>
    public ConcurrentQueue<IReadOnlyList<OutboxMessage>> Batches { get; } = new();

    public Task SendAsync(OutboxMessage message, CancellationToken cancellationToken) => throw new InvalidOperationException("A batch transport must not send one by one.");

    public Task<IReadOnlyList<OutboxSendFailure>> SendBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken)
    {
        this.Batches.Enqueue(messages);

        return send is null ? Task.FromResult<IReadOnlyList<OutboxSendFailure>>([]) : send(messages);
    }
}
