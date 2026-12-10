using CodeDesignPlus.Net.Core.Abstractions;
using CodeDesignPlus.Net.PubSub.Test.Helpers.Events;
using CodeDesignPlus.Net.PubSub.Test.Helpers.Snapshots;
using InMemoryOutboxStore = CodeDesignPlus.Net.PubSub.Test.Helpers.Services.InMemoryOutboxStore;
using Moq;

namespace CodeDesignPlus.Net.PubSub.Test.Services;

/// <summary>
/// An event whose topic has no subscribers is neither enqueued nor sent (pendings/794).
/// </summary>
public class PubSubServiceSubscriberIndexTest
{
    private const string EventTopic = "codedesignplus.xunit-pub-sub.v1.user.registered";
    private const string SnapshotTopic = "codedesignplus.xunit-owner.v1.userentity.usersnapshotdomainevent";

    private readonly Mock<IMessage> messageMock = new();
    private readonly Mock<IDomainEventResolver> resolverMock = new();
    private readonly Mock<IOutboxSignal> signalMock = new();
    private readonly Mock<ILogger<PubSubService>> loggerMock = new();
    private readonly Mock<IOutboxTransport> transportMock = new();
    private readonly Mock<ITopicSubscriberIndex> indexMock = new();
    private readonly InMemoryOutboxStore store = new();

    public PubSubServiceSubscriberIndexTest()
    {
        this.resolverMock.Setup(x => x.GetKeyDomainEvent(typeof(UserRegisteredEvent))).Returns(EventTopic);
        this.resolverMock.Setup(x => x.GetKeyDomainEvent(typeof(UserSnapshotDomainEvent))).Returns(SnapshotTopic);
    }

    [Fact]
    public async Task PublishAsync_TopicWithoutSubscribers_DoesNotEnqueue()
    {
        // Arrange
        this.indexMock.Setup(x => x.HasSubscribersAsync(EventTopic, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var pubSub = this.Create(outboxEnabled: true);

        // Act
        await pubSub.PublishAsync(NewEvent(), CancellationToken.None);

        // Assert
        Assert.Empty(this.store.Entries);
        this.signalMock.Verify(x => x.Notify(), Times.Never);
        this.messageMock.Verify(x => x.PublishAsync(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_TopicWithoutSubscribersAndNoOutbox_DoesNotSend()
    {
        // Arrange
        this.indexMock.Setup(x => x.HasSubscribersAsync(EventTopic, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var pubSub = this.Create(outboxEnabled: false);

        // Act
        await pubSub.PublishAsync(NewEvent(), CancellationToken.None);

        // Assert
        this.messageMock.Verify(x => x.PublishAsync(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_TopicWithSubscribers_Enqueues()
    {
        // Arrange
        this.indexMock.Setup(x => x.HasSubscribersAsync(EventTopic, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var pubSub = this.Create(outboxEnabled: true);
        var @event = NewEvent();

        // Act
        await pubSub.PublishAsync(@event, CancellationToken.None);

        // Assert
        Assert.Equal(@event.EventId, Assert.Single(this.store.Entries).Message.Id);
        this.signalMock.Verify(x => x.Notify(), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_SnapshotWithoutSubscribers_StillEnqueues()
    {
        // Arrange: whoever asks for a snapshot has just created its subscription and the index may not know it yet.
        this.indexMock.Setup(x => x.HasSubscribersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var pubSub = this.Create(outboxEnabled: true);
        var snapshot = new UserSnapshotDomainEvent(Guid.NewGuid(), "Code", Guid.NewGuid());

        // Act
        await pubSub.PublishAsync(snapshot, CancellationToken.None);

        // Assert
        Assert.Equal(snapshot.EventId, Assert.Single(this.store.Entries).Message.Id);
        this.indexMock.Verify(x => x.HasSubscribersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_MixedList_EnqueuesOnlyTheSubscribedInOrder()
    {
        // Arrange
        this.indexMock.Setup(x => x.HasSubscribersAsync(EventTopic, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var pubSub = this.Create(outboxEnabled: true);
        var first = new UserSnapshotDomainEvent(Guid.NewGuid(), "First", Guid.NewGuid());
        var skipped = NewEvent();
        var last = new UserSnapshotDomainEvent(Guid.NewGuid(), "Last", Guid.NewGuid());

        // Act
        await pubSub.PublishAsync([first, skipped, last], CancellationToken.None);

        // Assert
        Assert.Equal([first.EventId, last.EventId], this.store.Entries.Select(x => x.Message.Id));
    }

    [Fact]
    public async Task PublishAsync_EveryTopicWithSubscribers_KeepsTheSameList()
    {
        // Arrange
        this.indexMock.Setup(x => x.HasSubscribersAsync(EventTopic, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var pubSub = this.Create(outboxEnabled: false);
        IReadOnlyList<IDomainEvent> events = [NewEvent(), NewEvent()];

        // Act
        await pubSub.PublishAsync(events, CancellationToken.None);

        // Assert
        this.messageMock.Verify(x => x.PublishAsync(It.IsAny<IDomainEvent>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    private PubSubService Create(bool outboxEnabled)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new PubSubOptions());

        options.Value.Outbox.Enable = outboxEnabled;

        return new PubSubService(this.messageMock.Object, options, this.resolverMock.Object, this.signalMock.Object, this.loggerMock.Object, this.store, this.transportMock.Object, subscriberIndex: this.indexMock.Object);
    }

    private static UserRegisteredEvent NewEvent() => new(Guid.NewGuid())
    {
        Name = "Code",
        User = "coded",
        Age = 30
    };
}
