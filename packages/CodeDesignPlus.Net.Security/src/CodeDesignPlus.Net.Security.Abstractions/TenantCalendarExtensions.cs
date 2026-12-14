using CodeDesignPlus.Net.Core.Abstractions;
using NodaTime;

namespace CodeDesignPlus.Net.Security.Abstractions;

/// <summary>
/// The days, months and years of a tenant as the instants they span, to query values stored as <see cref="Instant"/> by
/// a local period of the tenant.
/// </summary>
/// <remarks>
/// They read the zone with <see cref="ITenantCalendar.GetZoneAsync"/>, so a tenant without a zone fails the same way, and
/// then use <see cref="CalendarRangeExtensions"/>. Each range is meant to be used as <c>start &lt;= x &lt; end</c>.
/// </remarks>
public static class TenantCalendarExtensions
{
    /// <summary>
    /// Gets the instants spanned by the days from <paramref name="from"/> to <paramref name="to"/>, both included, in a
    /// tenant.
    /// </summary>
    /// <param name="calendar">The calendar of the tenants.</param>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day, included.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The interval from the start of <paramref name="from"/> to the start of the day after <paramref name="to"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="to"/> is before <paramref name="from"/>.</exception>
    /// <exception cref="CodeDesignPlus.Net.Exceptions.CodeDesignPlusException">When the tenant cannot be resolved or has no valid zone.</exception>
    public static async Task<Interval> DayRangeAsync(this ITenantCalendar calendar, Guid tenantId, LocalDate from, LocalDate to, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        var zone = await calendar.GetZoneAsync(tenantId, cancellationToken).ConfigureAwait(false);

        return zone.DayRange(from, to);
    }

    /// <summary>
    /// Gets the instants spanned by a month in a tenant.
    /// </summary>
    /// <param name="calendar">The calendar of the tenants.</param>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="month">The month.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The interval from the start of its first day to the start of the next month.</returns>
    /// <exception cref="CodeDesignPlus.Net.Exceptions.CodeDesignPlusException">When the tenant cannot be resolved or has no valid zone.</exception>
    public static async Task<Interval> MonthRangeAsync(this ITenantCalendar calendar, Guid tenantId, YearMonth month, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        var zone = await calendar.GetZoneAsync(tenantId, cancellationToken).ConfigureAwait(false);

        return zone.MonthRange(month);
    }

    /// <summary>
    /// Gets the instants spanned by a year in a tenant.
    /// </summary>
    /// <param name="calendar">The calendar of the tenants.</param>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="year">The year.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The interval from the start of January 1 to the start of the next January 1.</returns>
    /// <exception cref="CodeDesignPlus.Net.Exceptions.CodeDesignPlusException">When the tenant cannot be resolved or has no valid zone.</exception>
    public static async Task<Interval> YearRangeAsync(this ITenantCalendar calendar, Guid tenantId, int year, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        var zone = await calendar.GetZoneAsync(tenantId, cancellationToken).ConfigureAwait(false);

        return zone.YearRange(year);
    }
}
