using System.Diagnostics;
using Azure.Messaging.ServiceBus;
using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.Observability.Abstractions;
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

    private const string Topic = "codedesignplus.users.tenant_created";

    private const string Subscription = "ms-test-tenant-user-created";

    private static ServiceBusPubSubService BuildService(Exception exception, ILogger<ServiceBusPubSubService>? logger = null, IActivityService? activityService = null)
    {
        var services = new ServiceCollection();

        services.AddSingleton(Mock.Of<IEventContext>());
        services.AddSingleton(new ThrowingHandler(exception));
        services.AddSingleton(new TenantThrowingHandler(exception));

        var resolver = new Mock<IDomainEventResolver>();
        resolver.Setup(x => x.GetKeyDomainEvent<TenantUserCreatedDomainEvent>()).Returns(Topic);

        var subscriptionNameResolver = new Mock<ISubscriptionNameResolver>();
        subscriptionNameResolver.Setup(x => x.GetSubscriptionName(typeof(TenantThrowingHandler))).Returns(Subscription);

        return new ServiceBusPubSubService(
            logger ?? NullLogger<ServiceBusPubSubService>.Instance,
            services.BuildServiceProvider(),
            resolver.Object,
            Mock.Of<IServiceBusClientProvider>(),
            subscriptionNameResolver.Object,
            Mock.Of<IEntityProvisioner>(),
            Microsoft.Extensions.Options.Options.Create(ConfigurationUtil.CoreOptions),
            Microsoft.Extensions.Options.Options.Create(new ServiceBusOptions
            {
                Enable = true,
                FullyQualifiedNamespace = "contoso.servicebus.windows.net",
                MaxRetry = MaxRetry,
                RetryIntervalMs = 1,
                MaxRetryIntervalMs = 1
            }),
            activityService);
    }

    private static Mock<ProcessMessageEventArgs> BuildArguments(int deliveryCount)
        => BuildArguments(JsonSerializer.Serialize(new UserCreatedDomainEvent(Guid.NewGuid(), "Zammad is down")), deliveryCount);

    private static Mock<ProcessMessageEventArgs> BuildArguments(string body, int deliveryCount)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromString(body), deliveryCount: deliveryCount);

        return new Mock<ProcessMessageEventArgs>(message, Mock.Of<ServiceBusReceiver>(), CancellationToken.None) { CallBase = false };
    }

    private static async Task<CapturingLogger<ServiceBusPubSubService>> ReceiveTenantEventAsync(Exception exception, string body, int deliveryCount, IActivityService? activityService = null)
    {
        var logger = new CapturingLogger<ServiceBusPubSubService>();

        await BuildService(exception, logger, activityService).ReceivedEventAsync<TenantUserCreatedDomainEvent, TenantThrowingHandler>(BuildArguments(body, deliveryCount).Object);

        return logger;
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

    [Fact]
    public async Task ReceivedEventAsync_DeadLettered_LogsTopicSubscriptionEventAndTenant()
    {
        // Arrange
        var tenant = Guid.NewGuid();
        var @event = new TenantUserCreatedDomainEvent(Guid.NewGuid(), tenant);
        var exception = new CodeDesignPlusException(Layer.Domain, "100", "Business rule violated");

        // Act
        var logger = await ReceiveTenantEventAsync(exception, JsonSerializer.Serialize(@event), deliveryCount: 1);

        // Assert
        var log = Assert.Single(logger.Logs, x => x.Message.StartsWith("Event TenantUserCreatedDomainEvent sent to DLQ."));
        Assert.Equal(Topic, log.Properties["Topic"]);
        Assert.Equal(Subscription, log.Properties["Subscription"]);
        Assert.Equal(@event.EventId.ToString(), log.Properties["EventId"]);
        Assert.Equal(tenant.ToString(), log.Scopes[TenantTelemetry.IdKey]);
        Assert.EndsWith($"Subscription {Subscription} of topic {Topic}, event {@event.EventId}.", log.Message);
    }

    [Fact]
    public async Task ReceivedEventAsync_BusinessError_WarningCarriesTopicSubscriptionEventAndTenant()
    {
        // Arrange
        var tenant = Guid.NewGuid();
        var @event = new TenantUserCreatedDomainEvent(Guid.NewGuid(), tenant);
        var exception = new CodeDesignPlusException(Layer.Domain, "100", "Business rule violated");

        // Act
        var logger = await ReceiveTenantEventAsync(exception, JsonSerializer.Serialize(@event), deliveryCount: 1);

        // Assert
        var log = Assert.Single(logger.Logs, x => x.Level == LogLevel.Warning);
        Assert.Equal(Topic, log.Properties["Topic"]);
        Assert.Equal(Subscription, log.Properties["Subscription"]);
        Assert.Equal(@event.EventId.ToString(), log.Properties["EventId"]);
        Assert.Equal(tenant.ToString(), log.Scopes[TenantTelemetry.IdKey]);
    }

    [Fact]
    public async Task ReceivedEventAsync_Retried_ErrorAndRetryLogsCarryTopicSubscriptionEventAndTenant()
    {
        // Arrange
        var tenant = Guid.NewGuid();
        var @event = new TenantUserCreatedDomainEvent(Guid.NewGuid(), tenant);
        var exception = new InvalidOperationException("Transient failure");

        // Act
        var logger = await ReceiveTenantEventAsync(exception, JsonSerializer.Serialize(@event), deliveryCount: 1);

        // Assert
        Assert.Equal(2, logger.Logs.Count(x => x.Level >= LogLevel.Warning));
        Assert.All(logger.Logs.Where(x => x.Level >= LogLevel.Warning), log =>
        {
            Assert.Equal(Topic, log.Properties["Topic"]);
            Assert.Equal(Subscription, log.Properties["Subscription"]);
            Assert.Equal(@event.EventId.ToString(), log.Properties["EventId"]);
            Assert.Equal(tenant.ToString(), log.Scopes[TenantTelemetry.IdKey]);
        });
    }

    [Fact]
    public async Task ReceivedEventAsync_BodyThatIsNotTheEvent_DeadLettersWithEmptyEventAndNoTenant()
    {
        // Arrange
        var exception = new InvalidOperationException("Not used");
        var arguments = BuildArguments("not json", deliveryCount: MaxRetry);
        var logger = new CapturingLogger<ServiceBusPubSubService>();

        // Act
        await BuildService(exception, logger).ReceivedEventAsync<TenantUserCreatedDomainEvent, TenantThrowingHandler>(arguments.Object);

        // Assert
        var log = Assert.Single(logger.Logs, x => x.Message.StartsWith("Event TenantUserCreatedDomainEvent sent to DLQ."));
        Assert.Equal(Topic, log.Properties["Topic"]);
        Assert.Equal(Subscription, log.Properties["Subscription"]);
        Assert.Equal(string.Empty, log.Properties["EventId"]);
        Assert.False(log.Scopes.ContainsKey(TenantTelemetry.IdKey));
        arguments.Verify(x => x.DeadLetterMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), ServiceBusPubSubService.ReasonMaxRetriesExceeded, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReceivedEventAsync_ConsumeActivity_CarriesTopicSubscriptionAndTenant()
    {
        // Arrange
        using var source = new ActivitySource(nameof(ReceivedEventAsync_ConsumeActivity_CarriesTopicSubscriptionAndTenant));
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => candidate.Name == source.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        Activity? activity = null;
        var activityService = new Mock<IActivityService>();
        activityService
            .Setup(x => x.StartActivity(It.IsAny<string>(), It.IsAny<ActivityKind>(), It.IsAny<OpenTelemetry.Context.Propagation.PropagationContext?>()))
            .Returns(() => activity = source.StartActivity("consume", ActivityKind.Consumer));

        var tenant = Guid.NewGuid();
        var @event = new TenantUserCreatedDomainEvent(Guid.NewGuid(), tenant);

        // Act
        await ReceiveTenantEventAsync(new CodeDesignPlusException(Layer.Domain, "100", "Business rule violated"), JsonSerializer.Serialize(@event), deliveryCount: 1, activityService.Object);

        // Assert
        Assert.NotNull(activity);
        Assert.Equal(Topic, activity.GetTagItem("messaging.destination.name"));
        Assert.Equal(Subscription, activity.GetTagItem("messaging.destination.subscription.name"));
        Assert.Equal(tenant.ToString(), activity.GetTagItem(TenantTelemetry.IdKey));
    }

    /// <summary>
    /// Handler of an event with a tenant that always fails with the exception it was built with.
    /// </summary>
    private sealed class TenantThrowingHandler(Exception exception) : IEventHandler<TenantUserCreatedDomainEvent>
    {
        public Task HandleAsync(TenantUserCreatedDomainEvent data, CancellationToken token) => Task.FromException(exception);
    }

    /// <summary>
    /// Handler that always fails with the exception it was built with.
    /// </summary>
    private sealed class ThrowingHandler(Exception exception) : IEventHandler<UserCreatedDomainEvent>
    {
        public Task HandleAsync(UserCreatedDomainEvent data, CancellationToken token) => Task.FromException(exception);
    }
}
