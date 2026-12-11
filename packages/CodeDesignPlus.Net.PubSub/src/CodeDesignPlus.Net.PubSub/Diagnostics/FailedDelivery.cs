using CodeDesignPlus.Net.Core.Abstractions;

namespace CodeDesignPlus.Net.PubSub.Diagnostics;

/// <summary>
/// Identifies a delivery whose handler failed: where it came from and which event it carried.
/// </summary>
/// <param name="Topic">The topic or exchange the message was published to.</param>
/// <param name="Subscription">The subscription or queue the message was consumed from.</param>
/// <param name="Event">The event carried by the message, or <c>null</c> when it could not be deserialized.</param>
public sealed record FailedDelivery(string Topic, string Subscription, IDomainEvent Event)
{
    /// <summary>
    /// Gets the identifier of the event, or an empty string when the event is unknown.
    /// </summary>
    public string EventId => this.Event?.EventId.ToString() ?? string.Empty;

    /// <summary>
    /// Gets the tenant of the event, or <see cref="Guid.Empty"/> when the event is unknown or has no tenant.
    /// </summary>
    public Guid Tenant => this.Event is ITenant tenant ? tenant.Tenant : Guid.Empty;
}
