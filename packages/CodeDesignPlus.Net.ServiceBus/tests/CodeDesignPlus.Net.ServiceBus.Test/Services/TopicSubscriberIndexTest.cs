using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using CodeDesignPlus.Net.Core.Abstractions.Options;
using CodeDesignPlus.Net.xUnit.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;

namespace CodeDesignPlus.Net.ServiceBus.Test.Services;

/// <summary>
/// The index answers from Service Bus and, when it does not know, says there are subscribers (pendings/794).
/// </summary>
public class TopicSubscriberIndexTest
{
    private const string OwnWithSubscribers = "codedesignplus.test-servicebus.v1.user.created";
    private const string OwnWithoutSubscribers = "codedesignplus.test-servicebus.v1.category.created";
    private const string Foreign = "codedesignplus.ms-other.v1.unit.created";

    private readonly Mock<IServiceBusClientProvider> clientProvider = new();
    private readonly Mock<ServiceBusAdministrationClient> administration = new();
    private readonly Mock<ILogger<TopicSubscriberIndex>> logger = new();
    private readonly ServiceBusOptions options = new() { SubscriberIndexTimeoutSeconds = 5 };

    public TopicSubscriberIndexTest()
    {
        this.clientProvider.Setup(x => x.AdministrationClient).Returns(this.administration.Object);
    }

    [Fact]
    public void HasSubscribers_BeforeTheFirstRead_ReturnsTrue()
    {
        // Arrange
        var index = this.Create();

        // Act & Assert
        Assert.True(index.HasSubscribers(OwnWithoutSubscribers));
        Assert.False(index.Attempted);
        Assert.False(index.Known);
    }

    [Fact]
    public async Task RefreshAsync_Succeeds_AnswersFromTheSubscriptionCount()
    {
        // Arrange
        this.SetupTopics((OwnWithSubscribers, 2), (OwnWithoutSubscribers, 0), (Foreign, 1));
        var index = this.Create();

        // Act
        await index.RefreshAsync(CancellationToken.None);

        // Assert
        Assert.True(index.Attempted);
        Assert.True(index.Known);
        Assert.True(index.HasSubscribers(OwnWithSubscribers));
        Assert.True(index.HasSubscribers(OwnWithSubscribers.ToUpperInvariant()));
        Assert.False(index.HasSubscribers(OwnWithoutSubscribers));
        Assert.False(index.HasSubscribers("codedesignplus.test-servicebus.v1.user.missing"));
    }

    [Fact]
    public async Task RefreshAsync_Succeeds_LogsTheOwnTopics()
    {
        // Arrange
        this.SetupTopics((OwnWithSubscribers, 2), (OwnWithoutSubscribers, 0), (Foreign, 1));
        var index = this.Create();

        // Act
        await index.RefreshAsync(CancellationToken.None);

        // Assert
        this.logger.VerifyLogging("Service Bus topics read: 3 in the namespace; 2 of this microservice, 1 with subscribers and 1 without (their events are not published).", LogLevel.Information);
    }

    [Fact]
    public async Task RefreshAsync_Fails_AnswersTrueAgain()
    {
        // Arrange: it knew, and the next read fails.
        this.SetupTopics((OwnWithoutSubscribers, 0));
        var index = this.Create();
        await index.RefreshAsync(CancellationToken.None);

        this.administration
            .Setup(x => x.GetTopicsRuntimePropertiesAsync(It.IsAny<CancellationToken>()))
            .Throws(new ServiceBusException("unauthorized", ServiceBusFailureReason.GeneralError));

        // Act
        await index.RefreshAsync(CancellationToken.None);

        // Assert
        Assert.True(index.Attempted);
        Assert.False(index.Known);
        Assert.True(index.HasSubscribers(OwnWithoutSubscribers));
    }

    [Fact]
    public async Task HealthCheck_BeforeTheFirstRead_IsUnhealthy()
    {
        // Arrange
        var check = new TopicSubscriberIndexHealthCheck(this.Create());

        // Act
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        // Assert
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public async Task HealthCheck_AfterAFailedRead_IsHealthy()
    {
        // Arrange: a failure of the administration API must not block a deployment.
        this.administration
            .Setup(x => x.GetTopicsRuntimePropertiesAsync(It.IsAny<CancellationToken>()))
            .Throws(new ServiceBusException("unauthorized", ServiceBusFailureReason.GeneralError));
        var index = this.Create();
        await index.RefreshAsync(CancellationToken.None);
        var check = new TopicSubscriberIndexHealthCheck(index);

        // Act
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        // Assert
        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal("The topics with subscriptions are unknown: every event is published.", result.Description);
    }

    [Fact]
    public async Task HealthCheck_AfterASuccessfulRead_IsHealthy()
    {
        // Arrange
        this.SetupTopics((OwnWithSubscribers, 1));
        var index = this.Create();
        await index.RefreshAsync(CancellationToken.None);
        var check = new TopicSubscriberIndexHealthCheck(index);

        // Act
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        // Assert
        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal("Events whose topic has no subscriptions are not published.", result.Description);
    }

    private TopicSubscriberIndex Create() => new(
        this.clientProvider.Object,
        Microsoft.Extensions.Options.Options.Create(this.options),
        Microsoft.Extensions.Options.Options.Create(Helpers.ConfigurationUtil.CoreOptions),
        this.logger.Object);

    private void SetupTopics(params (string Name, int Subscriptions)[] topics)
    {
        var values = topics
            .Select(x => ServiceBusModelFactory.TopicRuntimeProperties(x.Name, subscriptionCount: x.Subscriptions))
            .ToList();

        var page = Page<TopicRuntimeProperties>.FromValues(values, null, Mock.Of<Response>());

        this.administration
            .Setup(x => x.GetTopicsRuntimePropertiesAsync(It.IsAny<CancellationToken>()))
            .Returns(AsyncPageable<TopicRuntimeProperties>.FromPages([page]));
    }
}
