using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Declares the <c>X-Tenant</c> header on every operation that acts on behalf of a user.
/// </summary>
/// <remarks>
/// The tenant of a request comes in that header, and no controller declares it: without it, a client or an MCP agent
/// called the operation without the tenant and got an error. The operations with <c>[AllowAnonymous]</c> do not get it.
/// </remarks>
public sealed class TenantHeaderOperationTransformer : IOpenApiOperationTransformer
{
    /// <summary>
    /// The name of the header.
    /// </summary>
    public const string HeaderName = "X-Tenant";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        var metadata = context.Description.ActionDescriptor.EndpointMetadata ?? [];

        if (metadata.OfType<IAllowAnonymous>().Any())
            return Task.CompletedTask;

        operation.Parameters ??= [];

        if (operation.Parameters.Any(x => x.In == ParameterLocation.Header && string.Equals(x.Name, HeaderName, StringComparison.OrdinalIgnoreCase)))
            return Task.CompletedTask;

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = HeaderName,
            In = ParameterLocation.Header,
            Required = false,
            Description = "Id of the property (tenant) the request acts on. Required by every operation on the data of a property.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" }
        });

        return Task.CompletedTask;
    }
}
