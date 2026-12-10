using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;

namespace CodeDesignPlus.Net.Security.Test.Helpers.Server;

/// <summary>
/// Issues the access tokens the tests send to <see cref="ServerApi"/>.
/// </summary>
/// <remarks>
/// The API validates the signature with the same certificate (<c>Helpers/Certificates/identity.pfx</c>), so the token is
/// signed locally: no token server is needed. It carries the claims the identity provider issues for a user.
/// </remarks>
public class ServerAuth
{
    private const string Issuer = "http://localhost";
    private const string Audience = "api1";

    private readonly X509Certificate2 certificate;

    public ServerAuth()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Helpers", "Certificates", "identity.pfx");

        this.certificate = X509CertificateLoader.LoadPkcs12FromFile(path, "Temporal1");
    }

    /// <summary>
    /// The claims of the test user, as the identity provider issues them.
    /// </summary>
    public static IReadOnlyList<Claim> UserClaims { get; } =
    [
        new("sub", "1"),
        new("city", "Bogotá"),
        new("country", "Colombia"),
        new("given_name", "Jaramillo Jaramillo"),
        new("family_name", "Lina Marcela"),
        new("name", "Jaramillo Jaramillo Lina Marcela"),
        new("postalCode", "111611"),
        new("streetAddress", "Calle Siempre Viva"),
        new("state", "Bogotá D.C"),
        new("jobTitle", "Arquitecto"),
        new("emails", "wliscano@codedesignplus.com"),
        new("oid", "f3f67c89-2a7d-400f-8052-1fd6f39fd206"),
        new("userId", "802b1e5c-6e40-4e01-8095-c735b4c9959e"),
        new("scope", "api1")
    ];

    /// <summary>
    /// Issues a valid access token; <paramref name="configure"/> lets a test break it (expired, another audience, another key).
    /// </summary>
    public Task<string> GetAccessTokenAsync(Action<SecurityTokenDescriptor>? configure = null)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(UserClaims),
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new X509SigningCredentials(this.certificate, SecurityAlgorithms.RsaSha256)
        };

        configure?.Invoke(descriptor);

        var token = new JsonWebTokenHandler().CreateToken(descriptor);

        return Task.FromResult(token);
    }

    public static IEnumerable<Claim> GetClaims(string accessToken)
    {
        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
        var token = handler.ReadJwtToken(accessToken);

        return token.Claims;
    }
}
