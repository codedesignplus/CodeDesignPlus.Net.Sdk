using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeDesignPlus.Net.ValueObjects.Financial;
using CodeDesignPlus.Net.ValueObjects.Location;
using Moq;
using NodaTime;
using Xunit;
using M = CodeDesignPlus.Net.Security.Abstractions.Models;

namespace CodeDesignPlus.Net.Security.Test.Services;

/// <summary>
/// El reloj de pared de cada copropiedad (Kappali pendings/791): un job que corre cada hora encuentra a cada copropiedad
/// una sola vez al día, a su hora local, sea cual sea su zona.
/// </summary>
public class TenantCalendarTest
{
    private static readonly Guid Bogota = Guid.NewGuid();
    private static readonly Guid Tijuana = Guid.NewGuid();
    private static readonly Guid Hermosillo = Guid.NewGuid();
    private static readonly Guid MexicoCity = Guid.NewGuid();
    private static readonly Guid Cancun = Guid.NewGuid();

    private readonly Mock<ITenantDirectory> directory = new();
    private readonly Mock<IClock> clock = new();
    private readonly TenantCalendar calendar;
    private readonly Dictionary<Guid, M.Tenant> snapshots = [];

    public TenantCalendarTest()
    {
        this.calendar = new TenantCalendar(this.directory.Object, this.clock.Object, Mock.Of<ILogger<TenantCalendar>>());

        this.Add(Bogota, "Colombia", "CO", "COL", 170, "America/Bogota", "Bogotá", "America/Bogota");
        this.Add(Tijuana, "México", "MX", "MEX", 484, "America/Mexico_City", "Tijuana", "America/Tijuana");
        this.Add(Hermosillo, "México", "MX", "MEX", 484, "America/Mexico_City", "Hermosillo", "America/Hermosillo");
        this.Add(MexicoCity, "México", "MX", "MEX", 484, "America/Mexico_City", "Cuauhtémoc", "America/Mexico_City");
        this.Add(Cancun, "México", "MX", "MEX", 484, "America/Mexico_City", "Benito Juárez", "America/Cancun");

        this.directory.Setup(x => x.GetActiveTenantsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. this.snapshots.Keys]);
        this.directory.Setup(x => x.GetSnapshotAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => this.snapshots.GetValueOrDefault(id)!);
    }

    private void Add(Guid id, string countryName, string alpha2, string alpha3, ushort code, string countryZone, string cityName, string? cityZone)
    {
        var currency = Currency.Create(Guid.NewGuid(), "Peso", alpha2 == "CO" ? "COP" : "MXN", "$", 2, (short)code);
        var country = Country.Create(Guid.NewGuid(), countryName, alpha2, alpha3, code, "+52", countryZone, currency);
        var city = City.Create(Guid.NewGuid(), cityName, cityZone);
        var location = Location.Create(country, State.Create(Guid.NewGuid(), "Estado", "01"), city, null, null, "Calle 1", "00000");

        this.snapshots[id] = new M.Tenant { Id = id, Location = location };
    }

    private void At(int year, int month, int day, int hour) =>
        this.clock.Setup(x => x.GetCurrentInstant()).Returns(Instant.FromUtc(year, month, day, hour, 0));

    /// <summary>
    /// Veinticuatro corridas de hora en hora, en invierno y en verano (Tijuana cambia de hora; las demás no): cada
    /// copropiedad sale una sola vez, cuando son las 7:00 en su zona, y con su fecha local.
    /// </summary>
    [Theory]
    [InlineData(1, 15)]
    [InlineData(7, 15)]
    public async Task EveryTenantIsFoundOnceADay_AtItsOwnLocalHour(int month, int day)
    {
        var found = new List<(M.TenantLocalNow Tenant, int UtcHour)>();

        for (var utcHour = 0; utcHour < 24; utcHour++)
        {
            this.At(2026, month, day, utcHour);

            var result = await this.calendar.GetTenantsAtLocalHourAsync(7);

            Assert.Empty(result.WithoutZone);
            found.AddRange(result.Tenants.Select(t => (t, utcHour)));
        }

        Assert.Equal(5, found.Count);
        Assert.Equal(5, found.Select(x => x.Tenant.TenantId).Distinct().Count());
        Assert.All(found, x => Assert.Equal(7, x.Tenant.Now.Hour));
        Assert.All(found, x => Assert.Equal(new LocalDate(2026, month, day), x.Tenant.Today));

        int UtcHourOf(Guid id) => found.Single(x => x.Tenant.TenantId == id).UtcHour;

        // Bogotá UTC-5; Ciudad de México UTC-6 (sin horario de verano desde 2022); Cancún UTC-5; Hermosillo UTC-7;
        // Tijuana UTC-8 en invierno y UTC-7 en verano.
        Assert.Equal(12, UtcHourOf(Bogota));
        Assert.Equal(13, UtcHourOf(MexicoCity));
        Assert.Equal(12, UtcHourOf(Cancun));
        Assert.Equal(14, UtcHourOf(Hermosillo));
        Assert.Equal(month == 1 ? 15 : 14, UtcHourOf(Tijuana));
    }

    /// <summary>
    /// A las 05:00 UTC del 2 de enero, en Tijuana todavía es el 1 de enero: el «hoy» de cada copropiedad es el suyo.
    /// </summary>
    [Fact]
    public async Task TodayIsTheLocalDateOfEachTenant()
    {
        this.At(2026, 1, 2, 5);

        Assert.Equal(new LocalDate(2026, 1, 2), await this.calendar.TodayAsync(Bogota));
        Assert.Equal(new LocalDate(2026, 1, 1), await this.calendar.TodayAsync(Tijuana));
        Assert.Equal(new LocalDate(2026, 1, 1), await this.calendar.TodayAsync(Hermosillo));
    }

    /// <summary>
    /// Una ciudad sin zona toma la del país; una copropiedad sin ninguna no se salta en silencio: se reporta.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task CityWithoutZone_UsesTheCountry_AndTenantWithoutAnyZoneIsReported(string? empty)
    {
        var cityless = Guid.NewGuid();
        var zoneless = Guid.NewGuid();
        this.Add(cityless, "México", "MX", "MEX", 484, "America/Mexico_City", "Sin zona", empty);
        this.Add(zoneless, "México", "MX", "MEX", 484, "America/Mexico_City", "Sin nada", empty);
        typeof(Country).GetProperty(nameof(Country.Timezone))!.SetValue(this.snapshots[zoneless].Location.Country, empty);

        this.At(2026, 1, 15, 13);

        var result = await this.calendar.GetTenantsAtLocalHourAsync(7);

        Assert.Contains(result.Tenants, t => t.TenantId == cityless);
        Assert.Equal([zoneless], result.WithoutZone);

        var exception = await Assert.ThrowsAsync<CodeDesignPlus.Net.Exceptions.CodeDesignPlusException>(() => this.calendar.GetZoneAsync(zoneless));
        Assert.Equal(CodeDesignPlus.Net.Security.Errors.TenantTimeZoneNotConfigured.Code, exception.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    public async Task HourOutOfRange_Throws(int hour)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => this.calendar.GetTenantsAtLocalHourAsync(hour));
    }
}
