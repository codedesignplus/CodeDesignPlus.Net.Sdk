namespace CodeDesignPlus.Net.Core.Abstractions;

/// <summary>
/// Turns calendar days, months and years into the instants they span in a time zone, to query values stored as
/// <see cref="Instant"/> by a local day, month or year.
/// </summary>
/// <remarks>
/// Instants are stored in UTC, but "the payments of today" or "the collection of December" are local: in a zone five hours
/// behind UTC the day starts at 05:00 UTC, not at midnight UTC. Each range starts at the first instant of its first day and
/// ends at the first instant of the day after its last one, so it is meant to be used as <c>start &lt;= x &lt; end</c>. The
/// start of a day is taken with <see cref="DateTimeZone.AtStartOfDay(LocalDate)"/>, which is the next valid instant when a
/// daylight saving change skips midnight.
/// </remarks>
public static class CalendarRangeExtensions
{
    /// <summary>
    /// Gets the instants spanned by the days from <paramref name="from"/> to <paramref name="to"/>, both included.
    /// </summary>
    /// <param name="zone">The time zone the days belong to.</param>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day, included.</param>
    /// <returns>The interval from the start of <paramref name="from"/> to the start of the day after <paramref name="to"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="zone"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="to"/> is before <paramref name="from"/>.</exception>
    public static Interval DayRange(this DateTimeZone zone, LocalDate from, LocalDate to)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (to < from)
        {
            throw new ArgumentException($"The last day ({to:uuuu-MM-dd}) is before the first one ({from:uuuu-MM-dd}).", nameof(to));
        }

        return new Interval(zone.AtStartOfDay(from).ToInstant(), zone.AtStartOfDay(to.PlusDays(1)).ToInstant());
    }

    /// <summary>
    /// Gets the instants spanned by a range of days.
    /// </summary>
    /// <param name="zone">The time zone the days belong to.</param>
    /// <param name="days">The days, both ends included.</param>
    /// <returns>The interval from the start of the first day to the start of the day after the last one.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="zone"/> or <paramref name="days"/> is null.</exception>
    public static Interval DayRange(this DateTimeZone zone, DateInterval days)
    {
        ArgumentNullException.ThrowIfNull(days);

        return zone.DayRange(days.Start, days.End);
    }

    /// <summary>
    /// Gets the instants spanned by a month.
    /// </summary>
    /// <param name="zone">The time zone the month belongs to.</param>
    /// <param name="month">The month.</param>
    /// <returns>The interval from the start of its first day to the start of the next month.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="zone"/> is null.</exception>
    public static Interval MonthRange(this DateTimeZone zone, YearMonth month) => zone.DayRange(month.OnDayOfMonth(1), month.OnDayOfMonth(month.Calendar.GetDaysInMonth(month.Year, month.Month)));

    /// <summary>
    /// Gets the instants spanned by a year of the ISO calendar.
    /// </summary>
    /// <param name="zone">The time zone the year belongs to.</param>
    /// <param name="year">The year.</param>
    /// <returns>The interval from the start of January 1 to the start of the next January 1.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="zone"/> is null.</exception>
    public static Interval YearRange(this DateTimeZone zone, int year) => zone.DayRange(new LocalDate(year, 1, 1), new LocalDate(year, 12, 31));
}
