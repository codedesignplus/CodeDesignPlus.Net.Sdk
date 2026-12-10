// Banco de la bandeja de salida (Kappali pendings/794).
//
// Siembra una colección Outbox con la forma de producción (un histórico de enviados y una ráfaga de pendientes) y la
// vacía con N despachadores concurrentes a través de un transporte falso que tarda lo que Service Bus (10 ms por envío),
// midiendo cada operación de base por separado.
//
// --variant before: el despacho anterior, reproducido aquí porque el SDK ya no lo tiene: findAndModify del pendiente más
//                   antiguo ordenado por CreatedAt, un envío por mensaje y updateOne a Sent.
// --variant after:  el despacho actual con el MongoOutboxStore real: LeaseBatchAsync, un envío por topic y
//                   DeleteSentAsync, como OutboxDispatcherBackgroundService.
var arguments = Args.Parse(args);

TimerResolution.Raise();
MongoSerializerRegistration.RegisterSerializers();

var settings = MongoClientSettings.FromConnectionString(arguments.Get("conn", "mongodb://localhost:27099"));
settings.MaxConnectionPoolSize = 50;

var client = new MongoClient(settings);
var databaseName = arguments.Get("db", "outboxbench");
var store = new MongoOutboxStore(client, Microsoft.Extensions.Options.Options.Create(new MongoOptions { ConnectionString = "unused", Database = databaseName }));
var database = client.GetDatabase(databaseName);
var collection = database.GetCollection<BsonDocument>(MongoOutboxStore.CollectionName);

var variant = arguments.Get("variant", "after");
var dispatchers = int.Parse(arguments.Get("dispatchers", "1"));
var pending = int.Parse(arguments.Get("pending", "30000"));
var sent = int.Parse(arguments.Get("sent", "120000"));
var maxSeconds = double.Parse(arguments.Get("seconds", "60"));
var batchSize = int.Parse(arguments.Get("batch", "100"));
var sendMs = int.Parse(arguments.Get("send-ms", "10"));
var label = arguments.Get("label", $"{variant}/{dispatchers}d/batch{batchSize}");
var resultsFile = arguments.Get("out", null);

if (variant is not ("before" or "after"))
{
    throw new ArgumentException($"Unknown variant {variant}: use before or after.");
}

await Seeding.SeedAsync(database, collection, store, variant, pending, sent);

var pendingFilter = new BsonDocument("Status", "Pending");
var pendingBefore = await collection.CountDocumentsAsync(pendingFilter);
var stats = await database.RunCommandAsync<BsonDocument>(new BsonDocument("collStats", MongoOutboxStore.CollectionName));

Console.WriteLine($"[{label}] collection: count={stats["count"]} avgObjSize={stats["avgObjSize"]} B, totalIndexSize={stats["totalIndexSize"].ToInt64() / 1024} KiB, pending={pendingBefore}");

var timings = new Timings();
var clock = Stopwatch.StartNew();
var dispatched = 0L;

var tasks = Enumerable.Range(0, dispatchers).Select(i => Task.Run(async () =>
{
    var dispatcher = new Dispatcher(store, collection, timings, $"bench/{i}/{Guid.NewGuid():N}", sendMs, batchSize);

    while (clock.Elapsed.TotalSeconds < maxSeconds)
    {
        var count = variant == "before" ? await dispatcher.BeforeAsync() : await dispatcher.AfterAsync();

        if (count == 0)
        {
            break;
        }

        Interlocked.Add(ref dispatched, count);
    }
})).ToArray();

await Task.WhenAll(tasks);

var elapsed = clock.Elapsed.TotalSeconds;
var pendingAfter = await collection.CountDocumentsAsync(pendingFilter);
var rate = dispatched / elapsed;

Console.WriteLine($"[{label}] dispatched={dispatched} in {elapsed:F1}s => {rate:F1} events/s; pending {pendingBefore} -> {pendingAfter}");

foreach (var line in timings.Report(dispatched))
{
    Console.WriteLine($"[{label}]   {line}");
}

if (resultsFile is not null)
{
    var row = new { label, variant, dispatchers, batchSize, sendMs, pendingBefore, sentHistory = sent, dispatched, seconds = Math.Round(elapsed, 1), eventsPerSecond = Math.Round(rate, 1), operations = timings.Summary(dispatched) };

    await File.AppendAllTextAsync(resultsFile, JsonSerializer.Serialize(row) + Environment.NewLine);
}

/// <summary>
/// Un paso del bucle de un despachador, con el despacho anterior o con el actual.
/// </summary>
internal sealed class Dispatcher(MongoOutboxStore store, IMongoCollection<BsonDocument> collection, Timings timings, string owner, int sendMs, int batchSize)
{
    private static readonly Duration Lease = Duration.FromSeconds(120);

    /// <summary>
    /// El despacho anterior: reclama el pendiente más antiguo con findAndModify, lo envía y lo marca Sent.
    /// </summary>
    /// <returns>1 si despachó uno, 0 si no quedaba ninguno.</returns>
    public async Task<int> BeforeAsync()
    {
        BsonDocument document;

        using (timings.Measure("lease findAndModify"))
        {
            var now = DateTime.UtcNow;
            var filter = new BsonDocument
            {
                { "Status", "Pending" },
                { "NextAttemptAt", new BsonDocument("$lte", now) },
                { "$or", new BsonArray { new BsonDocument("LockedUntil", BsonNull.Value), new BsonDocument("LockedUntil", new BsonDocument("$lt", now)) } }
            };
            var update = new BsonDocument("$set", new BsonDocument { { "LockedUntil", now + Lease.ToTimeSpan() }, { "LockedBy", owner } });
            var options = new FindOneAndUpdateOptions<BsonDocument> { Sort = new BsonDocument("CreatedAt", 1), ReturnDocument = ReturnDocument.After };

            document = await collection.FindOneAndUpdateAsync<BsonDocument>(filter, update, options);
        }

        if (document is null)
        {
            return 0;
        }

        using (timings.Measure("send (fake transport)"))
        {
            await Task.Delay(sendMs);
        }

        using (timings.Measure("mark updateOne"))
        {
            var update = new BsonDocument("$set", new BsonDocument { { "Status", "Sent" }, { "SentAt", DateTime.UtcNow }, { "LockedUntil", BsonNull.Value }, { "LockedBy", BsonNull.Value } });

            await collection.UpdateOneAsync(new BsonDocument("_id", document["_id"]), update);
        }

        return 1;
    }

    /// <summary>
    /// El despacho actual: reclama un lote, hace un envío por topic y borra lo enviado.
    /// </summary>
    /// <returns>Cuántos despachó, 0 si no quedaba ninguno.</returns>
    public async Task<int> AfterAsync()
    {
        IReadOnlyList<OutboxMessage> messages;

        using (timings.Measure("lease LeaseBatchAsync"))
        {
            messages = await store.LeaseBatchAsync(owner, batchSize, Lease, CancellationToken.None);
        }

        if (messages.Count == 0)
        {
            return 0;
        }

        foreach (var _ in messages.GroupBy(x => x.Topic))
        {
            using (timings.Measure("send batch per topic (fake transport)"))
            {
                await Task.Delay(sendMs);
            }
        }

        using (timings.Measure("delete DeleteSentAsync"))
        {
            await store.DeleteSentAsync([.. messages.Select(x => x.Id)], CancellationToken.None);
        }

        return messages.Count;
    }
}

/// <summary>
/// Siembra la colección: un histórico de enviados (lo que guardaba el TTL de 7 días) más la ráfaga de pendientes.
/// </summary>
internal static class Seeding
{
    private const string CreatedTopic = "kappali.commonareas.1.category.categorycreated";

    private const string DeletedTopic = "kappali.commonareas.1.category.categorydeleted";

    /// <summary>
    /// Vacía la colección, crea los índices de la variante y siembra.
    /// </summary>
    public static async Task SeedAsync(IMongoDatabase database, IMongoCollection<BsonDocument> collection, MongoOutboxStore store, string variant, int pending, int sent)
    {
        await database.DropCollectionAsync(MongoOutboxStore.CollectionName);
        await database.CreateCollectionAsync(MongoOutboxStore.CollectionName);

        await store.EnsureIndexesAsync(CancellationToken.None);

        if (variant == "before")
        {
            // El índice TTL que creaba el despacho anterior para borrar lo enviado a los 7 días.
            await collection.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(new BsonDocument("SentAt", 1), new CreateIndexOptions { Name = "SentAt_ttl", ExpireAfter = TimeSpan.FromDays(7) }));
        }

        var now = SystemClock.Instance.GetCurrentInstant();
        var random = new Random(794);
        var body = Bodies.Create();
        var headers = Bodies.Headers();
        var watch = Stopwatch.StartNew();

        // El histórico es anterior a la ráfaga y se reparte en la ventana de retención.
        var history = Enumerable.Range(0, sent).Select(_ =>
        {
            var created = (now - Duration.FromSeconds(random.Next(3600, 6 * 24 * 3600))).ToDateTimeUtc();

            return new BsonDocument
            {
                { "_id", new BsonBinaryData(Guid.NewGuid(), GuidRepresentation.Standard) },
                { "Topic", CreatedTopic },
                { "EventName", "CategoryCreatedDomainEvent" },
                { "AggregateId", new BsonBinaryData(Guid.NewGuid(), GuidRepresentation.Standard) },
                { "Body", body },
                { "Headers", new BsonDocument(headers) },
                { "Status", "Sent" },
                { "Attempts", 0 },
                { "LastError", BsonNull.Value },
                { "CreatedAt", created },
                { "NextAttemptAt", created },
                { "LockedUntil", BsonNull.Value },
                { "LockedBy", BsonNull.Value },
                { "SentAt", created.AddSeconds(1) },
                { "FailedAt", BsonNull.Value }
            };
        });

        foreach (var chunk in history.Chunk(2000))
        {
            await collection.InsertManyAsync(chunk, new InsertManyOptions { IsOrdered = false });
        }

        // La ráfaga: CreatedAt creciente, todos para enviar ya, alternando dos topics.
        var burstStart = now - Duration.FromMinutes(30);
        var burst = Enumerable.Range(0, pending).Select(i => new OutboxMessage(Guid.NewGuid(), i % 2 == 0 ? CreatedTopic : DeletedTopic, i % 2 == 0 ? "CategoryCreatedDomainEvent" : "CategoryDeletedDomainEvent", Guid.NewGuid(), body, headers, burstStart + Duration.FromMilliseconds(i * 20), 0));

        foreach (var chunk in burst.Chunk(2000))
        {
            await store.AddAsync(chunk, CancellationToken.None);
        }

        Console.WriteLine($"seeded {sent} sent + {pending} pending in {watch.Elapsed.TotalSeconds:F1}s");
    }
}

/// <summary>
/// Cuerpos del tamaño de los reales.
/// </summary>
internal static class Bodies
{
    /// <summary>
    /// CategoryCreatedDomainEvent de ms-commonareas tal como lo serializa PubSubService, con traceparent y el baggage del
    /// tenant en su metadata (516 B).
    /// </summary>
    public static string Create() => JsonSerializer.Serialize(new
    {
        Name = "Salón social",
        Description = "Espacios para reuniones sociales y celebraciones de los residentes",
        IsActive = true,
        Tenant = Guid.NewGuid(),
        AggregateId = Guid.NewGuid(),
        EventId = Guid.NewGuid(),
        OccurredAt = "2026-12-07T15:51:12.1234567Z",
        Metadata = Headers()
    });

    /// <summary>
    /// Las cabeceras de trazas que PubSubService guarda junto al cuerpo.
    /// </summary>
    public static Dictionary<string, string> Headers() => new()
    {
        ["traceparent"] = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
        ["baggage"] = "tenant.id=3f2a8c1e-5b7d-4e9a-a1c2-7d8e9f0a1b2c,tenant.name=Conjunto%20Residencial%20Las%20Acacias"
    };
}

/// <summary>
/// Junta la duración de cada operación.
/// </summary>
internal sealed class Timings
{
    private readonly ConcurrentDictionary<string, ConcurrentBag<double>> samples = new();

    public IDisposable Measure(string operation) => new Scope(this, operation);

    public IEnumerable<string> Report(long events)
    {
        foreach (var (name, op) in this.Summary(events))
        {
            yield return $"{name,-38} n={op.Count,7} mean={op.MeanMs,8:F2} ms p50={op.P50Ms,8:F2} p95={op.P95Ms,8:F2} p99={op.P99Ms,8:F2} per-event={op.PerEventMs,7:F3} ms";
        }
    }

    public Dictionary<string, OperationSummary> Summary(long events) => this.samples.OrderBy(x => x.Key).ToDictionary(x => x.Key, x =>
    {
        var values = x.Value.OrderBy(v => v).ToArray();

        return new OperationSummary(values.Length, Math.Round(values.Average(), 3), Percentile(values, 0.5), Percentile(values, 0.95), Percentile(values, 0.99), events == 0 ? 0 : Math.Round(values.Sum() / events, 3));
    });

    private static double Percentile(double[] sorted, double p) => sorted.Length == 0 ? 0 : Math.Round(sorted[Math.Min(sorted.Length - 1, (int)(p * sorted.Length))], 3);

    private sealed class Scope(Timings owner, string operation) : IDisposable
    {
        private readonly long start = Stopwatch.GetTimestamp();

        public void Dispose() => owner.samples.GetOrAdd(operation, _ => []).Add(Stopwatch.GetElapsedTime(this.start).TotalMilliseconds);
    }
}

/// <summary>
/// El resumen de una operación.
/// </summary>
internal sealed record OperationSummary(int Count, double MeanMs, double P50Ms, double P95Ms, double P99Ms, double PerEventMs);

/// <summary>
/// Sube la resolución del temporizador de Windows a 1 ms para que el transporte falso espere ~10 ms y no 15,6.
/// </summary>
internal static class TimerResolution
{
    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    public static void Raise()
    {
        if (OperatingSystem.IsWindows())
        {
            timeBeginPeriod(1);
        }
    }
}

/// <summary>
/// Argumentos de la forma --nombre valor.
/// </summary>
internal sealed class Args(Dictionary<string, string> values)
{
    public static Args Parse(string[] args)
    {
        var values = new Dictionary<string, string>();

        for (var i = 0; i < args.Length - 1; i += 2)
        {
            values[args[i].TrimStart('-')] = args[i + 1];
        }

        return new Args(values);
    }

    public string Get(string name, string fallback) => values.TryGetValue(name, out var value) ? value : fallback;
}
