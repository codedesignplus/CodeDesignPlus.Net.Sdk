using Azure.Messaging.ServiceBus;
using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.ServiceBus.Test.Helpers.Events;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CodeDesignPlus.Net.ServiceBus.Test.Services;

/// <summary>
/// Covers how a failed delivery is settled: retried with backoff or dead-lettered.
/// </summary>
public class ServiceBusPubSubServiceFailureTest
{
    private const int MaxRetry = 10;

    private static ServiceBusPubSubService BuildService(Exception exception)
    {
        var services = new ServiceCollection();

        services.AddSingleton(Mock.Of<IEventContext>());
        services.AddSingleton(new ThrowingHandler(exception));

        return new ServiceBusPubSubService(
            NullLogger<ServiceBusPubSubService>.Instance,
            services.BuildServiceProvider(),
            Mock.Of<IDomainEventResolver>(),
            Mock.Of<IServiceBusClientProvider>(),
            Mock.Of<ISubscriptionNameResolver>(),
            Mock.Of<IEntityProvisioner>(),
            Microsoft.Extensions.Options.Options.Create(ConfigurationUtil.CoreOptions),
            Microsoft.Extensions.Options.Options.Create(new ServiceBusOptions
            {
                Enable = true,
                FullyQualifiedNamespace = "contoso.servicebus.windows.net",
                MaxRetry = MaxRetry,
                RetryIntervalMs = 1,
                MaxRetryIntervalMs = 1
            }));
    }

    private static Mock<ProcessMessageEventArgs> BuildArguments(int deliveryCount)
    {
        var @event = new UserCreatedDomainEvent(Guid.NewGuid(), "Zammad is down");

        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromString(JsonSerializer.Serialize(@event)), deliveryCount: deliveryCount);

        return new Mock<ProcessMessageEventArgs>(message, Mock.Of<ServiceBusReceiver>(), CancellationToken.None) { CallBase = false };
    }

    private static Task ReceiveAsync(Exception exception, Mock<ProcessMessageEventArgs> arguments)
        => BuildService(exception).ReceivedEventAsync<UserCreatedDomainEvent, ThrowingHandler>(arguments.Object);

    [Fact]
    public async Task ReceivedEventAsync_InfrastructureCodeDesignPlusException_AbandonsForRetry()
    {
        // Arrange
        var exception = new CodeDesignPlusException(Layer.Infrastructure, "301", "Support is not responding right now");
        var arguments = BuildArguments(deliveryCount: 1);

        // Act
        await ReceiveAsync(exception, arguments);

        // Assert
        arguments.Verify(x => x.AbandonMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), It.IsAny<IDictionary<string, object>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReceivedEventAsync_InfrastructureCodeDesignPlusException_DoesNotDeadLetterBeforeMaxRetry()
    {
        // Arrange
        var exception = new CodeDesignPlusException(Layer.Infrastructure, "301", "Support is not responding right now");
        var arguments = BuildArguments(deliveryCount: MaxRetry - 1);

        // Act
        await ReceiveAsync(exception, arguments);

        // Assert
        arguments.Verify(x => x.DeadLetterMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReceivedEventAsync_InfrastructureCodeDesignPlusExceptionAtMaxRetry_DeadLettersAsMaxRetriesExceeded()
    {
        // Arrange
        var exception = new CodeDesignPlusException(Layer.Infrastructure, "301", "Support is not responding right now");
        var arguments = BuildArguments(deliveryCount: MaxRetry);

        // Act
        await ReceiveAsync(exception, arguments);

        // Assert
        arguments.Verify(x => x.DeadLetterMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), ServiceBusPubSubService.ReasonMaxRetriesExceeded, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(Layer.Domain)]
    [InlineData(Layer.Application)]
    public async Task ReceivedEventAsync_BusinessCodeDesignPlusException_DeadLettersOnFirstDelivery(Layer layer)
    {
        // Arrange
        var exception = new CodeDesignPlusException(layer, "100", "Business rule violated");
        var arguments = BuildArguments(deliveryCount: 1);

        // Act
        await ReceiveAsync(exception, arguments);

        // Assert
        arguments.Verify(x => x.DeadLetterMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), ServiceBusPubSubService.ReasonBusinessError, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(Layer.Domain)]
    [InlineData(Layer.Application)]
    public async Task ReceivedEventAsync_BusinessCodeDesignPlusException_DoesNotAbandon(Layer layer)
    {
        // Arrange
        var exception = new CodeDesignPlusException(layer, "100", "Business rule violated");
        var arguments = BuildArguments(deliveryCount: 1);

        // Act
        await ReceiveAsync(exception, arguments);

        // Assert
        arguments.Verify(x => x.AbandonMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), It.IsAny<IDictionary<string, object>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Handler that always fails with the exception it was built with.
    /// </summary>
    private sealed class ThrowingHandler(Exception exception) : IEventHandler<UserCreatedDomainEvent>
    {
        public Task HandleAsync(UserCreatedDomainEvent data, CancellationToken token) => Task.FromException(exception);
    }
}
