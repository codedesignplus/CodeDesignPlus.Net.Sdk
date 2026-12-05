using CodeDesignPlus.Net.Core.Exceptions;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// What the OpenAPI documents and Scalar show besides the operations: the legal links, the look of the page and the
/// sign-in with the identity provider. Section <see cref="Section"/>, optional.
/// </summary>
/// <remarks>
/// Without the section the documents carry only the <c>Core</c> information and Scalar asks for a token pasted by hand.
/// </remarks>
public sealed class ApiReferenceOptions
{
    /// <summary>
    /// The name of the section in the configuration.
    /// </summary>
    public const string Section = "ApiReference";

    /// <summary>
    /// The address of the terms of service of the API.
    /// </summary>
    public Uri TermsOfService { get; set; }

    /// <summary>
    /// The license the API is offered under.
    /// </summary>
    public ApiReferenceLink License { get; set; }

    /// <summary>
    /// The documentation outside the reference: guides, tutorials, the user manual.
    /// </summary>
    public ApiReferenceLink ExternalDocs { get; set; }

    /// <summary>
    /// The address of the icon of the Scalar page.
    /// </summary>
    public string Favicon { get; set; }

    /// <summary>
    /// The theme of Scalar, by the name of <c>Scalar.AspNetCore.ScalarTheme</c>: <c>Default</c>, <c>Purple</c>,
    /// <c>Moon</c>... Default: <c>Default</c>.
    /// </summary>
    public string Theme { get; set; } = "Default";

    /// <summary>
    /// The sign-in of Scalar with the identity provider (OAuth 2.0 authorization code with PKCE).
    /// </summary>
    public ApiReferenceOAuth OAuth { get; set; } = new();

    /// <summary>
    /// Checks that the options are complete.
    /// </summary>
    /// <exception cref="CoreException">The theme does not exist, or the sign-in is enabled without its data.</exception>
    public void Validate()
    {
        if (!Enum.TryParse<Scalar.AspNetCore.ScalarTheme>(this.Theme, ignoreCase: true, out _))
            throw new CoreException($"The theme '{this.Theme}' of {Section}:Theme does not exist in Scalar.");

        if (!this.OAuth.Enable)
            return;

        if (this.OAuth.AuthorizationUrl is null || this.OAuth.TokenUrl is null || string.IsNullOrWhiteSpace(this.OAuth.ClientId) || this.OAuth.Scopes.Count == 0 || this.OAuth.Scopes.Exists(x => string.IsNullOrWhiteSpace(x.Name)))
            throw new CoreException($"{Section}:OAuth needs AuthorizationUrl, TokenUrl, ClientId and at least one scope when it is enabled.");
    }
}

/// <summary>
/// A link with its text.
/// </summary>
public sealed class ApiReferenceLink
{
    /// <summary>
    /// The text of the link.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// The address.
    /// </summary>
    public Uri Url { get; set; }
}

/// <summary>
/// The OAuth 2.0 client Scalar signs in with: a single-page application registered in the identity provider, with the
/// address of Scalar among its redirect addresses.
/// </summary>
public sealed class ApiReferenceOAuth
{
    /// <summary>
    /// Whether Scalar offers the sign-in. Default: <c>false</c>.
    /// </summary>
    public bool Enable { get; set; }

    /// <summary>
    /// The authorization endpoint, for example
    /// <c>https://{tenant}.ciamlogin.com/{tenant}/oauth2/v2.0/authorize</c>.
    /// </summary>
    public Uri AuthorizationUrl { get; set; }

    /// <summary>
    /// The token endpoint, for example <c>https://{tenant}.ciamlogin.com/{tenant}/oauth2/v2.0/token</c>.
    /// </summary>
    public Uri TokenUrl { get; set; }

    /// <summary>
    /// The application (client) id of the registration of the documentation.
    /// </summary>
    public string ClientId { get; set; }

    /// <summary>
    /// The scopes Scalar asks for. The token has to carry an audience the microservice accepts
    /// (<c>Security:ValidAudiences</c>), so the scope of the API goes here.
    /// </summary>
    /// <remarks>
    /// A list and not a dictionary: the scopes of Entra (<c>api://{id}/access_as_user</c>) carry <c>:</c>, which in the
    /// configuration of .NET separates the levels of a key.
    /// </remarks>
    public List<ApiReferenceScope> Scopes { get; set; } = [];
}

/// <summary>
/// A scope of the sign-in.
/// </summary>
public sealed class ApiReferenceScope
{
    /// <summary>
    /// The scope, for example <c>api://{id}/access_as_user</c>.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// What the scope allows, as Scalar shows it.
    /// </summary>
    public string Description { get; set; }
}
