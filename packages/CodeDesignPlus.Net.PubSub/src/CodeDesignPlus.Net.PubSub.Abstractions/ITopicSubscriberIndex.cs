namespace CodeDesignPlus.Net.PubSub.Abstractions;

/// <summary>
/// Sabe qué destinos del bus tienen al menos un suscriptor, para no publicar lo que nadie consume (pendings/794).
/// </summary>
/// <remarks>
/// Lo implementa el transporte que puede preguntarle al broker; con uno que no lo implementa, se publica todo. Ante la
/// duda la respuesta es <see langword="true"/>: omitir un evento que sí tiene consumidor es una pérdida, y publicar uno
/// que no lo tiene solo cuesta el envío, que el broker descarta.
/// </remarks>
public interface ITopicSubscriberIndex
{
    /// <summary>
    /// Dice si el destino tiene al menos un suscriptor.
    /// </summary>
    /// <remarks>
    /// Es asíncrono porque, antes de responder <see langword="false"/>, la implementación puede confirmarlo con el broker.
    /// En el caso común (un destino con suscriptores, o un «no» ya confirmado) responde sin esperar.
    /// </remarks>
    /// <param name="topic">El destino del evento, que es su clave.</param>
    /// <param name="cancellationToken">Cancela la espera de quien pregunta, no la confirmación en curso.</param>
    /// <returns><see langword="false"/> solo cuando se sabe que nadie lo consume; <see langword="true"/> si lo consume alguien o si no se sabe.</returns>
    ValueTask<bool> HasSubscribersAsync(string topic, CancellationToken cancellationToken);
}
