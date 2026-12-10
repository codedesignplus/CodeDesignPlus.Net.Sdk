using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Declares the token on each operation of the main document that checks it: the Bearer pasted by hand or, when it is
/// enabled, the sign-in of <see cref="ApiReferenceOptions.OAuth"/>.
/// </summary>
/// <remarks>
/// A requirement for the whole document made the anonymous operations look as if they asked for a token. The
/// operations with <c>[AllowAnonymous]</c> get none. The MCP document is not touched (see
/// <see cref="CoreDocumentTransformer"/>).
/// </remarks>
/// <param name="reference">The sign-in of the reference.</param>
public sealed class SecurityOperationTransformer(ApiReferenceOptions reference) : IOpenApiOperationTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        if (context.DocumentName == OpenApiDocuments.Mcp || IsAnonymous(context))
            return Task.CompletedTask;

        // Two requirements are alternatives: either one opens the operation.
        operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(CoreDocumentTransformer.SecurityScheme, context.Document)] = [] }];

        if (reference.OAuth.Enable)
            operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(CoreDocumentTransformer.OAuthScheme, context.Document)] = [.. reference.OAuth.Scopes.Select(x => x.Name)] });

        return Task.CompletedTask;
    }

    /// <summary>
    /// Whether the operation is open to anyone.
    /// </summary>
    /// <param name="context">The context of the operation.</param>
    /// <returns><c>true</c> when the action or its controller has <c>[AllowAnonymous]</c>.</returns>
    internal static bool IsAnonymous(OpenApiOperationTransformerContext context) =>
        (context.Description.ActionDescriptor.EndpointMetadata ?? []).OfType<IAllowAnonymous>().Any();
}
