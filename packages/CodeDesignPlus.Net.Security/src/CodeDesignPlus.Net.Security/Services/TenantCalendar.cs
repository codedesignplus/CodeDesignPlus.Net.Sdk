using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.Exceptions.Guards;
using Microsoft.Extensions.Logging;
using NodaTime;
using Models = CodeDesignPlus.Net.Security.Abstractions.Models;

namespace CodeDesignPlus.Net.Security.Services;

/// <summary>
/// Resolves the wall clock of each tenant from its snapshot in <see cref="ITenantDirectory"/>.
/// </summary>
/// <param name="directory">The tenant directory.</param>
/// <param name="clock">The clock.</param>
/// <param name="logger">The logger.</param>
public class TenantCalendar(ITenantDirectory directory, IClock clock, ILogger<TenantCalendar> logger) : ITenantCalendar
{
    /// <inheritdoc/>
    public async Task<DateTimeZone> GetZoneAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        var snapshot = await directory.GetSnapshotAsync(tenantId, cancellationToken);

        Guard.IsNull(snapshot, Layer.Infrastructure, Errors.TenantNotFound);

        var location = snapshot.Location;

        var zoneId = !string.IsNullOrWhiteSpace(location?.City?.Timezone) ? location.City.Timezone : location?.Country?.Timezone;

        var zone = string.IsNullOrWhiteSpace(zoneId) ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(zoneId);

        if (zone is null)
            logger.LogError("The time zone of tenant {TenantId} could not be resolved ({ZoneId}).", tenantId, zoneId);

        // No fallback zone and no UTC: a tenant without a zone is an error (Kappali rule 80).
        Guard.IsNull(zone, Layer.Infrastructure, Errors.TenantTimeZoneNotConfigured);

        return zone;
    }

    /// <inheritdoc/>
    public async Task<ZonedDateTime> NowAsync(Guid tenantId, CancellationToken cancellationToken = default)
        => clock.GetCurrentInstant().InZone(await this.GetZoneAsync(tenantId, cancellationToken));

    /// <inheritdoc/>
    public async Task<LocalDate> TodayAsync(Guid tenantId, CancellationToken cancellationToken = default)
        => (await this.NowAsync(tenantId, cancellationToken)).Date;

    /// <inheritdoc/>
    public async Task<LocalDate> DateOfAsync(Guid tenantId, Instant instant, CancellationToken cancellationToken = default)
        => instant.InZone(await this.GetZoneAsync(tenantId, cancellationToken)).Date;

    /// <inheritdoc/>
    public async Task<Models.TenantsAtLocalHour> GetTenantsAtLocalHourAsync(int hour, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hour, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hour, 23);

        // One instant for the whole run: every tenant is compared against the same moment.
        var now = clock.GetCurrentInstant();
        var tenants = new List<Models.TenantLocalNow>();
        var withoutZone = new List<Guid>();

        foreach (var tenantId in await directory.GetActiveTenantsAsync(cancellationToken))
        {
            DateTimeZone zone;

            try
            {
                zone = await this.GetZoneAsync(tenantId, cancellationToken);
            }
            catch (CodeDesignPlusException)
            {
                withoutZone.Add(tenantId);
                continue;
            }

            var local = now.InZone(zone);

            if (local.Hour == hour)
                tenants.Add(new Models.TenantLocalNow(tenantId, local));
        }

        return new Models.TenantsAtLocalHour(tenants, withoutZone);
    }
}
