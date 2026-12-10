using CodeDesignPlus.Net.Core.Abstractions.Outbox;

namespace CodeDesignPlus.Net.PubSub.Abstractions;

/// <summary>
/// Un mensaje de la bandeja que no se pudo enviar (pendings/794).
/// </summary>
/// <param name="Message">El mensaje.</param>
/// <param name="Exception">Por qué no salió.</param>
public sealed record OutboxSendFailure(OutboxMessage Message, Exception Exception);
