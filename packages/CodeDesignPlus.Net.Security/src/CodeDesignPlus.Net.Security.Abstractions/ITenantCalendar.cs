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
    /// Gets the active tenants for which a once-a-day job is due: their local time has reached
    /// <paramref name="hour"/> today and the run of <paramref name="jobId"/> has not been marked done for their local
    /// date. A job that must act at a local hour (a 7 a.m. reminder, the daily due-date check) runs every hour, processes
    /// these tenants and calls <see cref="MarkDoneAsync"/> for each one it finishes.
    /// </summary>
    /// <remarks>
    /// "Reached", not "equal": a tenant whose hour passed while the service was down, or whose hour does not exist on
    /// the day of a daylight saving change, is still processed later that same local day. The mark lives in the shared
    /// cache for a few days; it saves the repeated runs, but the job must stay idempotent on its own (deterministic
    /// identifiers, one charge per period), because a lost mark means the tenant is processed again. A tenant without a
    /// valid zone is not skipped silently: it is returned in <see cref="Models.TenantsDue.WithoutZone"/> so the job can
    /// fail at the end.
    /// </remarks>
    /// <param name="jobId">The identifier of the job, the same one given to Hangfire.</param>
    /// <param name="hour">The local hour, from 0 to 23, from which the job is due.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The due tenants, with their current local time, and the tenants whose zone could not be resolved.</returns>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="hour"/> is not between 0 and 23.</exception>
    Task<Models.TenantsDue> GetTenantsDueAsync(string jobId, int hour, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the run of a job as done for a tenant on its local date, so the next hourly runs of that day skip it.
    /// Call it only after the tenant was processed without errors.
    /// </summary>
    /// <param name="jobId">The identifier of the job.</param>
    /// <param name="tenant">The tenant, as returned by <see cref="GetTenantsDueAsync"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task MarkDoneAsync(string jobId, Models.TenantLocalNow tenant, CancellationToken cancellationToken = default);
}
