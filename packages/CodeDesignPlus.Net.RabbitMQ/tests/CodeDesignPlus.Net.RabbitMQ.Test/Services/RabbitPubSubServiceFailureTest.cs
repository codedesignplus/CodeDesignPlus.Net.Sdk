using CodeDesignPlus.Net.Core.Abstractions;
using CodeDesignPlus.Net.Core.Abstractions.Options;
using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.Observability.Abstractions;
using CodeDesignPlus.Net.PubSub.Abstractions.Attributes;
using CodeDesignPlus.Net.RabbitMQ.Test.Helpers;
using CodeDesignPlus.Net.PubSub.Abstractions;
using CodeDesignPlus.Net.RabbitMQ.Test.Helpers.Events;
using Moq;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using O = Microsoft.Extensions.Options;

namespace CodeDesignPlus.Net.RabbitMQ.Test.Services;

/// <summary>
/// Covers how a delivery that failed with a <see cref="CodeDesignPlusException"/> is settled: requeued or dead-lettered.
/// </summary>
public class RabbitPubSubServiceFailureTest
{
    private const int MaxRetry = 3;

    private static async Task<Mock<IChannel>> ReceiveAsync(Exception exception, int deliveryCount)
    {
        var services = new ServiceCollection();

        services.AddSingleton(Mock.Of<IEventContext>());
        services.AddSingleton(new ThrowingHandler(exception));

        var service = new RabbitPubSubService(
            Mock.Of<ILogger<RabbitPubSubService>>(),
            services.BuildServiceProvider(),
            Mock.Of<IDomainEventResolver>(),
            Mock.Of<IChannelProvider>(),
            O.Options.Create(Helpers.ConfigurationUtil.CoreOptions),
            O.Options.Create(new RabbitMQOptions { MaxRetry = MaxRetry }));

        var channelMock = new Mock<IChannel>();

        var properties = new BasicProperties
        {
            Headers = new Dictionary<string, object?> { { "x-delivery-count", (long)deliveryCount } }
        };

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new UserCreatedDomainEvent(Guid.NewGuid(), "Zammad is down")));

        var eventArguments = new BasicDeliverEventArgs("tag", 1, false, "exchange", string.Empty, properties, body);

        await service.RecivedEvent<UserCreatedDomainEvent, ThrowingHandler>(channelMock.Object, eventArguments, CancellationToken.None);

        return channelMock;
    }

    [Fact]
    public async Task RecivedEvent_InfrastructureCodeDesignPlusException_Requeues()
    {
        // Arrange
        var exception = new CodeDesignPlusException(Layer.Infrastructure, "301", "Support is not responding right now");

        // Act
        var channelMock = await ReceiveAsync(exception, deliveryCount: 0);

        // Assert
        channelMock.Verify(x => x.BasicNackAsync(1, false, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RecivedEvent_InfrastructureCodeDesignPlusExceptionAtMaxRetry_DeadLetters()
    {
        // Arrange
        var exception = new CodeDesignPlusException(Layer.Infrastructure, "301", "Support is not responding right now");

        // Act
        var channelMock = await ReceiveAsync(exception, deliveryCount: MaxRetry);

        // Assert
        channelMock.Verify(x => x.BasicNackAsync(1, false, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(Layer.Domain)]
    [InlineData(Layer.Application)]
    public async Task RecivedEvent_BusinessCodeDesignPlusException_DeadLettersOnFirstDelivery(Layer layer)
    {
        // Arrange
        var exception = new CodeDesignPlusException(layer, "100", "Business rule violated");

        // Act
        var channelMock = await ReceiveAsync(exception, deliveryCount: 0);

        // Assert
        channelMock.Verify(x => x.BasicNackAsync(1, false, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Handler that always fails with the exception it was built with.
    /// </summary>
    private const string Exchange = "codedesignplus.users.tenant_created";

    private const string Queue = "codedesignplus.test-rabbitmq.v1.user.tenant_created";

    private static async Task<(Mock<IChannel> Channel, CapturingLogger<RabbitPubSubService> Logger)> ReceiveTenantEventAsync(Exception exception, TenantUserCreatedDomainEvent @event, int deliveryCount)
    {
        var services = new ServiceCollection();

        services.AddSingleton(Mock.Of<IEventContext>());
        services.AddSingleton(new TenantThrowingHandler(exception));

        var resolver = new Mock<IDomainEventResolver>();
        resolver.Setup(x => x.GetKeyDomainEvent<TenantUserCreatedDomainEvent>()).Returns(Exchange);

        var logger = new CapturingLogger<RabbitPubSubService>();

        var service = new RabbitPubSubService(
            logger,
            services.BuildServiceProvider(),
            resolver.Object,
            Mock.Of<IChannelProvider>(),
            O.Options.Create(Helpers.ConfigurationUtil.CoreOptions),
            O.Options.Create(new RabbitMQOptions { MaxRetry = MaxRetry }));

        var channelMock = new Mock<IChannel>();

        var properties = new BasicProperties
        {
            Headers = new Dictionary<string, object?> { { "x-delivery-count", (long)deliveryCount } }
        };

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(@event));

        var eventArguments = new BasicDeliverEventArgs("tag", 1, false, Exchange, string.Empty, properties, body);

        await service.RecivedEvent<TenantUserCreatedDomainEvent, TenantThrowingHandler>(channelMock.Object, eventArguments, CancellationToken.None);

        return (channelMock, logger);
    }

    [Fact]
    public async Task RecivedEvent_DeadLettered_LogsTopicSubscriptionEventAndTenant()
    {
        // Arrange
        var tenant = Guid.NewGuid();
        var @event = new TenantUserCreatedDomainEvent(Guid.NewGuid(), tenant);

        // Act
        var (_, logger) = await ReceiveTenantEventAsync(new CodeDesignPlusException(Layer.Domain, "100", "Business rule violated"), @event, deliveryCount: 0);

        // Assert
        var log = Assert.Single(logger.Logs, x => x.Message.StartsWith("Event TenantUserCreatedDomainEvent sent to DLQ."));
        Assert.Equal(Exchange, log.Properties["Topic"]);
        Assert.Equal(Queue, log.Properties["Subscription"]);
        Assert.Equal(@event.EventId.ToString(), log.Properties["EventId"]);
        Assert.Equal(tenant.ToString(), log.Scopes[TenantTelemetry.IdKey]);
    }

    [Fact]
    public async Task RecivedEvent_Requeued_ErrorAndRetryLogsCarryTopicSubscriptionEventAndTenant()
    {
        // Arrange
        var tenant = Guid.NewGuid();
        var @event = new TenantUserCreatedDomainEvent(Guid.NewGuid(), tenant);

        // Act
        var (_, logger) = await ReceiveTenantEventAsync(new InvalidOperationException("Transient failure"), @event, deliveryCount: 0);

        // Assert
        Assert.Equal(2, logger.Logs.Count(x => x.Level >= LogLevel.Warning));
        Assert.All(logger.Logs.Where(x => x.Level >= LogLevel.Warning), log =>
        {
            Assert.Equal(Exchange, log.Properties["Topic"]);
            Assert.Equal(Queue, log.Properties["Subscription"]);
            Assert.Equal(@event.EventId.ToString(), log.Properties["EventId"]);
            Assert.Equal(tenant.ToString(), log.Scopes[TenantTelemetry.IdKey]);
        });
    }

    [QueueName("user", "tenant_created")]
    private sealed class TenantThrowingHandler(Exception exception) : IEventHandler<TenantUserCreatedDomainEvent>
    {
        public Task HandleAsync(TenantUserCreatedDomainEvent data, CancellationToken token) => Task.FromException(exception);
    }

    private sealed class ThrowingHandler(Exception exception) : IEventHandler<UserCreatedDomainEvent>
    {
        public Task HandleAsync(UserCreatedDomainEvent data, CancellationToken token) => Task.FromException(exception);
    }
}
