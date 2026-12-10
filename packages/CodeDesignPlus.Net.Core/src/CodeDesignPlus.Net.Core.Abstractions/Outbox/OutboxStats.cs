namespace CodeDesignPlus.Net.Core.Abstractions.Outbox;

/// <summary>
/// Cómo está la bandeja de salida en un momento dado: lo que espera, desde cuándo espera lo más viejo y lo que agotó sus
/// intentos (pendings/794).
/// </summary>
/// <param name="Pending">Cuántos mensajes esperan a ser enviados, por primera vez o para un reintento.</param>
/// <param name="OldestPendingCreatedAt">Cuándo se encoló el pendiente más viejo, o nulo si no hay pendientes.</param>
/// <param name="Failed">Cuántos mensajes agotaron sus intentos y ya no se reintentan.</param>
public sealed record OutboxStats(long Pending, Instant? OldestPendingCreatedAt, long Failed);
