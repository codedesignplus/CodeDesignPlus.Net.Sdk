namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Leaves a controller or an action out of the MCP OpenAPI document, without touching the main document.
/// </summary>
/// <remarks>
/// The MCP gateway builds the agents' tools from <c>/openapi/mcp.json</c> (see <see cref="OpenApiDocuments.Mcp"/>).
/// That document has every operation except the ones marked with this attribute, which goes on the controller or on
/// the action, like <c>[AllowAnonymous]</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
public sealed class ExcludeFromMcpAttribute : Attribute
{
}
