using CodeDesignPlus.Net.Core.Abstractions;
using CodeDesignPlus.Net.Core.Abstractions.Attributes;
using CodeDesignPlus.Net.ServiceBus.Test.Helpers.Entities;

namespace CodeDesignPlus.Net.ServiceBus.Test.Helpers.Events;

/// <summary>
/// An event that belongs to a tenant, as the events of a multi-tenant microservice do.
/// </summary>
[EventKey<UserEntity>(1, "tenant_created")]
public class TenantUserCreatedDomainEvent(Guid aggregateId, Guid tenant, Guid? eventId = null, Instant? occurredAt = null, Dictionary<string, object>? metadata = null)
    : DomainEvent(aggregateId, eventId, occurredAt, metadata), ITenant
{
    public Guid Tenant { get; private set; } = tenant;
}
