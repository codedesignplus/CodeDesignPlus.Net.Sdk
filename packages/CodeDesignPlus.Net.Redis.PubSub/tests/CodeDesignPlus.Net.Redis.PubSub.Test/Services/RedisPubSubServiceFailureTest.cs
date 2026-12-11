using CodeDesignPlus.Net.Core.Abstractions;
using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.PubSub.Abstractions;
using CodeDesignPlus.Net.Redis.Abstractions;
using CodeDesignPlus.Net.Redis.PubSub.Test.Helpers.Events;
using Moq;
using StackExchange.Redis;

namespace CodeDesignPlus.Net.Redis.PubSub.Test.Services;

/// <summary>
/// Covers how a delivery that failed with a <see cref="CodeDesignPlusException"/> is reported.
/// </summary>
public class RedisPubSubServiceFailureTest
{
    private static Mock<ILogger<RedisPubSubService>> Listen(Exception exception)
    {
        var services = new ServiceCollection();

        services.AddSingleton(Mock.Of<IEventContext>());
        services.AddSingleton(new ThrowingHandler(exception));

        var loggerMock = new Mock<ILogger<RedisPubSubService>>();

        var service = new RedisPubSubService(Mock.Of<IRedisFactory>(), services.BuildServiceProvider(), loggerMock.Object, Mock.Of<IDomainEventResolver>());

        var value = new RedisValue(JsonSerializer.Serialize(new UserCreatedEvent(Guid.NewGuid())));

        service.ListenerEvent<UserCreatedEvent, ThrowingHandler>(value, CancellationToken.None);

        return loggerMock;
    }

    private static void VerifyLoggedAt(Mock<ILogger<RedisPubSubService>> loggerMock, LogLevel level, Exception exception)
    {
        loggerMock.Verify(x => x.Log(level, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), exception, It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public void ListenerEvent_InfrastructureCodeDesignPlusException_LogsAnError()
    {
        // Arrange
        var exception = new CodeDesignPlusException(Layer.Infrastructure, "301", "Support is not responding right now");

        // Act
        var loggerMock = Listen(exception);

        // Assert
        VerifyLoggedAt(loggerMock, LogLevel.Error, exception);
    }

    [Theory]
    [InlineData(Layer.Domain)]
    [InlineData(Layer.Application)]
    public void ListenerEvent_BusinessCodeDesignPlusException_LogsAWarning(Layer layer)
    {
        // Arrange
        var exception = new CodeDesignPlusException(layer, "100", "Business rule violated");

        // Act
        var loggerMock = Listen(exception);

        // Assert
        VerifyLoggedAt(loggerMock, LogLevel.Warning, exception);
    }

    /// <summary>
    /// Handler that always fails, synchronously, with the exception it was built with.
    /// </summary>
    private sealed class ThrowingHandler(Exception exception) : IEventHandler<UserCreatedEvent>
    {
        public Task HandleAsync(UserCreatedEvent data, CancellationToken token) => throw exception;
    }
}
