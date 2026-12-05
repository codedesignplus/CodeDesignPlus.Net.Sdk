using CodeDesignPlus.Net.Core.Abstractions.Options;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Fills what every document of a microservice carries: its information, its servers and the authentication.
/// </summary>
/// <remarks>
/// <para>
/// Microsoft.AspNetCore.OpenApi writes as server the address of the request that asked for the document
/// (<c>http://ms-xxx-rest:5000/</c>), which is wrong for any client that reads the document through the gateway. The
/// main document goes without servers, so Scalar calls the address it was opened from, and the MCP document declares
/// the root (<c>/</c>), which is what the MCP gateway needs to build the paths.
/// </para>
/// <para>
/// The main document declares the token on each operation that checks it (<see cref="SecurityOperationTransformer"/>),
/// so the anonymous ones show no lock, and adds the sign-in of <see cref="ApiReferenceOptions.OAuth"/> when it is
/// enabled. The MCP document keeps one Bearer for the whole document: the MCP gateway forwards the token of the user
/// to every tool.
/// </para>
/// </remarks>
/// <param name="options">The core options of the microservice: name, version, description and contact.</param>
/// <param name="reference">The legal links and the sign-in of the reference.</param>
public sealed class CoreDocumentTransformer(CoreOptions options, ApiReferenceOptions reference) : IOpenApiDocumentTransformer
{
    /// <summary>
    /// The name of the Bearer security scheme: a token pasted by hand.
    /// </summary>
    public const string SecurityScheme = "Bearer";

    /// <summary>
    /// The name of the OAuth 2.0 security scheme: the sign-in with the identity provider.
    /// </summary>
    public const string OAuthScheme = "OAuth2";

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
            TermsOfService = reference.TermsOfService,
            Contact = options.Contact is null ? null : new OpenApiContact
            {
                Name = options.Contact.Name,
                Email = options.Contact.Email
            },
            License = reference.License is null ? null : new OpenApiLicense
            {
                Name = reference.License.Name,
                Url = reference.License.Url
            }
        };

        if (reference.ExternalDocs is not null)
            document.ExternalDocs = new OpenApiExternalDocs { Description = reference.ExternalDocs.Name, Url = reference.ExternalDocs.Url };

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
            Description = "An access token of the identity provider, sent as `Authorization: Bearer <token>`."
        };

        if (mcp)
        {
            document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SecurityScheme, document)] = [] }];

            return Task.CompletedTask;
        }

        if (reference.OAuth.Enable)
            document.Components.SecuritySchemes[OAuthScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Description = "Sign in with your user of the identity provider. The token is the same one the applications use.",
                Flows = new OpenApiOAuthFlows
                {
                    AuthorizationCode = new OpenApiOAuthFlow
                    {
                        AuthorizationUrl = reference.OAuth.AuthorizationUrl,
                        TokenUrl = reference.OAuth.TokenUrl,
                        Scopes = reference.OAuth.Scopes.ToDictionary(x => x.Name, x => x.Description ?? x.Name)
                    }
                }
            };

        return Task.CompletedTask;
    }
}
