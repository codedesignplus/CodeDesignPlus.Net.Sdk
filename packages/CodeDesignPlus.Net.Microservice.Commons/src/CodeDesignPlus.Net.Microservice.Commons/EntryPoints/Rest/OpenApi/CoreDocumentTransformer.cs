using CodeDesignPlus.Net.Core.Abstractions.Options;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Fills what every document of a microservice carries: its information, its servers and the Bearer authentication.
/// </summary>
/// <remarks>
/// <para>
/// Microsoft.AspNetCore.OpenApi writes as server the address of the request that asked for the document
/// (<c>http://ms-xxx-rest:5000/</c>), which is wrong for any client that reads the document through the gateway. The
/// main document goes without servers, so Scalar calls the address it was opened from, and the MCP document declares
/// the root (<c>/</c>), which is what the MCP gateway needs to build the paths.
/// </para>
/// <para>
/// Every operation asks for a JWT; the ones with <c>[AllowAnonymous]</c> simply do not check it.
/// </para>
/// </remarks>
/// <param name="options">The core options of the microservice: name, version, description and contact.</param>
public sealed class CoreDocumentTransformer(CoreOptions options) : IOpenApiDocumentTransformer
{
    /// <summary>
    /// The name of the security scheme.
    /// </summary>
    public const string SecurityScheme = "Bearer";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);

        var mcp = context.DocumentName == OpenApiDocuments.Mcp;

        document.Info = new OpenApiInfo
        {
            Title = mcp ? $"{options.AppName} MCP" : options.AppName,
            Version = options.Version,
            Description = options.Description,
            Contact = options.Contact is null ? null : new OpenApiContact
            {
                Name = options.Contact.Name,
                Email = options.Contact.Email
            }
        };

        document.Servers = mcp ? [new OpenApiServer { Url = "/" }] : [];

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SecurityScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Name = "Authorization",
            Description = "A valid JWT of the identity provider."
        };

        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SecurityScheme, document)] = [] }];

        return Task.CompletedTask;
    }
}
