using System;
using NodaTime;

namespace CodeDesignPlus.Net.Core.Test.Helpers.Domain;

/// <summary>
/// Twin of an event of another service whose aggregate and event names are also used by a third service.
/// </summary>
[EventKey("StateAggregate", 1, "StateCreatedDomainEvent", "ms-towers", "kappali")]
public class TowerStateCreatedTwinDomainEvent(Guid id, Guid? eventId = null, Instant? occurredAt = null) : DomainEvent(id, eventId, occurredAt);

/// <summary>
/// Twin of the event with the same aggregate and event names published by another service.
/// </summary>
[EventKey("StateAggregate", 1, "StateCreatedDomainEvent", "ms-blocks", "kappali")]
public class BlockStateCreatedTwinDomainEvent(Guid id, Guid? eventId = null, Instant? occurredAt = null) : DomainEvent(id, eventId, occurredAt);
