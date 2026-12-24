using CodeDesignPlus.Net.Core.Abstractions.Options;
using CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.Middlewares;
using CodeDesignPlus.Net.Microservice.Commons.Test.Helpers;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Moq;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.EntryPoints.Rest;

/// <summary>
/// A request the caller abandoned is not an error: it was logged as «An unhandled exception has occurred.» and fired the
/// alerts of ms-accounting-rest and ms-payments-grpc every time a browser left a page mid-GET.
/// </summary>
public class ExceptionMiddlewareCancellationTest
{
    private readonly RecordingLogger<ExceptionMiddleware> logger = new();

    [Fact]
    public async Task InvokeAsync_OperationCanceledWithTheRequestAborted_LogsInformationWithoutError()
    {
        // Arrange
        var context = AbortedContext();
        var middleware = CreateMiddleware(_ => throw new OperationCanceledException(context.RequestAborted));

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    [Fact]
    public async Task InvokeAsync_OperationCanceledWithTheRequestAborted_Answers499WithoutBody()
    {
        // Arrange
        var context = AbortedContext();
        var middleware = CreateMiddleware(_ => throw new TaskCanceledException());

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal((499, 0L), (context.Response.StatusCode, context.Response.Body.Length));
    }

    [Fact]
    public async Task InvokeAsync_RpcCancelledWithTheRequestAborted_LogsInformationWithoutError()
    {
        // Arrange
        var context = AbortedContext();
        var middleware = CreateMiddleware(_ => throw new RpcException(new Status(StatusCode.Cancelled, "Call canceled by the client.")));

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    [Fact]
    public async Task InvokeAsync_CancellationWrappedByADriverWithTheRequestAborted_LogsInformationWithoutError()
    {
        // Arrange
        var context = AbortedContext();
        var middleware = CreateMiddleware(_ => throw new InvalidOperationException("The driver gave up.", new OperationCanceledException()));

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal([LogLevel.Information], logger.Entries.Select(x => x.Level));
    }

    [Fact]
    public async Task InvokeAsync_InternalCancellationWithTheRequestAlive_StillLogsError()
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var middleware = CreateMiddleware(_ => throw new TaskCanceledException("An internal timeout."));

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal((500, LogLevel.Error), (context.Response.StatusCode, logger.Entries.Single().Level));
    }

    [Fact]
    public async Task InvokeAsync_AFailureWhileTheRequestWasAborted_StillLogsError()
    {
        // Arrange
        var context = AbortedContext();
        var middleware = CreateMiddleware(_ => throw new InvalidOperationException("A real failure."));

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal(LogLevel.Error, logger.Entries.Single().Level);
    }

    private static DefaultHttpContext AbortedContext()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.RequestAborted = new CancellationToken(canceled: true);

        return context;
    }

    private ExceptionMiddleware CreateMiddleware(RequestDelegate next)
    {
        var env = new Mock<IHostEnvironment>();
        env.Setup(e => e.EnvironmentName).Returns("Development");

        var options = Options.Create(new CoreOptions
        {
            Business = "CodeDesignPlus",
            Contact = new Contact { Name = "CodeDesignPlus Team", Email = "support@codedesignplus.com" },
            Description = "CodeDesignPlus.Net.Microservice.Commons",
            Version = "1.0.0",
            Id = Guid.NewGuid(),
            ApiDocumentationBaseUrl = "https://docs/",
            AppName = "TestApp"
        });

        return new ExceptionMiddleware(next, logger, env.Object, options);
    }
}
