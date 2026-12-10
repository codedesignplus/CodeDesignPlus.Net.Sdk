using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.Exceptions.Guards;
using Microsoft.Extensions.Logging;
using Models = CodeDesignPlus.Net.Security.Abstractions.Models;
using CodeDesignPlus.Net.ValueObjects.Location;
using CodeDesignPlus.Net.ValueObjects.Financial;

namespace CodeDesignPlus.Net.Security.Services;

/// <summary>
/// Holds the tenant loaded into the current scope. Resolving the snapshot is the responsibility of
/// <see cref="ITenantDirectory"/>.
/// </summary>
/// <param name="logger">The logger service.</param>
/// <param name="directory">The tenant directory.</param>
public class Tenant(ILogger<Tenant> logger, ITenantDirectory directory) : ITenant
{
    private Models.Tenant tenant;

    /// <inheritdoc/>
    public bool IsLoaded => this.tenant is not null;

    // A diferencia del resto de propiedades, esta no llama a EnsureLoaded: su unico consumidor es la
    // telemetria, y que una traza salga sin nombre es preferible a que tumbe la peticion.
    /// <inheritdoc/>
    public string Name => this.tenant?.Name;

    /// <inheritdoc/>
    public async Task SetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var lookup = await directory.LookupAsync(id, cancellationToken);

        // Un tenant que no existe es una peticion mal hecha (400, en el idioma de la peticion); uno que no se
        // pudo consultar es una caida (503). Antes los dos salian como 503 (pendings/028).
        Guard.IsTrue(lookup.Status == Models.TenantLookupStatus.NotFound, Layer.None, Errors.TenantNotFound);

        this.tenant = lookup.Snapshot
            ?? throw new SecurityException($"The tenant {id} could not be resolved.");

        logger.LogDebug("Tenant loaded: {TenantId}", id);
    }

    /// <inheritdoc/>
    public bool LicenseIsValid()
    {
        this.EnsureLoaded();

        var now = NodaTime.SystemClock.Instance.GetCurrentInstant();

        var isValid = this.tenant.License.StartDate < now && this.tenant.License.ExpirationDate > now;

        logger.LogDebug("The license with id {LicenseId} is valid: {IsValid}, StartDate: {StartDate}, ExpirationDate: {ExpirationDate}", this.tenant.License.Id, isValid, this.tenant.License.StartDate, this.tenant.License.ExpirationDate);

        return isValid;
    }

    /// <inheritdoc/>
    public Models.LicenseStanding GetLicenseStanding(int graceDays)
    {
        this.EnsureLoaded();

        var now = NodaTime.SystemClock.Instance.GetCurrentInstant();

        var standing = Models.LicenseStanding.Evaluate(this.tenant.License.ExpirationDate, now, graceDays);

        logger.LogDebug("The license with id {LicenseId} is {Status}, ExpirationDate: {ExpirationDate}, GraceEndsAt: {GraceEndsAt}", this.tenant.License.Id, standing.Status, standing.ExpirationDate, standing.GraceEndsAt);

        return standing;
    }

    /// <inheritdoc/>
    public string GetMetadata(string key)
    {
        this.EnsureLoaded();

        return this.tenant.Metadata[key];
    }

    /// <inheritdoc/>
    public TValue GetMetadata<TValue>(string key)
    {
        this.EnsureLoaded();

        var value = this.tenant.Metadata[key] ?? throw new KeyNotFoundException($"The key {key} does not exist in the metadata.");

        return (TValue)Convert.ChangeType(value, typeof(TValue));
    }

    /// <inheritdoc/>
    public Country Country => this.GetLocation().Country;

    /// <inheritdoc/>
    public State State => this.GetLocation().State;

    /// <inheritdoc/>
    public City City => this.GetLocation().City;

    /// <inheritdoc/>
    public Locality Locality => this.GetLocation().Locality;

    /// <inheritdoc/>
    public Neighborhood Neighborhood => this.GetLocation().Neighborhood;

    /// <inheritdoc/>
    /// <remarks>
    /// Manda la zona de la ciudad, porque un pais puede tener varias (Mexico); si la ciudad no la trae, la del pais.
    /// Un valor vacio o en blanco cuenta como ausente: antes <c>??</c> solo saltaba con <c>null</c> y una ciudad con
    /// <c>""</c> devolvia la cadena vacia. Si ninguna de las dos la trae se lanza
    /// <see cref="Errors.TenantTimeZoneNotConfigured"/>: no se adivina una zona ni se cae a UTC (Kappali regla 80,
    /// pendings/791).
    /// </remarks>
    public string TimeZone
    {
        get
        {
            var location = this.GetLocation();

            var zone = !string.IsNullOrWhiteSpace(location.City?.Timezone)
                ? location.City.Timezone
                : location.Country?.Timezone;

            Guard.IsNullOrWhiteSpace(zone, Layer.Infrastructure, Errors.TenantTimeZoneNotConfigured);

            return zone;
        }
    }

    /// <inheritdoc/>
    public Currency Currency => this.GetLocation().Country.Currency;

    /// <inheritdoc/>
    public Dictionary<string, string> Metadata
    {
        get
        {
            this.EnsureLoaded();

            return this.tenant.Metadata;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<Models.LicenseModule> Modules
    {
        get
        {
            this.EnsureLoaded();

            return this.tenant.License.Modules;
        }
    }

    /// <inheritdoc/>
    public bool HasModule(Guid moduleId) => this.Modules.Any(module => module.Id == moduleId);

    private Location GetLocation()
    {
        this.EnsureLoaded();

        return this.tenant.Location;
    }

    private void EnsureLoaded()
    {
        if (this.tenant is null)
            throw new SecurityException("No tenant has been loaded in the current scope. Call SetAsync first.");
    }
}
