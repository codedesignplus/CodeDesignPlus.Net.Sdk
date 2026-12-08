using CodeDesignPlus.Net.Core.Abstractions.Outbox;

namespace CodeDesignPlus.Net.Mongo.Outbox;

/// <summary>
/// La bandeja de salida en la base del micro, colección <c>Outbox</c> (pendings/245).
/// </summary>
/// <remarks>
/// Un documento por evento, con el identificador del evento: encolarlo dos veces no lo duplica. Lo enviado se borra al
/// enviarlo (pendings/794); lo fallido se queda hasta que alguien lo mire. No es de ninguna copropiedad, así que la purga
/// de una copropiedad no lo toca.
/// </remarks>
internal sealed class MongoOutboxStore(IMongoClient client, IOptions<MongoOptions> options) : IOutboxStore
{
    /// <summary>
    /// El nombre de la colección.
    /// </summary>
    internal const string CollectionName = "Outbox";

    /// <summary>
    /// El nombre del índice de los pendientes.
    /// </summary>
    internal const string PendingIndexName = "Status_NextAttemptAt_CreatedAt";

    /// <summary>
    /// Lo que se lee de un mensaje reclamado: solo lo que viaja, sin el estado del reclamo ni del envío.
    /// </summary>
    private static readonly ProjectionDefinition<OutboxDocument> MessageProjection = Builders<OutboxDocument>.Projection
        .Include(x => x.Id)
        .Include(x => x.Topic)
        .Include(x => x.EventName)
        .Include(x => x.AggregateId)
        .Include(x => x.Body)
        .Include(x => x.Headers)
        .Include(x => x.CreatedAt)
        .Include(x => x.NextAttemptAt)
        .Include(x => x.Attempts);

    private IMongoCollection<OutboxDocument> Collection => client.GetDatabase(options.Value.Database).GetCollection<OutboxDocument>(CollectionName);

    /// <inheritdoc/>
    public Task EnsureIndexesAsync(CancellationToken cancellationToken)
    {
        // El reclamo filtra por estado y fecha del próximo intento y ordena por esa fecha: el índice resuelve las dos
        // cosas sin ordenar en memoria (pendings/794).
        var pending = new CreateIndexModel<OutboxDocument>(Builders<OutboxDocument>.IndexKeys
            .Ascending(x => x.Status)
            .Ascending(x => x.NextAttemptAt)
            .Ascending(x => x.CreatedAt), new CreateIndexOptions { Name = PendingIndexName });

        return this.Collection.Indexes.CreateOneAsync(pending, cancellationToken: cancellationToken);
    }

    /// <inheritdoc/>
    public async Task AddAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messages);

        if (messages.Count == 0)
        {
            return;
        }

        var documents = messages.Select(OutboxDocument.From).ToList();

        try
        {
            await this.Collection.InsertManyAsync(documents, new InsertManyOptions { IsOrdered = false }, cancellationToken).ConfigureAwait(false);
        }
        catch (MongoBulkWriteException<OutboxDocument> exception) when (exception.WriteErrors.All(x => x.Category == ServerErrorCategory.DuplicateKey))
        {
            // El evento ya estaba encolado: se publicó dos veces el mismo y basta con una.
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Tres pasos en vez de un <c>findAndModify</c> por mensaje, que en DocumentDB no usa el índice para ordenar y costaba
    /// 82 ms por evento (pendings/794): se buscan los identificadores de los candidatos con el índice, se reclaman con un
    /// <c>updateMany</c> que repite el filtro y pone un token propio de este reclamo, y se leen los que quedaron con ese
    /// token. El filtro repetido es lo que impide que dos réplicas se lleven el mismo mensaje: cada documento se actualiza
    /// de forma atómica y el segundo reclamo ya no lo encuentra disponible.
    /// </remarks>
    public async Task<IReadOnlyList<OutboxMessage>> LeaseBatchAsync(string owner, int maxCount, Duration lease, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(owner);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var now = SystemClock.Instance.GetCurrentInstant();
            var candidates = await this.FindCandidatesAsync(now, maxCount, cancellationToken).ConfigureAwait(false);

            if (candidates.Count == 0)
            {
                return [];
            }

            var claimed = await this.ClaimAsync(candidates, $"{owner}/{Guid.NewGuid():N}", now, lease, cancellationToken).ConfigureAwait(false);

            if (claimed.Count > 0)
            {
                return claimed;
            }

            // Otra réplica se llevó todos los candidatos entre la búsqueda y el reclamo: se busca otra vez, y la siguiente
            // búsqueda ya no los ve.
        }
    }

    /// <summary>
    /// Busca los identificadores de los pendientes disponibles, los que antes tocan primero.
    /// </summary>
    internal Task<List<Guid>> FindCandidatesAsync(Instant now, int maxCount, CancellationToken cancellationToken) => this.Collection
        .Find(AvailableFilter(now))
        .Sort(Builders<OutboxDocument>.Sort.Ascending(x => x.NextAttemptAt))
        .Limit(maxCount)
        .Project(x => x.Id)
        .ToListAsync(cancellationToken);

    /// <summary>
    /// Reclama con un token propio los candidatos que sigan disponibles y devuelve los que quedaron con ese token.
    /// </summary>
    /// <remarks>
    /// El filtro de disponibles se repite en el <c>updateMany</c>: un candidato que otra réplica reclamó después de la
    /// búsqueda ya no lo cumple y no se toca.
    /// </remarks>
    internal async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(IReadOnlyList<Guid> candidates, string token, Instant now, Duration lease, CancellationToken cancellationToken)
    {
        var byId = Builders<OutboxDocument>.Filter.In(x => x.Id, candidates);

        var claim = Builders<OutboxDocument>.Update
            .Set(x => x.LockedUntil, now + lease)
            .Set(x => x.LockedBy, token);

        var result = await this.Collection.UpdateManyAsync(Builders<OutboxDocument>.Filter.And(byId, AvailableFilter(now)), claim, cancellationToken: cancellationToken).ConfigureAwait(false);

        if (result.ModifiedCount == 0)
        {
            return [];
        }

        var claimed = await this.Collection
            .Find(Builders<OutboxDocument>.Filter.And(byId, Builders<OutboxDocument>.Filter.Eq(x => x.LockedBy, token)))
            .Project<OutboxDocument>(MessageProjection)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. claimed.OrderBy(x => x.NextAttemptAt).Select(x => x.ToMessage())];
    }

    /// <inheritdoc/>
    public Task DeleteSentAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);

        if (ids.Count == 0)
        {
            return Task.CompletedTask;
        }

        return this.Collection.DeleteManyAsync(Builders<OutboxDocument>.Filter.In(x => x.Id, ids), cancellationToken);
    }

    /// <inheritdoc/>
    public Task MarkFailedAsync(Guid id, string error, Instant? nextAttemptAt, CancellationToken cancellationToken)
    {
        var update = Builders<OutboxDocument>.Update
            .Inc(x => x.Attempts, 1)
            .Set(x => x.LastError, error)
            .Set(x => x.LockedUntil, null)
            .Set(x => x.LockedBy, null);

        update = nextAttemptAt.HasValue
            ? update.Set(x => x.NextAttemptAt, nextAttemptAt.Value)
            : update.Set(x => x.Status, OutboxStatus.Failed).Set(x => x.FailedAt, SystemClock.Instance.GetCurrentInstant());

        return this.Collection.UpdateOneAsync(x => x.Id == id, update, cancellationToken: cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Tres lecturas que filtran por igualdad de <c>Status</c>, el primer campo del índice de los pendientes, así que
    /// ninguna recorre la colección. El pendiente más viejo se busca ordenado por <c>CreatedAt</c>, que el índice guarda
    /// pero no en ese orden: se recorren los pendientes y se queda el menor. La proyección solo pide <c>CreatedAt</c>, así
    /// que en MongoDB las tres se resuelven con el índice sin leer documentos; Azure DocumentDB sí los lee. El costo crece
    /// con los pendientes, no con la colección: medido en local, con 38.000 pendientes, 10 ms el conteo y 36 ms el más
    /// viejo en DocumentDB; con unos cientos, 1 a 2 ms. Con la bandeja vacía el más viejo no se busca.
    /// </remarks>
    public async Task<OutboxStats> GetStatsAsync(CancellationToken cancellationToken)
    {
        var pendingFilter = Builders<OutboxDocument>.Filter.Eq(x => x.Status, OutboxStatus.Pending);
        var failedFilter = Builders<OutboxDocument>.Filter.Eq(x => x.Status, OutboxStatus.Failed);

        var pending = await this.Collection.CountDocumentsAsync(pendingFilter, cancellationToken: cancellationToken).ConfigureAwait(false);
        var failed = await this.Collection.CountDocumentsAsync(failedFilter, cancellationToken: cancellationToken).ConfigureAwait(false);

        if (pending == 0)
        {
            return new OutboxStats(0, null, failed);
        }

        var oldest = await this.Collection
            .Find(pendingFilter)
            .Sort(Builders<OutboxDocument>.Sort.Ascending(x => x.CreatedAt))
            .Limit(1)
            .Project<OutboxDocument>(Builders<OutboxDocument>.Projection.Include(x => x.CreatedAt).Exclude(x => x.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Entre el conteo y la búsqueda el despachador pudo vaciar la bandeja: entonces no hay más viejo.
        Instant? oldestCreatedAt = oldest.Count == 0 ? null : oldest[0].CreatedAt;

        return new OutboxStats(pending, oldestCreatedAt, failed);
    }

    /// <summary>
    /// Los pendientes que ya toca enviar y que nadie tiene reclamados, o cuyo reclamo venció.
    /// </summary>
    /// <param name="now">El instante actual.</param>
    /// <returns>El filtro.</returns>
    private static FilterDefinition<OutboxDocument> AvailableFilter(Instant now) => Builders<OutboxDocument>.Filter.And(
        Builders<OutboxDocument>.Filter.Eq(x => x.Status, OutboxStatus.Pending),
        Builders<OutboxDocument>.Filter.Lte(x => x.NextAttemptAt, now),
        Builders<OutboxDocument>.Filter.Or(
            Builders<OutboxDocument>.Filter.Eq(x => x.LockedUntil, null),
            Builders<OutboxDocument>.Filter.Lt(x => x.LockedUntil, now)));
}

/// <summary>
/// En qué punto está un mensaje de la bandeja.
/// </summary>
/// <remarks>
/// Se guarda como texto para que quien mire la colección lo lea sin tabla de códigos.
/// </remarks>
internal enum OutboxStatus
{
    /// <summary>
    /// Espera a ser enviado, por primera vez o para un reintento. Al enviarlo se borra.
    /// </summary>
    Pending,

    /// <summary>
    /// Agotó sus intentos. No se vuelve a enviar solo: para reenviarlo, se pasa a <see cref="Pending"/> con
    /// <see cref="OutboxDocument.Attempts"/> en cero.
    /// </summary>
    Failed
}

/// <summary>
/// El documento de un mensaje de la bandeja.
/// </summary>
internal sealed class OutboxDocument
{
    /// <summary>
    /// El identificador del evento.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// La clave del evento, que es su destino.
    /// </summary>
    public string Topic { get; set; }

    /// <summary>
    /// El nombre de la clase del evento.
    /// </summary>
    public string EventName { get; set; }

    /// <summary>
    /// El agregado que originó el evento.
    /// </summary>
    public Guid AggregateId { get; set; }

    /// <summary>
    /// El evento serializado en JSON, tal como viajará.
    /// </summary>
    public string Body { get; set; }

    /// <summary>
    /// Las cabeceras de trazas con las que se encoló.
    /// </summary>
    public Dictionary<string, string> Headers { get; set; } = [];

    /// <summary>
    /// En qué punto está.
    /// </summary>
    [BsonRepresentation(BsonType.String)]
    public OutboxStatus Status { get; set; }

    /// <summary>
    /// Cuántos envíos fallidos lleva.
    /// </summary>
    public int Attempts { get; set; }

    /// <summary>
    /// Por qué falló el último envío.
    /// </summary>
    public string LastError { get; set; }

    /// <summary>
    /// Cuándo se encoló.
    /// </summary>
    public Instant CreatedAt { get; set; }

    /// <summary>
    /// Desde cuándo se puede enviar: al encolarlo, en el acto; tras un fallo, cuando toca el reintento.
    /// </summary>
    public Instant NextAttemptAt { get; set; }

    /// <summary>
    /// Hasta cuándo lo tiene reclamado una réplica, o nulo si nadie.
    /// </summary>
    public Instant? LockedUntil { get; set; }

    /// <summary>
    /// Quién lo tiene reclamado.
    /// </summary>
    public string LockedBy { get; set; }

    /// <summary>
    /// Cuándo agotó sus intentos.
    /// </summary>
    public Instant? FailedAt { get; set; }

    /// <summary>
    /// Crea el documento de un mensaje recién encolado.
    /// </summary>
    /// <param name="message">El mensaje.</param>
    /// <returns>El documento, pendiente y listo para enviar.</returns>
    public static OutboxDocument From(OutboxMessage message) => new()
    {
        Id = message.Id,
        Topic = message.Topic,
        EventName = message.EventName,
        AggregateId = message.AggregateId,
        Body = message.Body,
        Headers = message.Headers ?? [],
        Status = OutboxStatus.Pending,
        Attempts = message.Attempts,
        CreatedAt = message.CreatedAt,
        NextAttemptAt = message.CreatedAt
    };

    /// <summary>
    /// Devuelve el mensaje que guarda el documento.
    /// </summary>
    /// <returns>El mensaje.</returns>
    public OutboxMessage ToMessage() => new(this.Id, this.Topic, this.EventName, this.AggregateId, this.Body, this.Headers, this.CreatedAt, this.Attempts);
}
