using System.Collections.Concurrent;
using CodeDesignPlus.Net.gRpc.Clients.Services.Notification;
using CodeDesignPlus.Net.gRpc.Clients.Services.Notifications;
using Grpc.Core;
using Moq;

namespace CodeDesignPlus.Net.gRpc.Clients.Test.Services.Notifications;

/// <summary>
/// Shutting a client down cancels its open stream, and gRPC reports that as <c>Cancelled</c>: it is the client leaving, not a
/// failure, so it is not logged as an error. Neither is a resolve the caller cancelled.
/// </summary>
public class StreamShutdownCancellationTest
{
    [Fact]
    public async Task DisposeAsync_NotificationStreamCancelledWhileWriting_DoesNotLogError()
    {
        // Arrange
        var logger = new RecordingLogger<NotificationService>();
        var writing = new TaskCompletionSource();
        var client = new Mock<Notifier.NotifierClient>();
        client
            .Setup(x => x.SendToUser(It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => DuplexCall<NotificationUserRequest, NotificationResponse>(new CancelledWriter<NotificationUserRequest>(writing)));

        var service = new NotificationService(client.Object, logger);

        await service.SendToUserAsync(new NotificationUserRequest(), CancellationToken.None);
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Act
        await service.DisposeAsync();

        // Assert
        Assert.DoesNotContain(logger.Entries, x => x.Level == LogLevel.Error);
    }

    [Fact]
    public async Task DisposeAsync_InboxStreamCancelledWhileWriting_DoesNotLogError()
    {
        // Arrange
        var logger = new RecordingLogger<InboxService>();
        var writing = new TaskCompletionSource();
        var client = new Mock<Inbox.InboxClient>();
        client
            .Setup(x => x.Notify(It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => DuplexCall<NotificationRequest, NotifyAck>(new CancelledWriter<NotificationRequest>(writing)));

        var service = new InboxService(client.Object, logger);

        await service.NotifyAsync(new NotificationRequest { Id = Guid.NewGuid().ToString() }, CancellationToken.None);
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Act
        await service.DisposeAsync();

        // Assert
        Assert.DoesNotContain(logger.Entries, x => x.Level == LogLevel.Error);
    }

    [Fact]
    public async Task ResolveAsync_CancelledByTheCaller_DoesNotLogAFailedResolve()
    {
        // Arrange
        var logger = new RecordingLogger<InboxService>();
        var client = new Mock<Inbox.InboxClient>();
        client
            .Setup(x => x.ResolveAsync(It.IsAny<ResolveRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Throws(new RpcException(new Status(StatusCode.Cancelled, "Call canceled by the client.")));

        await using var service = new InboxService(client.Object, logger);

        // Act
        await Assert.ThrowsAsync<RpcException>(() => service.ResolveAsync(new ResolveRequest { Tenant = Guid.NewGuid().ToString() }, new CancellationToken(canceled: true)));

        // Assert
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task ResolveAsync_CancelledWithTheCallerStillWaiting_LogsAFailedResolve()
    {
        // Arrange
        var logger = new RecordingLogger<InboxService>();
        var client = new Mock<Inbox.InboxClient>();
        client
            .Setup(x => x.ResolveAsync(It.IsAny<ResolveRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Throws(new RpcException(new Status(StatusCode.Cancelled, "Cancelled on the server.")));

        await using var service = new InboxService(client.Object, logger);

        // Act
        var accepted = await service.ResolveAsync(new ResolveRequest { Tenant = Guid.NewGuid().ToString() }, CancellationToken.None);

        // Assert
        Assert.Equal((false, LogLevel.Warning), (accepted, logger.Entries.Single().Level));
    }

    private static AsyncDuplexStreamingCall<TRequest, TResponse> DuplexCall<TRequest, TResponse>(IClientStreamWriter<TRequest> writer) =>
        new(writer, new IdleReader<TResponse>(), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });

    /// <summary>
    /// Blocks the write until the stream is cancelled and then fails the way gRPC does: with <c>Cancelled</c>.
    /// </summary>
    private sealed class CancelledWriter<T>(TaskCompletionSource writing) : IClientStreamWriter<T>
    {
        public WriteOptions? WriteOptions { get; set; }

        public Task CompleteAsync() => Task.CompletedTask;

        public Task WriteAsync(T message) => WriteAsync(message, CancellationToken.None);

        public async Task WriteAsync(T message, CancellationToken cancellationToken)
        {
            writing.TrySetResult();

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw new RpcException(new Status(StatusCode.Cancelled, "Call canceled by the client."));
            }
        }
    }

    private sealed class IdleReader<T> : IAsyncStreamReader<T>
    {
        public T Current => default!;

        public async Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);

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
