using Azure.Messaging.ServiceBus;
using CodeDesignPlus.Net.Core.Abstractions.Outbox;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CodeDesignPlus.Net.ServiceBus.Test.Services;

/// <summary>
/// La bandeja de salida envía en lotes de Service Bus por topic: un lote que no cabe se parte y lo que falla lo cuenta
/// cada mensaje por su cuenta (pendings/794).
/// </summary>
public class ServiceBusPubSubServiceBatchTest
{
    private const string Topic = "codedesignplus.ms-test.v1.user.created";

    private readonly Mock<IServiceBusClientProvider> clientProvider = new();
    private readonly Mock<IEntityProvisioner> entityProvisioner = new();
    private readonly Mock<ServiceBusSender> sender = new();
    private readonly List<List<ServiceBusMessage>> sentBatches = [];
    private readonly Dictionary<ServiceBusMessageBatch, List<ServiceBusMessage>> openBatches = [];

    private int batchCapacity = 100;
    private Func<int, Exception?> failSendNumber = _ => null;

    public ServiceBusPubSubServiceBatchTest()
    {
        this.clientProvider.Setup(x => x.GetSender(It.IsAny<string>())).Returns(this.sender.Object);

        // Cada lote admite batchCapacity mensajes; el que se llama "Huge" no cabe nunca.
        this.sender
            .Setup(x => x.CreateMessageBatchAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                var store = new List<ServiceBusMessage>();
                var batch = ServiceBusModelFactory.ServiceBusMessageBatch(256 * 1024, store, tryAddCallback: m => m.Subject != "Huge" && store.Count < this.batchCapacity);

                this.openBatches[batch] = store;

                return ValueTask.FromResult(batch);
            });

        this.sender
            .Setup(x => x.SendMessagesAsync(It.IsAny<ServiceBusMessageBatch>(), It.IsAny<CancellationToken>()))
            .Returns<ServiceBusMessageBatch, CancellationToken>((batch, _) =>
            {
                var exception = this.failSendNumber(this.sentBatches.Count + 1);

                this.sentBatches.Add([.. this.openBatches[batch]]);

                return exception is null ? Task.CompletedTask : Task.FromException(exception);
            });
    }

    [Fact]
    public async Task SendBatchAsync_FitsInOneBatch_SendsOnceWithTheSameIds()
    {
        // Arrange
        var messages = NewMessages(3);

        // Act
        var failures = await this.BuildService().SendBatchAsync(messages, CancellationToken.None);

        // Assert
        Assert.Equal((0, Ids(messages)), (failures.Count, string.Join(",", Assert.Single(this.sentBatches).Select(x => x.MessageId))));
    }

    [Fact]
    public async Task SendBatchAsync_DoesNotFitInOneBatch_SplitsItInOrder()
    {
        // Arrange
        this.batchCapacity = 2;

        var messages = NewMessages(5);

        // Act
        await this.BuildService().SendBatchAsync(messages, CancellationToken.None);

        // Assert
        Assert.Equal(("2,2,1", Ids(messages)), (string.Join(",", this.sentBatches.Select(x => x.Count)), string.Join(",", this.sentBatches.SelectMany(x => x).Select(x => x.MessageId))));
    }

    [Fact]
    public async Task SendBatchAsync_OneBatchFails_OnlyItsMessagesFail()
    {
        // Arrange
        this.batchCapacity = 2;
        this.failSendNumber = number => number == 2 ? new InvalidOperationException("Service Bus is down.") : null;

        var messages = NewMessages(5);

        // Act
        var failures = await this.BuildService().SendBatchAsync(messages, CancellationToken.None);

        // Assert
        Assert.Equal(($"{messages[2].Id},{messages[3].Id}", 3), (string.Join(",", failures.Select(x => x.Message.Id)), this.sentBatches.Count));
    }

    [Fact]
    public async Task SendBatchAsync_BodyTooLarge_FailsOnlyThatMessage()
    {
        // Arrange
        var messages = NewMessages(2);
        var large = NewMessage(new string('x', ServiceBusPubSubService.MaxMessageSizeBytes + 1));

        // Act
        var failures = await this.BuildService().SendBatchAsync([messages[0], large, messages[1]], CancellationToken.None);

        // Assert
        var failure = Assert.Single(failures);

        Assert.Equal((large.Id, true, 2), (failure.Message.Id, failure.Exception is ServiceBusPubSubException, Assert.Single(this.sentBatches).Count));
    }

    [Fact]
    public async Task SendBatchAsync_DoesNotFitAloneInABatch_FailsOnlyThatMessage()
    {
        // Arrange
        var messages = NewMessages(2);
        var huge = NewMessage("{}", "Huge");

        // Act
        var failures = await this.BuildService().SendBatchAsync([messages[0], huge, messages[1]], CancellationToken.None);

        // Assert
        Assert.Equal((huge.Id, Ids(messages)), (Assert.Single(failures).Message.Id, string.Join(",", this.sentBatches.SelectMany(x => x).Select(x => x.MessageId))));
    }

    [Fact]
    public async Task SendBatchAsync_BodyTooLarge_IsPermanent()
    {
        // Arrange
        var large = NewMessage(new string('x', ServiceBusPubSubService.MaxMessageSizeBytes + 1));

        // Act
        var failures = await this.BuildService().SendBatchAsync([large], CancellationToken.None);

        // Assert
        Assert.True(Assert.Single(failures).Permanent);
    }

    [Fact]
    public async Task SendBatchAsync_DoesNotFitAloneInABatch_IsPermanent()
    {
        // Arrange
        var huge = NewMessage("{}", "Huge");

        // Act
        var failures = await this.BuildService().SendBatchAsync([huge], CancellationToken.None);

        // Assert
        Assert.True(Assert.Single(failures).Permanent);
    }

    [Fact]
    public async Task SendBatchAsync_DoesNotFitInANewBatchAfterAFullOne_IsPermanent()
    {
        // Arrange
        this.batchCapacity = 1;

        var messages = NewMessages(1);
        var huge = NewMessage("{}", "Huge");

        // Act
        var failures = await this.BuildService().SendBatchAsync([messages[0], huge], CancellationToken.None);

        // Assert
        Assert.Equal((huge.Id, true), (Assert.Single(failures).Message.Id, failures[0].Permanent));
    }

    [Fact]
    public async Task SendBatchAsync_SendFails_IsNotPermanent()
    {
        // Arrange
        this.failSendNumber = _ => new InvalidOperationException("Service Bus is down.");

        var messages = NewMessages(2);

        // Act
        var failures = await this.BuildService().SendBatchAsync(messages, CancellationToken.None);

        // Assert
        Assert.All(failures, x => Assert.False(x.Permanent));
    }

    [Fact]
    public async Task SendBatchAsync_TopicCannotBeCreated_EveryMessageFails()
    {
        // Arrange
        var messages = NewMessages(3);

        this.entityProvisioner.Setup(x => x.EnsureTopicAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Unauthorized."));

        // Act
        var failures = await this.BuildService().SendBatchAsync(messages, CancellationToken.None);

        // Assert
        Assert.Equal(messages.Select(x => x.Id), failures.Select(x => x.Message.Id));
    }

    [Fact]
    public async Task SendBatchAsync_TwoTopics_SendsOneBatchPerTopic()
    {
        // Arrange
        var created = NewMessage();
        var deleted = NewMessage() with { Topic = "codedesignplus.ms-test.v1.user.deleted" };

        // Act
        await this.BuildService().SendBatchAsync([created, deleted, NewMessage()], CancellationToken.None);

        // Assert
        Assert.Equal("2,1", string.Join(",", this.sentBatches.Select(x => x.Count)));
    }

    private ServiceBusPubSubService BuildService()
    {
        return new ServiceBusPubSubService(NullLogger<ServiceBusPubSubService>.Instance, Mock.Of<IServiceProvider>(), Mock.Of<IDomainEventResolver>(), this.clientProvider.Object, Mock.Of<ISubscriptionNameResolver>(), this.entityProvisioner.Object, Microsoft.Extensions.Options.Options.Create(ConfigurationUtil.CoreOptions), Microsoft.Extensions.Options.Options.Create(new ServiceBusOptions { Enable = true, FullyQualifiedNamespace = "contoso.servicebus.windows.net" }));
    }

    private static string Ids(IEnumerable<OutboxMessage> messages)
    {
        return string.Join(",", messages.Select(x => x.Id));
    }

    private static List<OutboxMessage> NewMessages(int count)
    {
        return [.. Enumerable.Range(0, count).Select(_ => NewMessage())];
    }

    private static OutboxMessage NewMessage(string body = "{}", string eventName = "UserCreatedDomainEvent")
    {
        return new OutboxMessage(Guid.NewGuid(), Topic, eventName, Guid.NewGuid(), body, [], SystemClock.Instance.GetCurrentInstant(), 0);
    }
}
