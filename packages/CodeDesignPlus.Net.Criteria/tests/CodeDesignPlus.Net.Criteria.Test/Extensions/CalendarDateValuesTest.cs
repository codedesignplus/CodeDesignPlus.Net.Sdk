using CodeDesignPlus.Net.Criteria.Exceptions;

namespace CodeDesignPlus.Net.Criteria.Test.Extensions;

/// <summary>
/// A filter on a calendar date (<see cref="LocalDate"/>) takes the date as it is written, <c>2026-12-01</c>, with no hour
/// and no zone. A filter on an <see cref="Instant"/> still needs the complete instant: a bare date there would start the
/// day at midnight UTC, which is not the start of the day anywhere else, so it is rejected instead of guessed.
/// </summary>
public class CalendarDateValuesTest
{
    private sealed class Charge
    {
        public string Name { get; set; } = string.Empty;
        public LocalDate DueDate { get; set; }
        public LocalDate? PaidOn { get; set; }
        public Instant CreatedAt { get; set; }
    }

    private static readonly List<Charge> Charges =
    [
        new() { Name = "November", DueDate = new LocalDate(2026, 11, 30), PaidOn = new LocalDate(2026, 11, 28), CreatedAt = Instant.FromUtc(2026, 11, 1, 12, 0) },
        new() { Name = "December", DueDate = new LocalDate(2026, 12, 1), PaidOn = null, CreatedAt = Instant.FromUtc(2026, 12, 1, 12, 0) },
        new() { Name = "January", DueDate = new LocalDate(2027, 1, 5), PaidOn = new LocalDate(2026, 12, 1), CreatedAt = Instant.FromUtc(2027, 1, 1, 12, 0) },
    ];

    private static string[] Apply(string filters)
    {
        var criteria = new MC.Criteria { Filters = filters };

        return [.. Charges.AsQueryable().Where(criteria.GetFilterExpression<Charge>()).Select(x => x.Name)];
    }

    [Fact]
    public void GetFilterExpression_CalendarDateRange_ComparesTheDates()
    {
        // Act
        var names = Apply("DueDate>=2026-12-01|and|DueDate<=2026-12-31");

        // Assert
        Assert.Equal(["December"], names);
    }

    [Fact]
    public void GetFilterExpression_OptionalCalendarDate_ComparesAsADate()
    {
        // Act
        var names = Apply("PaidOn=2026-12-01");

        // Assert
        Assert.Equal(["January"], names);
    }

    [Fact]
    public void GetFilterExpression_InstantOnACalendarDate_IsAMalformedFilter()
    {
        // Arrange
        var criteria = new MC.Criteria { Filters = "DueDate>=2026-12-01T00:00:00Z" };

        // Act
        var exception = Assert.Throws<CriteriaException>(() => criteria.GetFilterExpression<Charge>());

        // Assert
        Assert.Equal(CriteriaErrors.InvalidValue.With("2026-12-01T00:00:00Z", "DueDate").ToEnglish(), exception.Message);
    }

    [Fact]
    public void GetFilterExpression_BareDateOnAnInstant_IsAMalformedFilter()
    {
        // Arrange
        var criteria = new MC.Criteria { Filters = "CreatedAt>=2026-12-01" };

        // Act
        var exception = Assert.Throws<CriteriaException>(() => criteria.GetFilterExpression<Charge>());

        // Assert
        Assert.Equal(CriteriaErrors.InvalidValue.With("2026-12-01", "CreatedAt").ToEnglish(), exception.Message);
    }

    [Fact]
    public void GetFilterExpression_CompleteInstant_StillFiltersAnInstant()
    {
        // Act
        var names = Apply("CreatedAt>=2026-12-01T05:00:00Z");

        // Assert
        Assert.Equal(["December", "January"], names);
    }
}
