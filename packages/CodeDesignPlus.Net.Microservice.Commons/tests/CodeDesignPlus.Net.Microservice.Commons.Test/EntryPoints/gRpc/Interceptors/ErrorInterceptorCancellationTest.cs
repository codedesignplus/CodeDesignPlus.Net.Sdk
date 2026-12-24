using CodeDesignPlus.Net.Microservice.Commons.EntryPoints.gRpc.Interceptors;
using CodeDesignPlus.Net.Microservice.Commons.Test.Helpers;
using Grpc.Core;
using Moq;
using Moq.Protected;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.EntryPoints.gRpc.Interceptors;

/// <summary>
/// A call the caller cancelled is not an error: it was logged as «Error occurred during unary server call» each time a
/// service gave up on a call to ms-payments-grpc.
/// </summary>
public class ErrorInterceptorCancellationTest
{
    private readonly RecordingLogger<ErrorInterceptor> logger = new();
    private readonly ErrorInterceptor interceptor;

    public ErrorInterceptorCancellationTest()
    {
        interceptor = new ErrorInterceptor(logger);
    }

    [Fact]
    public async Task UnaryServerHandler_OperationCanceledWithTheCallCancelled_LogsInformationWithoutError()
    {
        // Arrange
        var context = Context(cancelled: true);

        // Act
        await Assert.ThrowsAsync<RpcException>(() => interceptor.UnaryServerHandler<object, object>(new object(), context, (_, _) => throw new OperationCanceledException()));

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    [Fact]
    public async Task UnaryServerHandler_OperationCanceledWithTheCallCancelled_AnswersCancelled()
    {
        // Arrange
        var context = Context(cancelled: true);

        // Act
        var exception = await Assert.ThrowsAsync<RpcException>(() => interceptor.UnaryServerHandler<object, object>(new object(), context, (_, _) => throw new TaskCanceledException()));

        // Assert
        Assert.Equal(StatusCode.Cancelled, exception.StatusCode);
    }

    [Fact]
    public async Task UnaryServerHandler_RpcCancelledWithTheCallCancelled_LogsInformationWithoutError()
    {
        // Arrange
        var context = Context(cancelled: true);

        // Act
        await Assert.ThrowsAsync<RpcException>(() => interceptor.UnaryServerHandler<object, object>(new object(), context, (_, _) => throw new RpcException(new Status(StatusCode.Cancelled, "Call canceled by the client."))));

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    [Fact]
    public async Task UnaryServerHandler_CallerDeadlineExpired_LogsWarningAndAnswersDeadlineExceeded()
    {
        // Arrange
        var context = Context(cancelled: true, deadline: DateTime.UtcNow.AddSeconds(-1));

        // Act
        var exception = await Assert.ThrowsAsync<RpcException>(() => interceptor.UnaryServerHandler<object, object>(new object(), context, (_, _) => throw new OperationCanceledException()));

        // Assert
        Assert.Equal((StatusCode.DeadlineExceeded, LogLevel.Warning), (exception.StatusCode, logger.Entries.Single().Level));
    }

    [Fact]
    public async Task UnaryServerHandler_InternalCancellationWithTheCallAlive_StillLogsError()
    {
        // Arrange
        var context = Context(cancelled: false);

        // Act
        var exception = await Assert.ThrowsAsync<RpcException>(() => interceptor.UnaryServerHandler<object, object>(new object(), context, (_, _) => throw new TaskCanceledException("An internal timeout.")));

        // Assert
        Assert.Equal((StatusCode.Internal, LogLevel.Error), (exception.StatusCode, logger.Entries.Single().Level));
    }

    [Fact]
    public async Task ClientStreamingServerHandler_OperationCanceledWithTheCallCancelled_LogsInformationWithoutError()
    {
        // Arrange
        var context = Context(cancelled: true);

        // Act
        await Assert.ThrowsAsync<RpcException>(() => interceptor.ClientStreamingServerHandler<object, object>(Mock.Of<IAsyncStreamReader<object>>(), context, (_, _) => throw new OperationCanceledException()));

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    [Fact]
    public async Task ServerStreamingServerHandler_OperationCanceledWithTheCallCancelled_LogsInformationWithoutError()
    {
        // Arrange
        var context = Context(cancelled: true);

        // Act
        await Assert.ThrowsAsync<RpcException>(() => interceptor.ServerStreamingServerHandler<object, object>(new object(), Mock.Of<IServerStreamWriter<object>>(), context, (_, _, _) => throw new OperationCanceledException()));

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    [Fact]
    public async Task DuplexStreamingServerHandler_OperationCanceledWithTheCallCancelled_LogsInformationWithoutError()
    {
        // Arrange
        var context = Context(cancelled: true);

        // Act
        await Assert.ThrowsAsync<RpcException>(() => interceptor.DuplexStreamingServerHandler<object, object>(Mock.Of<IAsyncStreamReader<object>>(), Mock.Of<IServerStreamWriter<object>>(), context, (_, _, _) => throw new OperationCanceledException()));

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    private static ServerCallContext Context(bool cancelled, DateTime? deadline = null)
    {
        var context = new Mock<ServerCallContext>();

        context.Protected().Setup<CancellationToken>("CancellationTokenCore").Returns(new CancellationToken(cancelled));
        context.Protected().Setup<DateTime>("DeadlineCore").Returns(deadline ?? DateTime.MaxValue);
        context.Protected().Setup<string>("MethodCore").Returns("/payments.Payments/GetPayout");

        return context.Object;
    }
}
