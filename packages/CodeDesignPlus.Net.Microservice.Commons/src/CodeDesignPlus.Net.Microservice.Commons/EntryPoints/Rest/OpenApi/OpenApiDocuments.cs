using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// The OpenAPI documents every REST microservice serves, and which operations go in each one.
/// </summary>
/// <remarks>
/// <para>
/// Both are served under <c>/openapi/{name}.json</c>; the ingress closes that path to the outside, and inside the
/// cluster they are read at <c>ms-xxx-rest:5000/openapi/{name}.json</c>.
/// </para>
/// <para>
/// Every operation carries the <c>operationId</c> <c>Controller_Action</c>, in both documents: the MCP gateway uses it
/// as the name of the tool and does not load a microservice if any operation lacks one.
/// </para>
/// </remarks>
public static class OpenApiDocuments
{
    /// <summary>
    /// The main document, OpenAPI 3.1: <c>/openapi/v1.json</c>. It is the one Scalar shows first.
    /// </summary>
    public const string Main = "v1";

    /// <summary>
    /// The document the MCP gateway builds the agents' tools from: <c>/openapi/mcp.json</c>.
    /// </summary>
    /// <remarks>
    /// It has every operation except the ones marked with <see cref="ExcludeFromMcpAttribute"/>, declares the root as
    /// its server (without it the gateway builds paths with <c>//</c>) and is written in OpenAPI 3.0, because
    /// agentgateway does not load 3.1 documents (issue #119: <c>paths: invalid type: sequence, expected a string</c>).
    /// </remarks>
    public const string Mcp = "mcp";

    /// <summary>
    /// Decides which operations go in each document.
    /// </summary>
    /// <param name="documentName">The document being generated.</param>
    /// <param name="description">The operation.</param>
    /// <returns>Whether the operation goes in the document.</returns>
    public static bool Includes(string documentName, ApiDescription description)
    {
        ArgumentNullException.ThrowIfNull(description);

        if (documentName == Mcp)
            return !IsExcludedFromMcp(description);

        // The default rule of Microsoft.AspNetCore.OpenApi for any other document: without a group, it goes in all.
        return description.GroupName is null || description.GroupName == documentName;
    }

    /// <summary>
    /// The <c>operationId</c> of an operation: <c>Controller_Action</c>.
    /// </summary>
    /// <param name="description">The operation.</param>
    /// <returns>The id, or <see langword="null"/> if the operation is not a controller action.</returns>
    public static string OperationId(ApiDescription description)
    {
        ArgumentNullException.ThrowIfNull(description);

        return description.ActionDescriptor is ControllerActionDescriptor action ? $"{action.ControllerName}_{action.ActionName}" : null;
    }

    private static bool IsExcludedFromMcp(ApiDescription description) =>
        description.ActionDescriptor.EndpointMetadata?.OfType<ExcludeFromMcpAttribute>().Any() == true;
}
