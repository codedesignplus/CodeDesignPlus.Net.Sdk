using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Gives every controller operation the <c>operationId</c> <c>Controller_Action</c>.
/// </summary>
/// <remarks>
/// The MCP gateway names each tool after it and does not load a microservice if any operation lacks one; the clients
/// generated from the document name their methods after it too.
/// </remarks>
public sealed class OperationIdTransformer : IOpenApiOperationTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        var id = OpenApiDocuments.OperationId(context.Description);

        if (id is not null)
            operation.OperationId = id;

        return Task.CompletedTask;
    }
}
