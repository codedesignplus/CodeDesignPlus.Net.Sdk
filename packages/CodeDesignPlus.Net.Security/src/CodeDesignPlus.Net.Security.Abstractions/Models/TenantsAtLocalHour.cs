using NodaTime;

namespace CodeDesignPlus.Net.Security.Abstractions.Models;

/// <summary>
/// A tenant together with its current local time.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="Now">The current date and time in the zone of the tenant.</param>
public sealed record TenantLocalNow(Guid TenantId, ZonedDateTime Now)
{
    /// <summary>Today's date in the tenant.</summary>
    public LocalDate Today => this.Now.Date;
}

/// <summary>
/// The result of <see cref="ITenantCalendar.GetTenantsAtLocalHourAsync"/>.
/// </summary>
/// <param name="Tenants">The tenants whose local time is within the requested hour.</param>
/// <param name="WithoutZone">The active tenants whose zone could not be resolved; the caller should report them.</param>
public sealed record TenantsAtLocalHour(IReadOnlyList<TenantLocalNow> Tenants, IReadOnlyList<Guid> WithoutZone);
