using CodeDesignPlus.Net.ValueObjects.Common;
using CodeDesignPlus.Net.ValueObjects.Financial;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NodaTime;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.EntryPoints.Rest.OpenApi;

// Las formas en que los micros documentan sus contratos (pendings/785): un comando posicional con un <param> por
// propiedad y el <example> adentro, y un DTO de respuesta con <summary> y <example> en cada propiedad, también en las
// que son una referencia (enum, value object, Item<T>) o una fecha de NodaTime. Como AccountingLine.Rule de
// contabilidad, el comando también expone value objects con setter privado que el body no lleva.

/// <summary>
/// The kind of a lease.
/// </summary>
public enum LeaseKind
{
    Housing = 1,
    Commercial = 2
}

/// <summary>
/// A lease to register.
/// </summary>
/// <param name="Id">The identifier of the lease. <example>3fa85f64-5717-4562-b3fc-2c963f66afa6</example></param>
/// <param name="Tenant">The name of the tenant.<example>Ana Pérez</example></param>
/// <param name="Months">How many months the lease lasts.
/// <example>12</example>
/// </param>
/// <param name="StartsAt">When the lease starts. <example>2027-01-01T05:00:00Z</example></param>
/// <param name="SignedOn">The day the lease was signed. <example>2026-12-20</example></param>
/// <param name="Kind">What the unit is leased for. <example>2</example></param>
/// <param name="PreviousKind">What the unit was leased for before, if it was. <example>1</example></param>
/// <param name="Spot">The parking spot that comes with the lease.</param>
/// <param name="Unit">The unit leased.</param>
/// <param name="Rent">The monthly rent.</param>
/// <param name="Notes">Free notes, without an example.</param>
public sealed record RegisterLeaseDto(
    Guid Id,
    string Tenant,
    int Months,
    Instant StartsAt,
    LocalDate? SignedOn,
    LeaseKind Kind,
    LeaseKind? PreviousKind,
    SampleSpot Spot,
    Item<string> Unit,
    MoneyInput Rent,
    string Notes)
{
    /// <summary>
    /// The spot the administration assigned. The body does not carry it.
    /// </summary>
    public SampleSpot AssignedSpot { get; private set; }

    public LeaseKind? ApprovedKind { get; private set; }
}

/// <summary>
/// A lease.
/// </summary>
public sealed class LeaseDto
{
    /// <summary>
    /// The identifier of the lease.
    /// </summary>
    /// <example>3fa85f64-5717-4562-b3fc-2c963f66afa6</example>
    public Guid Id { get; set; }

    /// <summary>
    /// When the lease ends.
    /// </summary>
    /// <example>2027-12-31T05:00:00Z</example>
    public Instant EndsAt { get; set; }

    /// <summary>
    /// The last day of the lease.
    /// </summary>
    public LocalDate LastDay { get; set; }

    /// <summary>
    /// What the unit is leased for.
    /// </summary>
    /// <example>2</example>
    public LeaseKind Kind { get; set; }

    /// <summary>
    /// What the unit was leased for before, if it was.
    /// </summary>
    /// <example>1</example>
    public LeaseKind? PreviousKind { get; set; }

    /// <summary>
    /// The parking spot that comes with the lease.
    /// </summary>
    public SampleSpot Spot { get; set; }

    /// <summary>
    /// The unit leased.
    /// </summary>
    public Item<string> Unit { get; set; }
}

/// <summary>
/// The leases.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public sealed class LeaseController : ControllerBase
{
    /// <summary>
    /// Registers a lease.
    /// </summary>
    /// <param name="data">The lease to register.</param>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult Register([FromBody] RegisterLeaseDto data) => this.NoContent();

    /// <summary>
    /// Gets a lease.
    /// </summary>
    /// <remarks>
    /// Only the leases of the tenant.
    /// </remarks>
    /// <param name="id">The identifier of the lease.</param>
    [HttpGet("{id}")]
    [ProducesResponseType<LeaseDto>(StatusCodes.Status200OK)]
    public IActionResult Get(Guid id) => this.Ok(new LeaseDto { Id = id });

    [HttpGet("{id}/balance")]
    [EndpointSummary("Gets the balance of a lease")]
    [ProducesResponseType<SampleSummaryDto>(StatusCodes.Status200OK)]
    public IActionResult GetBalance(Guid id) => this.Ok(new SampleSummaryDto());
}
