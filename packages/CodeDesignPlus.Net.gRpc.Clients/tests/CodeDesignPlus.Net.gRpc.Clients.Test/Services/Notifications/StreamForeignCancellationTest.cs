using System.Collections.Concurrent;
using CodeDesignPlus.Net.gRpc.Clients.Services.Notification;
using CodeDesignPlus.Net.gRpc.Clients.Services.Notifications;
using Grpc.Core;
using Moq;

namespace CodeDesignPlus.Net.gRpc.Clients.Test.Services.Notifications;

/// <summary>
/// Una cancelación que no pidió el servicio es un fallo del canal, no un apagado: se avisa y se reconecta. Antes cerraba
/// el canal para siempre, sin registro, y los avisos se quedaban encolados hasta reiniciar el pod (Kappali pendings/813).
/// </summary>
public class StreamForeignCancellationTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public StreamForeignCancellationTest()
    {
        StreamPump<NotifyAck>.ReconnectDelay = TimeSpan.FromMilliseconds(20);
        StreamPump<PushAck>.ReconnectDelay = TimeSpan.FromMilliseconds(20);
    }

    /// <summary>
    /// El aviso que se estaba escribiendo se reenvía al reconectar, una sola vez y antes que el siguiente.
    /// </summary>
    [Fact]
    public async Task NotifyAsync_WriteCancelledByOthers_ReconnectsAndDeliversEachNoticeOnce()
    {
        // Arrange
        var writer = new FailingOnceWriter<NotificationRequest>(expected: 2);

        await using var service = new InboxService(InboxClient(writer).Object, new RecordingLogger<InboxService>());

        // Act
        await service.NotifyAsync(new NotificationRequest { Id = "first" }, CancellationToken.None);
        await service.NotifyAsync(new NotificationRequest { Id = "second" }, CancellationToken.None);
        await writer.Completed.WaitAsync(Timeout);

        // Assert
        Assert.Equal(["first", "second"], writer.Written.Select(x => x.Id));
    }

    [Fact]
    public async Task PushToUserAsync_WriteCancelledByOthers_ReconnectsAndDeliversEachPushOnce()
    {
        // Arrange
        var writer = new FailingOnceWriter<LiveUserPush>(expected: 2);
        var client = new Mock<LiveChannel.LiveChannelClient>();
        client
            .Setup(x => x.PushToUser(It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => DuplexCall<LiveUserPush, PushAck>(writer));

        await using var service = new LiveChannelService(client.Object, new RecordingLogger<LiveChannelService>());

        // Act
        await service.PushToUserAsync(new LiveUserPush { EventName = "first" }, CancellationToken.None);
        await service.PushToUserAsync(new LiveUserPush { EventName = "second" }, CancellationToken.None);
        await writer.Completed.WaitAsync(Timeout);

        // Assert
        Assert.Equal(["first", "second"], writer.Written.Select(x => x.EventName));
    }

    [Fact]
    public async Task NotifyAsync_WriteCancelledByOthers_LogsAWarningWithTheChannel()
    {
        // Arrange
        var logger = new RecordingLogger<InboxService>();
        var writer = new FailingOnceWriter<NotificationRequest>(expected: 1);

        await using var service = new InboxService(InboxClient(writer).Object, logger);

        // Act
        await service.NotifyAsync(new NotificationRequest { Id = "first" }, CancellationToken.None);
        await writer.Completed.WaitAsync(Timeout);

        // Assert
        var (level, message) = Assert.Single(logger.Entries);
        Assert.True(level == LogLevel.Warning && message.Contains("Inbox"), $"{level}: {message}");
    }

    /// <summary>
    /// Con el token propio cancelado, la misma excepción es el apagado: el bucle termina sin registrar nada.
    /// </summary>
    [Fact]
    public async Task RunAsync_OwnTokenCancelled_EndsWithoutLogging()
    {
        // Arrange
        var logger = new RecordingLogger<InboxService>();
        var pump = new StreamPump<NotifyAck>(logger, "Inbox", ack => (ack.Success, ack.Message));
        var channel = System.Threading.Channels.Channel.CreateUnbounded<NotificationRequest>();
        var writer = new FailingOnceWriter<NotificationRequest>(expected: 1);

        using var cts = new CancellationTokenSource();

        var running = pump.RunAsync(channel.Reader, _ => DuplexCall<NotificationRequest, NotifyAck>(writer), cts.Token);

        // Act
        await cts.CancelAsync();
        await running.WaitAsync(Timeout);

        // Assert
        Assert.Empty(logger.Entries);
    }

    private static Mock<Inbox.InboxClient> InboxClient(IClientStreamWriter<NotificationRequest> writer)
    {
        var client = new Mock<Inbox.InboxClient>();
        client
            .Setup(x => x.Notify(It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => DuplexCall<NotificationRequest, NotifyAck>(writer));

        return client;
    }

    private static AsyncDuplexStreamingCall<TRequest, TResponse> DuplexCall<TRequest, TResponse>(IClientStreamWriter<TRequest> writer) =>
        new(writer, new IdleReader<TResponse>(), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });

    /// <summary>
    /// La primera escritura la cancela algo ajeno al servicio, cuyo token sigue vivo; las demás llegan.
    /// </summary>
    private sealed class FailingOnceWriter<T>(int expected) : IClientStreamWriter<T>
    {
        private readonly TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int attempts;

        public ConcurrentQueue<T> Written { get; } = new();

        public Task Completed => completed.Task;

        public WriteOptions? WriteOptions { get; set; }

        public Task CompleteAsync() => Task.CompletedTask;

        public Task WriteAsync(T message) => WriteAsync(message, CancellationToken.None);

        public Task WriteAsync(T message, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new TaskCanceledException("Cancelled by a dependency.");
            }

            Written.Enqueue(message);

            if (Written.Count == expected)
            {
                completed.TrySetResult();
            }

            return Task.CompletedTask;
        }
    }

    private sealed class IdleReader<T> : IAsyncStreamReader<T>
    {
        public T Current => default!;

        public async Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);

            return false;
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}
