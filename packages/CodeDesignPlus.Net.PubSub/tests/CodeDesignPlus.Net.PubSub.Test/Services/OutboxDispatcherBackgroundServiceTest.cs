using CodeDesignPlus.Net.Core.Abstractions;
using CodeDesignPlus.Net.Core.Abstractions.Outbox;
using CodeDesignPlus.Net.PubSub.Test.Helpers.Events;
using CodeDesignPlus.Net.PubSub.Test.Helpers.Services;
using PubSubService = CodeDesignPlus.Net.PubSub.Services.PubSubService;
using Moq;

namespace CodeDesignPlus.Net.PubSub.Test.Services;

/// <summary>
/// El despachador reclama por lotes, envía en un solo envío lo del mismo destino, borra lo enviado, reintenta lo que
/// falla con espera creciente y deja a la vista lo que agota sus intentos, sin descartarlo (pendings/245 y 794).
/// </summary>
public class OutboxDispatcherBackgroundServiceTest
{
    private const string Topic = "codedesignplus.xunit-pub-sub.v1.user.created";

    private const string OtherTopic = "codedesignplus.xunit-pub-sub.v1.user.deleted";

    private readonly InMemoryOutboxStore store = new();
    private readonly ListLogger<OutboxDispatcherBackgroundService> logger = new();
    private readonly PubSubOptions options = new();

    [Fact]
    public async Task DispatchPendingAsync_PendingMessage_SendsItWithTheSameIdAndBody()
    {
        // Arrange
        var message = NewMessage();
        var transport = new SingleSendTransport();

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        var sent = Assert.Single(transport.Sent);

        Assert.Equal((message.Id, message.Body), (sent.Id, sent.Body));
    }

    [Fact]
    public async Task DispatchPendingAsync_Sent_DeletesIt()
    {
        // Arrange
        await this.store.AddAsync([NewMessage(), NewMessage()], CancellationToken.None);

        // Act
        await this.Create(new SingleSendTransport()).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Empty(this.store.Entries);
    }

    [Fact]
    public async Task DispatchPendingAsync_TransportWithoutBatch_SendsOneByOneInOrder()
    {
        // Arrange
        var messages = Enumerable.Range(0, 5).Select(i => NewMessage(createdAt: SystemClock.Instance.GetCurrentInstant() - Duration.FromSeconds(10 - i))).ToList();
        var transport = new SingleSendTransport();

        await this.store.AddAsync(messages, CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Equal(messages.Select(x => x.Id), transport.Sent.Select(x => x.Id));
    }

    [Fact]
    public async Task DispatchPendingAsync_TransportWithoutBatchOneFails_TheOthersStillLeave()
    {
        // Arrange
        var failing = NewMessage();
        var transport = new SingleSendTransport(x => x.Id == failing.Id ? Task.FromException(new InvalidOperationException("Service Bus is down.")) : Task.CompletedTask);

        await this.store.AddAsync([NewMessage(), failing, NewMessage()], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        var entry = Assert.Single(this.store.Entries);

        Assert.Equal((failing.Id, 1), (entry.Message.Id, entry.Attempts));
    }

    [Fact]
    public async Task DispatchPendingAsync_BatchTransport_SendsOneBatchPerTopic()
    {
        // Arrange
        var transport = new BatchSendTransport();

        await this.store.AddAsync([NewMessage(Topic), NewMessage(OtherTopic), NewMessage(Topic), NewMessage(OtherTopic)], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Equal([(Topic, 2), (OtherTopic, 2)], transport.Batches.Select(x => (x.Select(y => y.Topic).Distinct().Single(), x.Count)).OrderBy(x => x.Item1 == OtherTopic));
    }

    [Fact]
    public async Task DispatchPendingAsync_MoreThanTheBatchSize_ClaimsAtMostTheBatchSizeAtATime()
    {
        // Arrange
        this.options.Outbox.BatchSize = 10;

        var transport = new BatchSendTransport();

        await this.store.AddAsync(Enumerable.Range(0, 25).Select(_ => NewMessage()).ToList(), CancellationToken.None);

        // Act
        var count = await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Equal((25, "10,10,5"), (count, string.Join(",", transport.Batches.Select(x => x.Count))));
    }

    [Fact]
    public async Task DispatchPendingAsync_BatchPartiallyFails_OnlyTheFailedOnesCountAnAttempt()
    {
        // Arrange
        var failing = NewMessage();
        var transport = new BatchSendTransport(batch => Task.FromResult<IReadOnlyList<OutboxSendFailure>>([.. batch.Where(x => x.Id == failing.Id).Select(x => new OutboxSendFailure(x, new InvalidOperationException("Too large.")))]));

        await this.store.AddAsync([NewMessage(), failing, NewMessage()], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        var entry = Assert.Single(this.store.Entries);

        Assert.Equal((failing.Id, "Pending", 1, "Too large."), (entry.Message.Id, entry.Status, entry.Attempts, entry.LastError));
    }

    [Fact]
    public async Task DispatchPendingAsync_BatchThrows_EveryMessageOfTheTopicIsRetriedLater()
    {
        // Arrange
        var transport = new BatchSendTransport(_ => throw new InvalidOperationException("Service Bus is down."));
        var before = SystemClock.Instance.GetCurrentInstant();

        await this.store.AddAsync([NewMessage(), NewMessage()], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.All(this.store.Entries, x => Assert.Equal(("Pending", 1, true), (x.Status, x.Attempts, x.NextAttemptAt >= before + Duration.FromSeconds(this.options.Outbox.InitialRetryDelaySeconds))));
    }

    [Fact]
    public async Task DispatchPendingAsync_OneTopicFails_TheOtherTopicIsDeleted()
    {
        // Arrange
        var transport = new BatchSendTransport(batch => batch[0].Topic == OtherTopic ? throw new InvalidOperationException("Service Bus is down.") : Task.FromResult<IReadOnlyList<OutboxSendFailure>>([]));
        var failing = NewMessage(OtherTopic);

        await this.store.AddAsync([NewMessage(Topic), failing], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Equal(failing.Id, Assert.Single(this.store.Entries).Message.Id);
    }

    [Fact]
    public async Task DispatchPendingAsync_TransportFails_KeepsItPendingForARetry()
    {
        // Arrange
        await this.store.AddAsync([NewMessage()], CancellationToken.None);

        var before = SystemClock.Instance.GetCurrentInstant();

        // Act
        await this.Create(Failing()).DispatchPendingAsync(CancellationToken.None);

        // Assert
        var entry = Assert.Single(this.store.Entries);

        Assert.Equal(("Pending", 1, "Service Bus is down.", true), (entry.Status, entry.Attempts, entry.LastError, entry.NextAttemptAt >= before + Duration.FromSeconds(this.options.Outbox.InitialRetryDelaySeconds)));
    }

    [Fact]
    public async Task DispatchPendingAsync_LastAttemptFails_LeavesItFailedAndVisible()
    {
        // Arrange
        this.options.Outbox.MaxAttempts = 1;

        await this.store.AddAsync([NewMessage()], CancellationToken.None);

        // Act
        await this.Create(Failing()).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Equal("Failed", Assert.Single(this.store.Entries).Status);
    }

    [Fact]
    public async Task DispatchPendingAsync_LastAttemptFails_LogsTheStableAlertMessage()
    {
        // Arrange
        this.options.Outbox.MaxAttempts = 1;

        var message = NewMessage();

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        await this.Create(Failing()).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Contains((LogLevel.Error, $"Outbox message exhausted: {message.EventName} {message.Id} of aggregate {message.AggregateId} to {message.Topic} failed 1 attempts and will not be retried."), this.logger.Entries);
    }

    [Fact]
    public async Task DispatchPendingAsync_PermanentFailure_LeavesItFailedAtTheFirstAttempt()
    {
        // Arrange
        var message = NewMessage();
        var transport = new BatchSendTransport(batch => Task.FromResult<IReadOnlyList<OutboxSendFailure>>([.. batch.Select(x => new OutboxSendFailure(x, new InvalidOperationException("Too large.")) { Permanent = true })]));

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        var entry = Assert.Single(this.store.Entries);

        Assert.Equal(("Failed", 1, "Too large."), (entry.Status, entry.Attempts, entry.LastError));
    }

    [Fact]
    public async Task DispatchPendingAsync_PermanentFailure_LogsTheStableAlertMessage()
    {
        // Arrange
        var message = NewMessage();
        var transport = new BatchSendTransport(batch => Task.FromResult<IReadOnlyList<OutboxSendFailure>>([.. batch.Select(x => new OutboxSendFailure(x, new InvalidOperationException("Too large.")) { Permanent = true })]));

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        await this.Create(transport).DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Contains((LogLevel.Error, $"Outbox message exhausted: {message.EventName} {message.Id} of aggregate {message.AggregateId} to {message.Topic} failed 1 attempts and will not be retried."), this.logger.Entries);
    }

    [Fact]
    public async Task DispatchPendingAsync_FailedMessage_IsNotSentAgain()
    {
        // Arrange
        this.options.Outbox.MaxAttempts = 1;

        await this.store.AddAsync([NewMessage()], CancellationToken.None);

        var dispatcher = this.Create(Failing());

        await dispatcher.DispatchPendingAsync(CancellationToken.None);

        // Act
        var count = await dispatcher.DispatchPendingAsync(CancellationToken.None);

        // Assert
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task DispatchPendingAsync_StoppingWhileSending_KeepsTheUnsentClaimedAndCountsNoAttempt()
    {
        // Arrange
        using var stopping = new CancellationTokenSource();
        var transport = new BatchSendTransport(_ =>
        {
            stopping.Cancel();

            return Task.FromResult<IReadOnlyList<OutboxSendFailure>>([]);
        });

        await this.store.AddAsync([NewMessage()], CancellationToken.None);

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Create(transport).DispatchPendingAsync(stopping.Token));

        // Assert
        var entry = Assert.Single(this.store.Entries);

        Assert.Equal((0, true), (entry.Attempts, entry.LockedUntil is not null));
    }

    [Fact]
    public async Task DispatchPendingAsync_TwoDispatchers_SendEachMessageOnce()
    {
        // Arrange
        this.options.Outbox.BatchSize = 7;

        var messages = Enumerable.Range(0, 50).Select(_ => NewMessage()).ToList();
        var transport = new SingleSendTransport(async _ => await Task.Yield());

        await this.store.AddAsync(messages, CancellationToken.None);

        // Act
        await Task.WhenAll(this.Create(transport).DispatchPendingAsync(CancellationToken.None), this.Create(transport).DispatchPendingAsync(CancellationToken.None));

        // Assert
        Assert.Equal(messages.Select(x => x.Id).Order(), transport.Sent.Select(x => x.Id).Order());
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 10)]
    [InlineData(3, 20)]
    [InlineData(8, 600)]
    [InlineData(19, 600)]
    public void RetryDelay_Attempts_DoublesUpToTheMaximum(int attempts, int expectedSeconds)
    {
        // Act
        var delay = OutboxDispatcherBackgroundService.RetryDelay(attempts, new OutboxOptions());

        // Assert
        Assert.Equal(Duration.FromSeconds(expectedSeconds), delay);
    }

    [Fact]
    public async Task StartAsync_WithoutStore_WarnsAndDoesNotRun()
    {
        // Arrange
        var dispatcher = new OutboxDispatcherBackgroundService(new OutboxSignal(), Microsoft.Extensions.Options.Options.Create(this.options), this.logger, null, new SingleSendTransport());

        // Act: since .NET 10 ExecuteAsync runs on its own task, so wait for it before stopping.
        await dispatcher.StartAsync(CancellationToken.None);
        await dispatcher.ExecuteTask!;
        await dispatcher.StopAsync(CancellationToken.None);

        // Assert
        Assert.Contains((LogLevel.Warning, "The outbox dispatcher is not running: there is no IOutboxStore or no IOutboxTransport."), this.logger.Entries);
    }

    [Fact]
    public async Task PublishThenDispatch_CallerCancelledAfterSaving_TheEventStillLeaves()
    {
        // Arrange: la petición se cortó entre guardar y publicar, como el contador del 242 (pendings/245).
        var resolver = new Mock<IDomainEventResolver>();
        var signal = new OutboxSignal();
        var transport = new SingleSendTransport();
        var @event = new UserRegisteredEvent(Guid.NewGuid()) { Name = "Code", User = "coded" };

        resolver.Setup(x => x.GetKeyDomainEvent(It.IsAny<Type>())).Returns("codedesignplus.xunit-pub-sub.v1.user.created");

        var pubSub = new PubSubService(Mock.Of<IMessage>(), Microsoft.Extensions.Options.Options.Create(this.options), resolver.Object, signal, Mock.Of<ILogger<PubSubService>>(), this.store, transport);

        using var dispatcher = new OutboxDispatcherBackgroundService(signal, Microsoft.Extensions.Options.Options.Create(this.options), this.logger, this.store, transport);

        await dispatcher.StartAsync(CancellationToken.None);

        // Act
        await pubSub.PublishAsync(@event, new CancellationToken(canceled: true));

        await WaitUntilAsync(() => this.store.Entries.Count == 0);

        await dispatcher.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(@event.EventId, Assert.Single(transport.Sent).Id);
    }

    private OutboxDispatcherBackgroundService Create(IOutboxTransport transport)
    {
        return new OutboxDispatcherBackgroundService(new OutboxSignal(), Microsoft.Extensions.Options.Options.Create(this.options), this.logger, this.store, transport);
    }

    private static SingleSendTransport Failing()
    {
        return new SingleSendTransport(_ => Task.FromException(new InvalidOperationException("Service Bus is down.")));
    }

    private static OutboxMessage NewMessage(string topic = Topic, Instant? createdAt = null)
    {
        return new OutboxMessage(Guid.NewGuid(), topic, nameof(UserRegisteredEvent), Guid.NewGuid(), "{}", [], createdAt ?? SystemClock.Instance.GetCurrentInstant(), 0);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
    }
}
