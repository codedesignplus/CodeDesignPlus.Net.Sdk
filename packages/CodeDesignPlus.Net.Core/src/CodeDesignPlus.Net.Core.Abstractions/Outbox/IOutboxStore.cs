namespace CodeDesignPlus.Net.Core.Abstractions.Outbox;

/// <summary>
/// Dónde espera un evento publicado hasta que el despachador lo envía al bus (pendings/245).
/// </summary>
/// <remarks>
/// <c>CodeDesignPlus.Net.Mongo</c> trae una implementación (colección <c>Outbox</c> en la base del micro). Sin almacén
/// registrado, <c>IPubSub</c> publica directo y lo avisa en el log.
/// </remarks>
public interface IOutboxStore
{
    /// <summary>
    /// Crea el índice de los pendientes.
    /// </summary>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>La tarea.</returns>
    Task EnsureIndexesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Encola los mensajes. Un mensaje que ya estaba (mismo identificador) no se duplica.
    /// </summary>
    /// <param name="messages">Los mensajes a encolar.</param>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>La tarea.</returns>
    Task AddAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken);

    /// <summary>
    /// Reclama de una vez hasta <paramref name="maxCount"/> pendientes que ya toca enviar y que nadie tiene reclamados,
    /// los que antes tocan primero, para que otra réplica no los envíe a la vez (pendings/794).
    /// </summary>
    /// <remarks>
    /// Un mensaje lo reclama una sola réplica. Si otra se llevó los candidatos entre la búsqueda y el reclamo, se vuelve a
    /// buscar; vacío significa que no queda nada que enviar. Un reclamo vencido deja el mensaje disponible otra vez.
    /// </remarks>
    /// <param name="owner">Quién los reclama.</param>
    /// <param name="maxCount">Cuántos como máximo.</param>
    /// <param name="lease">Cuánto dura el reclamo; pasado ese plazo, otra réplica puede reclamarlos.</param>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>Los mensajes reclamados, o una lista vacía si no hay ninguno.</returns>
    Task<IReadOnlyList<OutboxMessage>> LeaseBatchAsync(string owner, int maxCount, Duration lease, CancellationToken cancellationToken);

    /// <summary>
    /// Borra los mensajes ya enviados: nadie los vuelve a leer (pendings/794).
    /// </summary>
    /// <param name="ids">Los identificadores de los mensajes enviados.</param>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>La tarea.</returns>
    Task DeleteSentAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Anota un envío fallido: suma el intento y lo programa para más tarde o, si se agotaron, lo deja como fallido.
    /// </summary>
    /// <param name="id">El identificador del mensaje.</param>
    /// <param name="error">Por qué falló.</param>
    /// <param name="nextAttemptAt">Cuándo reintentarlo, o nulo si agotó sus intentos y queda como fallido.</param>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>La tarea.</returns>
    Task MarkFailedAsync(Guid id, string error, Instant? nextAttemptAt, CancellationToken cancellationToken);

    /// <summary>
    /// Lee cómo está la bandeja: cuántos pendientes hay, cuándo se encoló el más viejo y cuántos agotaron sus intentos
    /// (pendings/794).
    /// </summary>
    /// <remarks>
    /// Solo lee, y corre cada pocos segundos en cada réplica: tiene que resolverse con el índice de los pendientes, sin
    /// recorrer la colección.
    /// </remarks>
    /// <param name="cancellationToken">El token de cancelación.</param>
    /// <returns>El estado de la bandeja.</returns>
    Task<OutboxStats> GetStatsAsync(CancellationToken cancellationToken);
}
