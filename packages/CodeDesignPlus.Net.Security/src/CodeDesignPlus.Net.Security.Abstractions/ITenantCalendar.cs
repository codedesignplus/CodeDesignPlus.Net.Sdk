using NodaTime;

namespace CodeDesignPlus.Net.Security.Abstractions;

/// <summary>
/// The wall clock of each tenant: the day and the hour it is there, in the time zone of its city or, when the city has
/// none, of its country. Intended for code that runs without an ambient tenant, such as recurring jobs.
/// </summary>
/// <remarks>
/// Instants are stored in UTC, but "today", "due yesterday" or "the 7 a.m. reminder" are calendar values of each
/// tenant. A job that computes them once, in UTC or in a single zone, gets them right only for one country (Kappali
/// rule 80, pendings/791). There is no fallback zone: a tenant without one fails with
/// <see cref="Errors"/> 9404 instead of falling back to UTC.
/// </remarks>
public interface ITenantCalendar
{
    /// <summary>
    /// Gets the time zone of a tenant: the one of its city and, when the city has none, the one of its country.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The zone.</returns>
    /// <exception cref="CodeDesignPlus.Net.Exceptions.CodeDesignPlusException">When the tenant cannot be resolved or has no valid zone.</exception>
    Task<DateTimeZone> GetZoneAsync(Guid tenantId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the current date and time in a tenant.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The current instant in the zone of the tenant.</returns>
    Task<ZonedDateTime> NowAsync(Guid tenantId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets today's date in a tenant.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The calendar day in the zone of the tenant.</returns>
    Task<LocalDate> TodayAsync(Guid tenantId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the calendar date of an instant in a tenant, for example the day of an event.
    /// </summary>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="instant">The instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The date in the zone of the tenant.</returns>
    Task<LocalDate> DateOfAsync(Guid tenantId, Instant instant, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the active tenants whose local wall clock is now within the given hour. A job that must act at a local
    /// hour (a 7 a.m. reminder, the daily due-date check) runs every hour and processes only these tenants, so each one
    /// is processed once a day, at its own hour.
    /// </summary>
    /// <remarks>
    /// Choose an hour from 4 to 23 for once-a-day work. In zones with daylight saving time the hours around the change
    /// (usually 1 to 3) may not exist one day of the year or may happen twice. A tenant without a valid zone is not
    /// skipped silently: it is returned in <see cref="Models.TenantsAtLocalHour.WithoutZone"/> so the job can fail at
    /// the end.
    /// </remarks>
    /// <param name="hour">The local hour, from 0 to 23.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The tenants at that hour, with their current local time, and the tenants whose zone could not be resolved.</returns>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="hour"/> is not between 0 and 23.</exception>
    Task<Models.TenantsAtLocalHour> GetTenantsAtLocalHourAsync(int hour, CancellationToken cancellationToken = default);
}
