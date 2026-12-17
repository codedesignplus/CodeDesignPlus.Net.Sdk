using CodeDesignPlus.Net.Core.Abstractions.Outbox;

namespace CodeDesignPlus.Net.PubSub.Abstractions;

/// <summary>
/// Un mensaje de la bandeja que no se pudo enviar (pendings/794).
/// </summary>
/// <param name="Message">El mensaje.</param>
/// <param name="Exception">Por qué no salió.</param>
public sealed record OutboxSendFailure(OutboxMessage Message, Exception Exception)
{
    /// <summary>
    /// Si reintentarlo no puede cambiar el resultado, como un cuerpo que pasa del tamaño que admite el bus. Un fallo
    /// permanente no se reintenta: el despachador lo deja como fallido enseguida (Kappali pendings/748).
    /// </summary>
    /// <remarks>
    /// Va fuera del constructor para que los transportes que ya existen sigan compilando: sin marcarlo, el fallo se
    /// reintenta como siempre.
    /// </remarks>
    public bool Permanent { get; init; }
}
