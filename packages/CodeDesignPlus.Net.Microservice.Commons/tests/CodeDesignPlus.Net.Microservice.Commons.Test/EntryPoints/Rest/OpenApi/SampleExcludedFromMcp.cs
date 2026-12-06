using CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.EntryPoints.Rest.OpenApi;

// Like the controllers of ms-assistant (pendings/785): left out of the MCP document, so the MCP document has no schema
// for the types only they use.

public sealed class ExcludedControllerBodyDto
{
    public Guid Id { get; set; }

    public string Text { get; set; }
}

public sealed class ExcludedControllerResultDto
{
    public Guid Id { get; set; }

    public string Reply { get; set; }
}

public sealed class ExcludedActionBodyDto
{
    public Guid Id { get; set; }

    public string Message { get; set; }
}

/// <summary>
/// Returned by an excluded action and by an included one: it is still part of the MCP contract.
/// </summary>
public sealed class McpSharedDto
{
    public Guid Id { get; set; }

    public string Note { get; set; }
}

/// <summary>
/// The whole controller is left out of the MCP document.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[ExcludeFromMcp]
public sealed class ExcludedFromMcpController : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ExcludedControllerResultDto>(StatusCodes.Status200OK)]
    public IActionResult Create([FromBody] ExcludedControllerBodyDto data) => this.Ok(new ExcludedControllerResultDto());
}

/// <summary>
/// One action is left out of the MCP document and the other one is not.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public sealed class PartlyExcludedFromMcpController : ControllerBase
{
    [HttpPost("internal")]
    [ExcludeFromMcp]
    [ProducesResponseType<McpSharedDto>(StatusCodes.Status200OK)]
    public IActionResult Send([FromBody] ExcludedActionBodyDto data) => this.Ok(new McpSharedDto());

    [HttpGet("{id}")]
    [ProducesResponseType<McpSharedDto>(StatusCodes.Status200OK)]
    public IActionResult Get(Guid id) => this.Ok(new McpSharedDto { Id = id });
}
