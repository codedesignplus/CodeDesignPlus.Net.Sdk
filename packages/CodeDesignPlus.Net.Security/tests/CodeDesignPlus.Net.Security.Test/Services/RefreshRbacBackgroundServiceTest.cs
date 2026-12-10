using CodeDesignPlus.Net.xUnit.Extensions;
using Moq;

namespace CodeDesignPlus.Net.Security.Test.Services;

public class RefreshRbacBackgroundServiceTest
{
    private readonly Mock<ILogger<RefreshRbacBackgroundService>> mockLogger;
    private readonly Mock<IRbac> mockRbacService;
    private readonly Mock<IOptions<SecurityOptions>> mockOptions;
    private readonly RefreshRbacBackgroundService service;

    public RefreshRbacBackgroundServiceTest()
    {
        mockLogger = new Mock<ILogger<RefreshRbacBackgroundService>>();
        mockRbacService = new Mock<IRbac>();
        mockOptions = new Mock<IOptions<SecurityOptions>>();
        mockOptions.Setup(o => o.Value).Returns(new SecurityOptions { RefreshRbacInterval = 1 });

        service = new RefreshRbacBackgroundService(mockLogger.Object, mockRbacService.Object, mockOptions.Object);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldLogInformation_WhenServiceIsStopping()
    {
        // Arrange: since .NET 10 ExecuteAsync runs on its own task and never starts if the token is already
        // cancelled, so wait until the service is running before stopping it.
        var running = new TaskCompletionSource();
        mockRbacService.Setup(r => r.LoadRbacAsync(It.IsAny<CancellationToken>())).Callback(() => running.TrySetResult()).Returns(Task.CompletedTask);

        // Act
        await service.StartAsync(CancellationToken.None);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        // Assert
        mockLogger.VerifyLogging("RefreshRbacBackgroundService is stopping", LogLevel.Information, Times.Once());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldLogDebug_WhenRbacIsRefreshedSuccessfully()
    {
        // Arrange
        using var stoppingTokenSource = new CancellationTokenSource();
        stoppingTokenSource.CancelAfter(2000);

        // Act
        await service.StartAsync(stoppingTokenSource.Token);

        // Assert
        mockLogger.VerifyLogging("The RBAC was refreshed successfully", LogLevel.Debug, Times.AtLeastOnce());
        mockRbacService.Verify(r => r.LoadRbacAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldLogError_WhenExceptionIsThrown()
    {
        // Arrange
        using var stoppingTokenSource = new CancellationTokenSource();
        mockRbacService.Setup(r => r.LoadRbacAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("Test exception"));

        // Act
        await service.StartAsync(stoppingTokenSource.Token);

        // Assert
        mockLogger.VerifyLogging("An error occurred while refreshing the RBAC | Test exception", LogLevel.Error, Times.Once());
    }

    /// <summary>
    /// Un error de gRPC no puede parar el refresco para siempre: se reintenta (plan 031 de pendings).
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_SigueRefrescandoDespuesDeUnError()
    {
        var retryDelay = RefreshRbacBackgroundService.RetryDelay;
        RefreshRbacBackgroundService.RetryDelay = TimeSpan.FromMilliseconds(50);
        try
        {
            var calls = 0;
            mockRbacService
                .Setup(r => r.LoadRbacAsync(It.IsAny<CancellationToken>()))
                .Returns(() => ++calls == 1 ? Task.FromException(new Exception("ms-rbac no responde")) : Task.CompletedTask);

            using var stoppingTokenSource = new CancellationTokenSource();
            await service.StartAsync(stoppingTokenSource.Token);
            await Task.Delay(TimeSpan.FromSeconds(1));
            await stoppingTokenSource.CancelAsync();

            Assert.True(calls >= 2, $"LoadRbacAsync se llamo {calls} vez; tras el error debia reintentar");
            mockLogger.VerifyLogging("The RBAC was refreshed successfully", LogLevel.Debug, Times.AtLeastOnce());
        }
        finally
        {
            RefreshRbacBackgroundService.RetryDelay = retryDelay;
        }
    }

    [Fact]
    public async Task ExecuteAsync_ShouldLogInformation_WhenServiceIsRunning()
    {
        // Arrange
        using var stoppingTokenSource = new CancellationTokenSource();
        stoppingTokenSource.CancelAfter(TimeSpan.FromMinutes(3));

        // Act
        _ = service.StartAsync(stoppingTokenSource.Token);

        await Task.Delay(TimeSpan.FromSeconds(150));

        // Assert
        mockLogger.VerifyLogging("RefreshRbacBackgroundService is running", LogLevel.Information, Times.AtMostOnce());

    }
}
