using CodeDesignPlus.Net.Core.Abstractions.Outbox;
using CodeDesignPlus.Net.Mongo.Extensions;
using CodeDesignPlus.Net.Mongo.Outbox;
using CodeDesignPlus.Net.xUnit.Containers.MongoContainer;
using MongoDB.Bson;
using MongoDB.Driver;

namespace CodeDesignPlus.Net.Mongo.Test.Outbox;

/// <summary>
/// La bandeja de salida en la base del micro: las réplicas reclaman por lotes sin llevarse dos veces el mismo mensaje, lo
/// que falla se reprograma, lo agotado se queda y lo enviado se borra (pendings/245 y 794).
/// </summary>
[Collection(MongoCollectionFixture.Collection)]
public class MongoOutboxStoreTest
{
    private static readonly Duration Lease = Duration.FromMinutes(2);

    private readonly MongoOutboxStore store;
    private readonly IMongoCollection<BsonDocument> collection;

    public MongoOutboxStoreTest(MongoCollectionFixture fixture)
    {
        MongoSerializerRegistration.RegisterSerializers();

        // Una base por prueba: el reclamo toma el pendiente más antiguo de toda la colección.
        var options = OptionsUtil.GetOptions(fixture.Container.Port);

        options.Database = $"outbox{Guid.NewGuid():N}";

        var client = new MongoClient(options.ConnectionString);

        this.store = new MongoOutboxStore(client, Microsoft.Extensions.Options.Options.Create(options));
        this.collection = client.GetDatabase(options.Database).GetCollection<BsonDocument>(MongoOutboxStore.CollectionName);
    }

    [Fact]
    public async Task LeaseBatchAsync_Enqueued_ReturnsTheMessagesAsTheyWereEnqueued()
    {
        // Arrange
        var message = NewMessage();

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        var leased = Assert.Single(await this.store.LeaseBatchAsync("replica-a", 10, Lease, CancellationToken.None));

        // Assert
        Assert.Equal((message.Id, message.Topic, message.EventName, message.AggregateId, message.Body, "value", 0), (leased.Id, leased.Topic, leased.EventName, leased.AggregateId, leased.Body, leased.Headers["traceparent"], leased.Attempts));
    }

    [Fact]
    public async Task LeaseBatchAsync_MoreThanTheMaximum_ReturnsTheFirstDueInOrder()
    {
        // Arrange
        var now = SystemClock.Instance.GetCurrentInstant();
        var messages = Enumerable.Range(0, 5).Select(i => NewMessage(now - Duration.FromSeconds(10 - i))).ToList();

        await this.store.AddAsync([.. messages.AsEnumerable().Reverse()], CancellationToken.None);

        // Act
        var leased = await this.store.LeaseBatchAsync("replica-a", 3, Lease, CancellationToken.None);

        // Assert
        Assert.Equal(messages.Take(3).Select(x => x.Id), leased.Select(x => x.Id));
    }

    [Fact]
    public async Task LeaseBatchAsync_Empty_ReturnsNothing()
    {
        // Act
        var leased = await this.store.LeaseBatchAsync("replica-a", 10, Lease, CancellationToken.None);

        // Assert
        Assert.Empty(leased);
    }

    [Fact]
    public async Task LeaseBatchAsync_AlreadyLeased_ReturnsNothingToAnotherReplica()
    {
        // Arrange
        await this.store.AddAsync([NewMessage(), NewMessage()], CancellationToken.None);

        await this.store.LeaseBatchAsync("replica-a", 10, Lease, CancellationToken.None);

        // Act
        var leased = await this.store.LeaseBatchAsync("replica-b", 10, Lease, CancellationToken.None);

        // Assert
        Assert.Empty(leased);
    }

    [Fact]
    public async Task LeaseBatchAsync_PartlyLeased_AnotherReplicaTakesOnlyTheRest()
    {
        // Arrange
        var messages = Enumerable.Range(0, 5).Select(_ => NewMessage()).ToList();

        await this.store.AddAsync(messages, CancellationToken.None);

        var first = await this.store.LeaseBatchAsync("replica-a", 2, Lease, CancellationToken.None);

        // Act
        var second = await this.store.LeaseBatchAsync("replica-b", 10, Lease, CancellationToken.None);

        // Assert
        Assert.Equal(messages.Select(x => x.Id).Order(), first.Concat(second).Select(x => x.Id).Order());
    }

    [Fact]
    public async Task ClaimAsync_CandidatesTakenByAnotherReplicaAfterTheSearch_ClaimsNone()
    {
        // Arrange: la réplica A buscó los candidatos y, antes de reclamarlos, la B se los llevó.
        await this.store.AddAsync([NewMessage(), NewMessage()], CancellationToken.None);

        var now = SystemClock.Instance.GetCurrentInstant();
        var candidates = await this.store.FindCandidatesAsync(now, 10, CancellationToken.None);

        await this.store.LeaseBatchAsync("replica-b", 10, Lease, CancellationToken.None);

        // Act
        var claimed = await this.store.ClaimAsync(candidates, "replica-a/token", now, Lease, CancellationToken.None);

        // Assert
        Assert.Empty(claimed);
    }

    [Fact]
    public async Task ClaimAsync_OneCandidateTakenByAnotherReplica_ClaimsOnlyTheRest()
    {
        // Arrange
        var messages = new[] { NewMessage(), NewMessage(), NewMessage() };

        await this.store.AddAsync(messages, CancellationToken.None);

        var now = SystemClock.Instance.GetCurrentInstant();
        var candidates = await this.store.FindCandidatesAsync(now, 10, CancellationToken.None);

        await this.store.ClaimAsync([messages[1].Id], "replica-b/token", now, Lease, CancellationToken.None);

        // Act
        var claimed = await this.store.ClaimAsync(candidates, "replica-a/token", now, Lease, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { messages[0].Id, messages[2].Id }.Order(), claimed.Select(x => x.Id).Order());
    }

    [Fact]
    public async Task LeaseBatchAsync_LeaseExpired_AnotherReplicaTakesThem()
    {
        // Arrange: la réplica que los reclamó murió a mitad del envío.
        var messages = new[] { NewMessage(), NewMessage() };

        await this.store.AddAsync(messages, CancellationToken.None);

        await this.store.LeaseBatchAsync("replica-a", 10, Duration.FromMilliseconds(1), CancellationToken.None);

        await Task.Delay(50);

        // Act
        var leased = await this.store.LeaseBatchAsync("replica-b", 10, Lease, CancellationToken.None);

        // Assert
        Assert.Equal(messages.Select(x => x.Id).Order(), leased.Select(x => x.Id).Order());
    }

    [Fact]
    public async Task LeaseBatchAsync_ConcurrentReplicas_EachMessageLeasedOnceAndNoneLost()
    {
        // Arrange
        var messages = Enumerable.Range(0, 600).Select(_ => NewMessage()).ToList();
        var leased = new System.Collections.Concurrent.ConcurrentBag<Guid>();

        await this.store.AddAsync(messages, CancellationToken.None);

        // Act: ocho réplicas reclaman lotes de 25 a la vez hasta vaciar la bandeja, como despachadores que compiten.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(async () =>
        {
            while (true)
            {
                var batch = await this.store.LeaseBatchAsync($"replica-{i}", 25, Lease, CancellationToken.None);

                if (batch.Count == 0)
                {
                    break;
                }

                foreach (var message in batch)
                {
                    leased.Add(message.Id);
                }
            }
        })));

        // Assert
        Assert.Equal(messages.Select(x => x.Id).Order(), leased.Order());
    }

    [Fact]
    public async Task LeaseBatchAsync_ConcurrentDispatchers_SendEachMessageOnceAndEmptyTheOutbox()
    {
        // Arrange
        var messages = Enumerable.Range(0, 400).Select(_ => NewMessage()).ToList();
        var sent = new System.Collections.Concurrent.ConcurrentBag<Guid>();

        await this.store.AddAsync(messages, CancellationToken.None);

        // Act: cuatro despachadores reclaman, "envían" y borran lo enviado.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Task.Run(async () =>
        {
            while (true)
            {
                var batch = await this.store.LeaseBatchAsync($"dispatcher-{i}", 30, Lease, CancellationToken.None);

                if (batch.Count == 0)
                {
                    break;
                }

                foreach (var message in batch)
                {
                    sent.Add(message.Id);
                }

                await this.store.DeleteSentAsync([.. batch.Select(x => x.Id)], CancellationToken.None);
            }
        })));

        // Assert
        var remaining = await this.collection.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);

        Assert.Equal((string.Join(",", messages.Select(x => x.Id).Order()), 0L), (string.Join(",", sent.Order()), remaining));
    }

    [Fact]
    public async Task AddAsync_SameEventTwice_KeepsOne()
    {
        // Arrange
        var message = NewMessage();

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        await this.store.AddAsync([message, NewMessage()], CancellationToken.None);

        // Assert
        Assert.Equal(2, await this.collection.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [Fact]
    public async Task DeleteSentAsync_Sent_RemovesOnlyThose()
    {
        // Arrange
        var sent = new[] { NewMessage(), NewMessage() };
        var other = NewMessage();

        await this.store.AddAsync([.. sent, other], CancellationToken.None);

        // Act
        await this.store.DeleteSentAsync([.. sent.Select(x => x.Id)], CancellationToken.None);

        // Assert
        var remaining = await this.collection.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();

        Assert.Equal(other.Id, Assert.Single(remaining)["_id"].AsGuid);
    }

    [Fact]
    public async Task DeleteSentAsync_Sent_IsNotLeasedAgain()
    {
        // Arrange
        var message = NewMessage();

        await this.store.AddAsync([message], CancellationToken.None);

        await this.store.LeaseBatchAsync("replica-a", 10, Duration.FromMilliseconds(1), CancellationToken.None);

        // Act
        await this.store.DeleteSentAsync([message.Id], CancellationToken.None);

        // Assert
        await Task.Delay(50);

        Assert.Empty(await this.store.LeaseBatchAsync("replica-b", 10, Lease, CancellationToken.None));
    }

    [Fact]
    public async Task MarkFailedAsync_WithNextAttempt_WaitsUntilThen()
    {
        // Arrange
        var message = NewMessage();

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        await this.store.MarkFailedAsync(message.Id, "Service Bus is down.", SystemClock.Instance.GetCurrentInstant() + Duration.FromHours(1), CancellationToken.None);

        // Assert
        Assert.Empty(await this.store.LeaseBatchAsync("replica-a", 10, Lease, CancellationToken.None));
    }

    [Fact]
    public async Task MarkFailedAsync_NextAttemptDue_LeasedWithTheAttemptCounted()
    {
        // Arrange
        var message = NewMessage();

        await this.store.AddAsync([message], CancellationToken.None);

        await this.store.LeaseBatchAsync("replica-a", 10, Lease, CancellationToken.None);

        // Act
        await this.store.MarkFailedAsync(message.Id, "Service Bus is down.", SystemClock.Instance.GetCurrentInstant(), CancellationToken.None);

        // Assert
        var leased = Assert.Single(await this.store.LeaseBatchAsync("replica-b", 10, Lease, CancellationToken.None));

        Assert.Equal(1, leased.Attempts);
    }

    [Fact]
    public async Task MarkFailedAsync_RetryLater_DoesNotBlockTheNewerMessages()
    {
        // Arrange: el reintento se programa más tarde y los que llegaron después salen antes.
        var now = SystemClock.Instance.GetCurrentInstant();
        var failing = NewMessage(now - Duration.FromMinutes(5));
        var newer = NewMessage(now - Duration.FromMinutes(1));

        await this.store.AddAsync([failing, newer], CancellationToken.None);

        await this.store.MarkFailedAsync(failing.Id, "Service Bus is down.", now + Duration.FromMinutes(10), CancellationToken.None);

        // Act
        var leased = await this.store.LeaseBatchAsync("replica-a", 1, Lease, CancellationToken.None);

        // Assert
        Assert.Equal(newer.Id, Assert.Single(leased).Id);
    }

    [Fact]
    public async Task MarkFailedAsync_Exhausted_StaysFailedAndIsNotLeased()
    {
        // Arrange
        var message = NewMessage();

        await this.store.AddAsync([message], CancellationToken.None);

        // Act
        await this.store.MarkFailedAsync(message.Id, "Service Bus is down.", null, CancellationToken.None);

        // Assert
        var document = await this.collection.Find(new BsonDocument("_id", new BsonBinaryData(message.Id, GuidRepresentation.Standard))).SingleAsync();
        var leased = await this.store.LeaseBatchAsync("replica-a", 10, Lease, CancellationToken.None);

        Assert.Equal(("Failed", "Service Bus is down.", 0), (document["Status"].AsString, document["LastError"].AsString, leased.Count));
    }

    [Fact]
    public async Task EnsureIndexesAsync_NewOutbox_CreatesOnlyThePendingIndex()
    {
        // Act
        await this.store.EnsureIndexesAsync(CancellationToken.None);

        // Assert
        var names = (await (await this.collection.Indexes.ListAsync()).ToListAsync()).Select(x => x["name"].AsString).Order();

        Assert.Equal(["_id_", MongoOutboxStore.PendingIndexName], names);
    }

    [Fact]
    public async Task EnsureIndexesAsync_OutboxWithTheOldTtlIndex_DoesNotFail()
    {
        // Arrange: una bandeja creada por la versión que guardaba lo enviado siete días.
        await this.collection.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(new BsonDocument("SentAt", 1), new CreateIndexOptions { Name = "SentAt_ttl", ExpireAfter = TimeSpan.FromDays(7) }));

        // Act
        var exception = await Record.ExceptionAsync(() => this.store.EnsureIndexesAsync(CancellationToken.None));

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public async Task LeaseBatchAsync_SortedByNextAttempt_UsesThePendingIndexWithoutSortingInMemory()
    {
        // Arrange
        await this.store.EnsureIndexesAsync(CancellationToken.None);
        await this.store.AddAsync([.. Enumerable.Range(0, 50).Select(_ => NewMessage())], CancellationToken.None);

        var now = DateTime.UtcNow;
        var explain = new BsonDocument
        {
            {
                "explain", new BsonDocument
                {
                    { "find", MongoOutboxStore.CollectionName },
                    { "filter", new BsonDocument { { "Status", "Pending" }, { "NextAttemptAt", new BsonDocument("$lte", now) }, { "$or", new BsonArray { new BsonDocument("LockedUntil", BsonNull.Value), new BsonDocument("LockedUntil", new BsonDocument("$lt", now)) } } } },
                    { "sort", new BsonDocument("NextAttemptAt", 1) },
                    { "limit", 10 }
                }
            },
            { "verbosity", "queryPlanner" }
        };

        // Act
        var plan = (await this.collection.Database.RunCommandAsync<BsonDocument>(explain))["queryPlanner"]["winningPlan"].ToJson();

        // Assert
        Assert.Equal((true, false), (plan.Contains(MongoOutboxStore.PendingIndexName), plan.Contains("\"SORT\"")));
    }

    [Fact]
    public async Task GetStatsAsync_EmptyOutbox_ReturnsZerosAndNoOldest()
    {
        // Act
        var stats = await this.store.GetStatsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(new OutboxStats(0, null, 0), stats);
    }

    [Fact]
    public async Task GetStatsAsync_PendingAndExhausted_CountsEachByItsStatus()
    {
        // Arrange: tres pendientes, uno de ellos reclamado por una réplica, y dos agotados.
        var messages = Enumerable.Range(0, 5).Select(_ => NewMessage()).ToList();

        await this.store.AddAsync(messages, CancellationToken.None);
        await this.store.MarkFailedAsync(messages[0].Id, "Service Bus is down.", null, CancellationToken.None);
        await this.store.MarkFailedAsync(messages[1].Id, "Service Bus is down.", null, CancellationToken.None);
        await this.store.LeaseBatchAsync("replica-a", 1, Lease, CancellationToken.None);

        // Act
        var stats = await this.store.GetStatsAsync(CancellationToken.None);

        // Assert
        Assert.Equal((3L, 2L), (stats.Pending, stats.Failed));
    }

    [Fact]
    public async Task GetStatsAsync_RetriedAndExhaustedMessages_ReturnsTheOldestPendingByCreation()
    {
        // Arrange: el más viejo de todos agotó sus intentos y no cuenta; el pendiente más viejo espera un reintento, así
        // que el siguiente en salir (por NextAttemptAt) es otro.
        var now = Instant.FromUnixTimeSeconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeSeconds());
        var exhausted = NewMessage(now - Duration.FromHours(3));
        var retried = NewMessage(now - Duration.FromHours(2));
        var newer = NewMessage(now - Duration.FromHours(1));

        await this.store.AddAsync([newer, exhausted, retried], CancellationToken.None);
        await this.store.MarkFailedAsync(exhausted.Id, "Service Bus is down.", null, CancellationToken.None);
        await this.store.MarkFailedAsync(retried.Id, "Service Bus is down.", now + Duration.FromMinutes(10), CancellationToken.None);

        // Act
        var stats = await this.store.GetStatsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(new OutboxStats(2, retried.CreatedAt, 1), stats);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Failed")]
    public async Task GetStatsAsync_CountByStatus_UsesThePendingIndex(string status)
    {
        // Arrange
        await this.store.EnsureIndexesAsync(CancellationToken.None);
        await this.store.AddAsync([.. Enumerable.Range(0, 50).Select(_ => NewMessage())], CancellationToken.None);

        var explain = new BsonDocument
        {
            { "explain", new BsonDocument { { "count", MongoOutboxStore.CollectionName }, { "query", new BsonDocument("Status", status) } } },
            { "verbosity", "queryPlanner" }
        };

        // Act
        var plan = (await this.collection.Database.RunCommandAsync<BsonDocument>(explain))["queryPlanner"]["winningPlan"].ToJson();

        // Assert
        Assert.Equal((true, false), (plan.Contains(MongoOutboxStore.PendingIndexName), plan.Contains("COLLSCAN")));
    }

    [Fact]
    public async Task GetStatsAsync_OldestPending_ReadsOnlyThePendingIndexWithoutTheDocuments()
    {
        // Arrange
        await this.store.EnsureIndexesAsync(CancellationToken.None);
        await this.store.AddAsync([.. Enumerable.Range(0, 50).Select(_ => NewMessage())], CancellationToken.None);

        var explain = new BsonDocument
        {
            {
                "explain", new BsonDocument
                {
                    { "find", MongoOutboxStore.CollectionName },
                    { "filter", new BsonDocument("Status", "Pending") },
                    { "sort", new BsonDocument("CreatedAt", 1) },
                    { "projection", new BsonDocument { { "CreatedAt", 1 }, { "_id", 0 } } },
                    { "limit", 1 }
                }
            },
            { "verbosity", "queryPlanner" }
        };

        // Act
        var plan = (await this.collection.Database.RunCommandAsync<BsonDocument>(explain))["queryPlanner"]["winningPlan"].ToJson();

        // Assert
        Assert.Equal((true, false, false), (plan.Contains(MongoOutboxStore.PendingIndexName), plan.Contains("COLLSCAN"), plan.Contains("\"FETCH\"")));
    }

    private static OutboxMessage NewMessage(Instant? createdAt = null)
    {
        return new OutboxMessage(Guid.NewGuid(), "codedesignplus.ms-test.v1.client.created", "ClientCreatedDomainEvent", Guid.NewGuid(), "{\"Name\":\"Code\"}", new Dictionary<string, string> { ["traceparent"] = "value" }, createdAt ?? SystemClock.Instance.GetCurrentInstant(), 0);
    }
}
