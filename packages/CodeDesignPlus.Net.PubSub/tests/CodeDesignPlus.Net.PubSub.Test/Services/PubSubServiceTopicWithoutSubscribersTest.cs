using CodeDesignPlus.Net.Core.Abstractions;
using CodeDesignPlus.Net.PubSub.Test.Helpers.Events;
using CodeDesignPlus.Net.PubSub.Test.Helpers.Snapshots;
using InMemoryOutboxStore = CodeDesignPlus.Net.PubSub.Test.Helpers.Services.InMemoryOutboxStore;
using Moq;

namespace CodeDesignPlus.Net.PubSub.Test.Services;

/// <summary>
/// Todo evento se encola o se envía, tenga o no suscriptores su destino: publicar de más no pierde nada y descartar por
/// error sí (Kappali pendings/801).
/// </summary>
public class PubSubServiceTopicWithoutSubscribersTest
{
    private const string EventTopic = "codedesignplus.xunit-pub-sub.v1.user.registered";
    private const string SnapshotTopic = "codedesignplus.xunit-owner.v1.userentity.usersnapshotdomainevent";

    private readonly Mock<IMessage> messageMock = new();
    private readonly Mock<IDomainEventResolver> resolverMock = new();
    private readonly Mock<IOutboxSignal> signalMock = new();
    private readonly Mock<ILogger<PubSubService>> loggerMock = new();
    private readonly Mock<IOutboxTransport> transportMock = new();
    private readonly InMemoryOutboxStore store = new();

    public PubSubServiceTopicWithoutSubscribersTest()
    {
        this.resolverMock.Setup(x => x.GetKeyDomainEvent(typeof(UserRegisteredEvent))).Returns(EventTopic);
        this.resolverMock.Setup(x => x.GetKeyDomainEvent(typeof(UserSnapshotDomainEvent))).Returns(SnapshotTopic);
    }

    [Fact]
    public async Task PublishAsync_TopicWithoutSubscribers_Enqueues()
    {
        // Arrange
        var pubSub = this.Create(outboxEnabled: true);
        var @event = NewEvent();

        // Act
        await pubSub.PublishAsync(@event, CancellationToken.None);

        // Assert
        Assert.Equal(@event.EventId, Assert.Single(this.store.Entries).Message.Id);
        this.signalMock.Verify(x => x.Notify(), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_TopicWithoutSubscribersAndNoOutbox_Sends()
    {
        // Arrange
        var pubSub = this.Create(outboxEnabled: false);
        var @event = NewEvent();

        // Act
        await pubSub.PublishAsync(@event, CancellationToken.None);

        // Assert
        this.messageMock.Verify(x => x.PublishAsync(@event, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_MixedList_EnqueuesEveryEventInOrder()
    {
        // Arrange
        var pubSub = this.Create(outboxEnabled: true);
        var first = new UserSnapshotDomainEvent(Guid.NewGuid(), "First", Guid.NewGuid());
        var middle = NewEvent();
        var last = new UserSnapshotDomainEvent(Guid.NewGuid(), "Last", Guid.NewGuid());

        // Act
        await pubSub.PublishAsync([first, middle, last], CancellationToken.None);

        // Assert
        Assert.Equal([first.EventId, middle.EventId, last.EventId], this.store.Entries.Select(x => x.Message.Id));
    }

    [Fact]
    public void Constructor_Parameters_DoNotAskWhichTopicsHaveSubscribers()
    {
        // Arrange
        var parameters = typeof(PubSubService).GetConstructors().SelectMany(x => x.GetParameters());

        // Act
        var subscriberParameters = parameters.Where(x => x.ParameterType.Name.Contains("Subscriber", StringComparison.Ordinal));

        // Assert
        Assert.Empty(subscriberParameters);
    }

    private PubSubService Create(bool outboxEnabled)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new PubSubOptions());

        options.Value.Outbox.Enable = outboxEnabled;

        return new PubSubService(this.messageMock.Object, options, this.resolverMock.Object, this.signalMock.Object, this.loggerMock.Object, this.store, this.transportMock.Object);
    }

    private static UserRegisteredEvent NewEvent() => new(Guid.NewGuid())
    {
        Name = "Code",
        User = "coded",
        Age = 30
    };
}
