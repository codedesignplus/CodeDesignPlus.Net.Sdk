using System.Diagnostics.Metrics;
using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using CodeDesignPlus.Net.Core.Abstractions.Options;
using CodeDesignPlus.Net.xUnit.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;

namespace CodeDesignPlus.Net.ServiceBus.Test.Services;

/// <summary>
/// The index answers from Service Bus, confirms every "no subscribers" with the topic itself and, when it does not know,
/// says there are subscribers (pendings/794).
/// </summary>
public class TopicSubscriberIndexTest
{
    private const string OwnWithSubscribers = "codedesignplus.test-servicebus.v1.user.created";
    private const string OwnWithoutSubscribers = "codedesignplus.test-servicebus.v1.category.created";
    private const string Foreign = "codedesignplus.ms-other.v1.unit.created";

    private readonly Mock<IServiceBusClientProvider> clientProvider = new();
    private readonly Mock<ServiceBusAdministrationClient> administration = new();
    private readonly Mock<ILogger<TopicSubscriberIndex>> logger = new();
    private readonly ManualTimeProvider clock = new();
    private readonly ServiceBusOptions options = new() { SubscriberIndexTimeoutSeconds = 5 };

    public TopicSubscriberIndexTest()
    {
        this.clientProvider.Setup(x => x.AdministrationClient).Returns(this.administration.Object);
    }

    [Fact]
    public async Task HasSubscribersAsync_BeforeTheFirstRead_ReturnsTrue()
    {
        // Arrange
        var index = this.Create();

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
        Assert.False(index.Attempted);
        Assert.False(index.Known);
    }

    [Fact]
    public async Task HasSubscribersAsync_ListReportsSubscriptions_ReturnsTrueWithoutAskingTheTopic()
    {
        // Arrange
        this.SetupTopics((OwnWithSubscribers, 2));
        var index = await this.CreateReadAsync();

        // Act
        var result = await index.HasSubscribersAsync(OwnWithSubscribers.ToUpperInvariant(), CancellationToken.None);

        // Assert
        Assert.True(result);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HasSubscribersAsync_TopicMissingFromTheList_ReturnsTrue()
    {
        // Arrange: the paged list may leave a topic out; that is not evidence that nobody consumes it.
        this.SetupTopics((OwnWithSubscribers, 1));
        var index = await this.CreateReadAsync();

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HasSubscribersAsync_ListSaysZeroButTheTopicHasSubscriptions_ReturnsTrue()
    {
        // Arrange: what happened in production on 2026-12-10.
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 1);
        var index = await this.CreateReadAsync();

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public async Task HasSubscribersAsync_ListSaysZeroButTheTopicHasSubscriptions_LogsAWarningWithTheTopic()
    {
        // Arrange
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 3);
        var index = await this.CreateReadAsync();

        // Act
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        this.logger.VerifyLogging($"The Service Bus topic list reported no subscriptions for {OwnWithoutSubscribers}, but the topic itself has 3: its events are published.", LogLevel.Warning);
    }

    [Fact]
    public async Task HasSubscribersAsync_ListSaysZeroButTheTopicHasSubscriptions_CountsTheContradiction()
    {
        // Arrange: a topic of its own so that parallel tests do not add to the count.
        const string topic = "codedesignplus.test-servicebus.v1.contradicted.metric";
        this.SetupTopics((topic, 0));
        this.SetupTopic(topic, 1);
        var index = await this.CreateReadAsync();
        long measured = 0;

        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Name == "codedesignplus.pubsub.subscriber_index.contradicted")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == "messaging.destination.name" && Equals(tag.Value, topic))
                    Interlocked.Add(ref measured, value);
            }
        });
        listener.Start();

        // Act
        await index.HasSubscribersAsync(topic, CancellationToken.None);

        // Assert
        Assert.Equal(1, Interlocked.Read(ref measured));
    }

    [Fact]
    public async Task HasSubscribersAsync_ContradictedZero_DoesNotAskAgainUntilTheNextRefresh()
    {
        // Arrange: a topic the list keeps reporting wrong must not cost a query on every publication.
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 1);
        var index = await this.CreateReadAsync();
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HasSubscribersAsync_ContradictedZero_AsksAgainAfterTheNextRefresh()
    {
        // Arrange
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 1);
        var index = await this.CreateReadAsync();
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);
        await index.RefreshAsync(CancellationToken.None);

        // Act
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task HasSubscribersAsync_ConfirmedZero_ReturnsFalse()
    {
        // Arrange
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 0);
        var index = await this.CreateReadAsync();

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.False(result);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HasSubscribersAsync_ConfirmedZeroStillValid_ReturnsFalseWithoutAskingAgain()
    {
        // Arrange
        this.options.SubscriberIndexConfirmedZeroSeconds = 300;
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 0);
        var index = await this.CreateReadAsync();
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);
        this.clock.Advance(TimeSpan.FromSeconds(299));

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.False(result);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HasSubscribersAsync_ConfirmedZeroExpired_AsksAgain()
    {
        // Arrange: a consumer deployed meanwhile is found even if the list still says zero.
        this.options.SubscriberIndexConfirmedZeroSeconds = 300;
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 0);
        var index = await this.CreateReadAsync();
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);
        this.clock.Advance(TimeSpan.FromSeconds(301));
        this.SetupTopic(OwnWithoutSubscribers, 1);

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task RefreshAsync_ListReportsSubscriptions_ForgetsTheConfirmedZero()
    {
        // Arrange: zero confirmed, then the list brings the new consumer.
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 0);
        var index = await this.CreateReadAsync();
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);
        this.SetupTopics((OwnWithoutSubscribers, 1));
        await index.RefreshAsync(CancellationToken.None);
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 1);

        // Act: the list says zero again, the old confirmation no longer counts.
        await index.RefreshAsync(CancellationToken.None);
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task HasSubscribersAsync_ConfirmationFails_ReturnsTrue()
    {
        // Arrange
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.administration
            .Setup(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceBusException("throttled", ServiceBusFailureReason.ServiceBusy));
        var index = await this.CreateReadAsync();

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
        this.logger.VerifyLogging($"Could not confirm that the Service Bus topic {OwnWithoutSubscribers} has no subscriptions", LogLevel.Warning);
    }

    [Fact]
    public async Task HasSubscribersAsync_ConfirmationTimesOut_ReturnsTrue()
    {
        // Arrange
        this.options.SubscriberIndexConfirmTimeoutMs = 100;
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.administration
            .Setup(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, token);

                return null;
            });
        var index = await this.CreateReadAsync();

        // Act
        var result = await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public async Task HasSubscribersAsync_ConcurrentCallers_ShareOneConfirmation()
    {
        // Arrange
        var release = new TaskCompletionSource<Response<TopicRuntimeProperties>>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.administration
            .Setup(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()))
            .Returns(release.Task);
        var index = await this.CreateReadAsync();

        // Act
        var calls = Enumerable.Range(0, 10).Select(_ => index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None).AsTask()).ToList();
        release.SetResult(Response.FromValue(ServiceBusModelFactory.TopicRuntimeProperties(OwnWithoutSubscribers, subscriptionCount: 0), Mock.Of<Response>()));
        var results = await Task.WhenAll(calls);

        // Assert
        Assert.All(results, Assert.False);
        this.administration.Verify(x => x.GetTopicRuntimePropertiesAsync(OwnWithoutSubscribers, It.IsAny<CancellationToken>()), Times.Once);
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
        this.logger.VerifyLogging("Service Bus topics read: 3 in the namespace; 2 of this microservice, 1 with subscribers and 1 without", LogLevel.Information);
    }

    [Fact]
    public async Task RefreshAsync_Fails_AnswersTrueAgain()
    {
        // Arrange: it knew, and the next read fails.
        this.SetupTopics((OwnWithoutSubscribers, 0));
        this.SetupTopic(OwnWithoutSubscribers, 0);
        var index = await this.CreateReadAsync();
        await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None);

        this.administration
            .Setup(x => x.GetTopicsRuntimePropertiesAsync(It.IsAny<CancellationToken>()))
            .Throws(new ServiceBusException("unauthorized", ServiceBusFailureReason.GeneralError));

        // Act
        await index.RefreshAsync(CancellationToken.None);

        // Assert
        Assert.True(index.Attempted);
        Assert.False(index.Known);
        Assert.True(await index.HasSubscribersAsync(OwnWithoutSubscribers, CancellationToken.None));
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
        var index = await this.CreateReadAsync();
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
        var index = await this.CreateReadAsync();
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
        this.logger.Object,
        this.clock);

    private async Task<TopicSubscriberIndex> CreateReadAsync()
    {
        var index = this.Create();

        await index.RefreshAsync(CancellationToken.None);

        return index;
    }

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

    private void SetupTopic(string name, int subscriptions)
    {
        var properties = ServiceBusModelFactory.TopicRuntimeProperties(name, subscriptionCount: subscriptions);

        this.administration
            .Setup(x => x.GetTopicRuntimePropertiesAsync(name, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(properties, Mock.Of<Response>()));
    }

    /// <summary>
    /// A clock the test moves by hand.
    /// </summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.now;

        public void Advance(TimeSpan duration) => this.now = this.now.Add(duration);
    }
}
