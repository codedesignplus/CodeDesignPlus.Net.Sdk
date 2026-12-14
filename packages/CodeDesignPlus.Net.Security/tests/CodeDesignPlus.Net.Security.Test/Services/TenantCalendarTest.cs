using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodeDesignPlus.Net.Cache.Abstractions;
using CodeDesignPlus.Net.ValueObjects.Financial;
using CodeDesignPlus.Net.ValueObjects.Location;
using Moq;
using NodaTime;
using Xunit;
using M = CodeDesignPlus.Net.Security.Abstractions.Models;

namespace CodeDesignPlus.Net.Security.Test.Services;

/// <summary>
/// El reloj de pared de cada tenant: un job que corre cada hora encuentra a cada tenant
/// una sola vez al día, desde su hora local, sea cual sea su zona, y no la pierde si esa hora pasó con el servicio caído.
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
    private readonly Dictionary<string, string> cache = [];
    private const string Job = "test-daily-job";

    public TenantCalendarTest()
    {
        var cacheManager = new Mock<ICacheManager>();
        cacheManager.Setup(x => x.GetGlobalAsync<string>(It.IsAny<string>())).ReturnsAsync((string key) => this.cache.GetValueOrDefault(key)!);
        cacheManager.Setup(x => x.SetGlobalAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan?>()))
            .Callback((string key, string value, TimeSpan? _) => this.cache[key] = value)
            .Returns(Task.CompletedTask);

        this.calendar = new TenantCalendar(this.directory.Object, cacheManager.Object, this.clock.Object, Mock.Of<ILogger<TenantCalendar>>());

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
    /// Corre el job una vez a la hora UTC dada: procesa los tenants pendientes y marca cada una, salvo las que
    /// fallan.
    /// </summary>
    private async Task<List<M.TenantLocalNow>> RunAsync(int year, int month, int day, int utcHour, params Guid[] failing)
    {
        this.At(year, month, day, utcHour);

        var due = await this.calendar.GetTenantsDueAsync(Job, 7);

        Assert.Empty(due.WithoutZone);

        foreach (var tenant in due.Tenants.Where(t => !failing.Contains(t.TenantId)))
            await this.calendar.MarkDoneAsync(Job, tenant);

        return [.. due.Tenants];
    }

    /// <summary>
    /// Corre el día UTC anterior completo: entre las 00:00 y las 07:00 UTC en América todavía es la noche del día
    /// anterior, y sin estas corridas esas horas lo procesarían.
    /// </summary>
    private async Task RunDayBeforeAsync(int month, int day)
    {
        var previous = new LocalDate(2026, month, day).PlusDays(-1);

        for (var utcHour = 0; utcHour < 24; utcHour++)
            await this.RunAsync(previous.Year, previous.Month, previous.Day, utcHour);
    }

    /// <summary>
    /// Veinticuatro corridas de hora en hora, en invierno y en verano (Tijuana cambia de hora; las demás no): cada
    /// tenant sale una sola vez, cuando son las 7:00 en su zona, y con su fecha local.
    /// </summary>
    [Theory]
    [InlineData(1, 15)]
    [InlineData(7, 15)]
    public async Task EveryTenantIsDueOnceADay_AtItsOwnLocalHour(int month, int day)
    {
        await this.RunDayBeforeAsync(month, day);
        var found = new List<(M.TenantLocalNow Tenant, int UtcHour)>();

        for (var utcHour = 0; utcHour < 24; utcHour++)
            found.AddRange((await this.RunAsync(2026, month, day, utcHour)).Select(t => (t, utcHour)));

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
    /// El servicio estuvo caído de las 11:00 a las 16:00 UTC, cuando a todas les tocaba: en la primera corrida después
    /// salen todas, ese mismo día local, y ninguna se repite.
    /// </summary>
    [Fact]
    public async Task TenantsWhoseHourPassedWhileDown_AreProcessedLaterThatDay_Once()
    {
        await this.RunDayBeforeAsync(1, 15);
        var found = new List<M.TenantLocalNow>();

        foreach (var utcHour in Enumerable.Range(0, 24).Where(h => h < 11 || h > 16))
            found.AddRange(await this.RunAsync(2026, 1, 15, utcHour));

        Assert.Equal(5, found.Count);
        Assert.Equal(5, found.Select(x => x.TenantId).Distinct().Count());
        Assert.All(found, x => Assert.Equal(new LocalDate(2026, 1, 15), x.Today));
    }

    /// <summary>
    /// Un tenant que falla no se marca y se reintenta en la corrida siguiente; las demás no se repiten.
    /// </summary>
    [Fact]
    public async Task FailedTenant_IsRetriedNextHour_OthersAreNot()
    {
        var first = await this.RunAsync(2026, 1, 15, 12, Bogota);
        var second = await this.RunAsync(2026, 1, 15, 13);

        Assert.Contains(first, t => t.TenantId == Bogota);
        Assert.Contains(second, t => t.TenantId == Bogota);
        Assert.DoesNotContain(second, t => t.TenantId == Cancun);
    }

    /// <summary>
    /// La constancia es por día local: al día siguiente el tenant vuelve a estar pendiente.
    /// </summary>
    [Fact]
    public async Task NextLocalDay_TheTenantIsDueAgain()
    {
        Assert.Contains(await this.RunAsync(2026, 1, 15, 12), t => t.TenantId == Bogota);
        Assert.DoesNotContain(await this.RunAsync(2026, 1, 16, 4), t => t.TenantId == Bogota);
        Assert.Contains(await this.RunAsync(2026, 1, 16, 12), t => t.TenantId == Bogota);
    }

    /// <summary>
    /// A las 05:00 UTC del 2 de enero, en Tijuana todavía es el 1 de enero: el «hoy» de cada tenant es el suyo.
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
    /// Una ciudad sin zona toma la del país; un tenant sin ninguna no se salta en silencio: se reporta.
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

        var result = await this.calendar.GetTenantsDueAsync(Job, 7);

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
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => this.calendar.GetTenantsDueAsync(Job, hour));
    }

    /// <summary>
    /// El día, el mes y el año de cada tenant van de su medianoche a la siguiente: a las 19:30 del 31 de diciembre en Tijuana
    /// ya es 1 de enero en UTC, y ese instante sigue siendo del día, del mes y del año locales.
    /// </summary>
    [Fact]
    public async Task Ranges_AreTheLocalDayMonthAndYearOfEachTenant()
    {
        var night = Instant.FromUtc(2027, 1, 1, 3, 30);

        var day = await this.calendar.DayRangeAsync(Tijuana, new LocalDate(2026, 12, 31), new LocalDate(2026, 12, 31));
        var month = await this.calendar.MonthRangeAsync(Tijuana, new YearMonth(2026, 12));
        var year = await this.calendar.YearRangeAsync(Tijuana, 2026);
        var bogota = await this.calendar.DayRangeAsync(Bogota, new LocalDate(2027, 1, 1), new LocalDate(2027, 1, 1));

        Assert.Equal((Instant.FromUtc(2026, 12, 31, 8, 0), Instant.FromUtc(2027, 1, 1, 8, 0)), (day.Start, day.End));
        Assert.Equal((true, true, true), (day.Contains(night), month.Contains(night), year.Contains(night)));
        Assert.Equal((Instant.FromUtc(2027, 1, 1, 5, 0), false), (bogota.Start, bogota.Contains(night)));
    }

    /// <summary>
    /// Un tenant sin zona no recibe un rango de UTC: falla como GetZoneAsync.
    /// </summary>
    [Fact]
    public async Task Ranges_OfATenantWithoutZone_Fail()
    {
        var zoneless = Guid.NewGuid();
        this.Add(zoneless, "México", "MX", "MEX", 484, "America/Mexico_City", "Sin nada", null);
        typeof(Country).GetProperty(nameof(Country.Timezone))!.SetValue(this.snapshots[zoneless].Location.Country, null);

        var exception = await Assert.ThrowsAsync<CodeDesignPlus.Net.Exceptions.CodeDesignPlusException>(() => this.calendar.MonthRangeAsync(zoneless, new YearMonth(2026, 12)));

        Assert.Equal(CodeDesignPlus.Net.Security.Errors.TenantTimeZoneNotConfigured.Code, exception.Code);
    }
}
