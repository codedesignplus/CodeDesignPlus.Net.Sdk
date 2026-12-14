namespace CodeDesignPlus.Net.Core.Test.Abstractions;

/// <summary>
/// A local day, month or year spans the instants between the starts of its local days, not the ones of UTC: in a zone
/// behind UTC an instant after midnight UTC still belongs to the previous local day.
/// </summary>
public class CalendarRangeExtensionsTest
{
    private static readonly DateTimeZone Bogota = DateTimeZoneProviders.Tzdb["America/Bogota"];
    private static readonly DateTimeZone Tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

    [Fact]
    public void DayRange_OneDayInBogota_SpansFromLocalMidnightToTheNextOne()
    {
        // Act
        var range = Bogota.DayRange(new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 1));

        // Assert
        Assert.Equal((Instant.FromUtc(2026, 12, 1, 5, 0), Instant.FromUtc(2026, 12, 2, 5, 0)), (range.Start, range.End));
    }

    [Fact]
    public void DayRange_InstantAfterUtcMidnight_BelongsToThePreviousLocalDay()
    {
        // Arrange: 22:30 of December 1 in Bogota is 03:30 of December 2 in UTC.
        var night = Instant.FromUtc(2026, 12, 2, 3, 30);

        // Act
        var first = Bogota.DayRange(new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 1));
        var second = Bogota.DayRange(new LocalDate(2026, 12, 2), new LocalDate(2026, 12, 2));

        // Assert
        Assert.Equal((true, false), (first.Contains(night), second.Contains(night)));
    }

    [Fact]
    public void DayRange_DayOfTheDaylightSavingChangeInTijuana_LastsTwentyThreeHours()
    {
        // Act
        var range = Tijuana.DayRange(new LocalDate(2027, 3, 14), new LocalDate(2027, 3, 14));

        // Assert
        Assert.Equal((Instant.FromUtc(2027, 3, 14, 8, 0), Duration.FromHours(23)), (range.Start, range.Duration));
    }

    [Fact]
    public void DayRange_DateInterval_IsTheSameAsItsEnds()
    {
        // Arrange
        var days = new DateInterval(new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 15));

        // Act
        var range = Tijuana.DayRange(days);

        // Assert
        Assert.Equal(Tijuana.DayRange(days.Start, days.End), range);
    }

    [Fact]
    public void DayRange_LastDayBeforeTheFirst_Throws()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => Bogota.DayRange(new LocalDate(2026, 12, 2), new LocalDate(2026, 12, 1)));
    }

    [Fact]
    public void MonthRange_FebruaryInTijuana_EndsWhenMarchStartsThere()
    {
        // Act
        var range = Tijuana.MonthRange(new YearMonth(2027, 2));

        // Assert
        Assert.Equal((Instant.FromUtc(2027, 2, 1, 8, 0), Instant.FromUtc(2027, 3, 1, 8, 0)), (range.Start, range.End));
    }

    [Fact]
    public void YearRange_LastNightOfTheYearInTijuana_BelongsToThatYear()
    {
        // Arrange: 19:30 of December 31 in Tijuana is already January 1 in UTC.
        var night = Instant.FromUtc(2027, 1, 1, 3, 30);

        // Act
        var range = Tijuana.YearRange(2026);

        // Assert
        Assert.Equal((true, Instant.FromUtc(2027, 1, 1, 8, 0)), (range.Contains(night), range.End));
    }
}
