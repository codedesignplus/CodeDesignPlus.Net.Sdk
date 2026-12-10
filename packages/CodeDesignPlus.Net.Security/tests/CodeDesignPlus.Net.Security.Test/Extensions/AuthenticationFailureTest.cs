using CodeDesignPlus.Net.Security.Test.Helpers.Server;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace CodeDesignPlus.Net.Security.Test.Extensions;

/// <summary>
/// Sends broken bearer tokens through the real pipeline (<c>UseAuth</c>) and checks that every one is answered with 401, never 500.
/// </summary>
public class AuthenticationFailureTest
{
    private const string Secure = "/";
    private const string Anonymous = "/insecure";

    [Theory]
    [InlineData(Secure)]
    [InlineData(Anonymous)]
    public async Task SendAsync_MalformedToken_Unauthorized(string path)
    {
        // Arrange
        var server = new ServerApi();

        // Act
        var response = await SendAsync(server, path, "abc");

        // Assert
        await AssertUnauthorizedAsync(response, "Token-Malformed");
    }

    [Theory]
    [InlineData(Secure)]
    [InlineData(Anonymous)]
    public async Task SendAsync_ExpiredToken_Unauthorized(string path)
    {
        // Arrange
        var server = new ServerApi(x => x.TokenValidationParameters.ValidateLifetime = true);
        var token = await new ServerAuth().GetAccessTokenAsync(x =>
        {
            x.IssuedAt = DateTime.UtcNow.AddHours(-2);
            x.NotBefore = DateTime.UtcNow.AddHours(-2);
            x.Expires = DateTime.UtcNow.AddHours(-1);
        });

        // Act
        var response = await SendAsync(server, path, token);

        // Assert
        await AssertUnauthorizedAsync(response, "Token-Expired");
    }

    [Theory]
    [InlineData(Secure)]
    [InlineData(Anonymous)]
    public async Task SendAsync_TokenForAnotherAudience_Unauthorized(string path)
    {
        // Arrange
        var server = new ServerApi(x => x.TokenValidationParameters.ValidateAudience = true);
        var token = await new ServerAuth().GetAccessTokenAsync(x => x.Audience = "another-api");

        // Act
        var response = await SendAsync(server, path, token);

        // Assert
        await AssertUnauthorizedAsync(response, "Token-InvalidAudience");
    }

    [Theory]
    [InlineData(Secure)]
    [InlineData(Anonymous)]
    public async Task SendAsync_TokenSignedWithAnotherKey_Unauthorized(string path)
    {
        // Arrange
        using var rsa = RSA.Create(2048);
        var server = new ServerApi();
        var token = await new ServerAuth().GetAccessTokenAsync(x => x.SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSha256));

        // Act
        var response = await SendAsync(server, path, token);

        // Assert
        await AssertUnauthorizedAsync(response, "Token-Validation");
    }

    [Fact]
    public async Task SendAsync_AnonymousEndpointWithoutToken_Ok()
    {
        // Arrange
        var server = new ServerApi();

        // Act
        var response = await SendAsync(server, Anonymous, null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Insecure!", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SendAsync_AnonymousEndpointWithValidToken_Ok()
    {
        // Arrange
        var server = new ServerApi();
        var token = await new ServerAuth().GetAccessTokenAsync();

        // Act
        var response = await SendAsync(server, Anonymous, token);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Insecure!", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SendAsync_SecureEndpointWithoutToken_Unauthorized()
    {
        // Arrange
        var server = new ServerApi();

        // Act
        var response = await SendAsync(server, Secure, null);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendAsync(ServerApi server, string path, string? token)
    {
        var client = server.Server.CreateClient();

        var request = new HttpRequestMessage(HttpMethod.Get, path);

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(JwtBearerDefaults.AuthenticationScheme, token);
        }

        return await client.SendAsync(request);
    }

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response, string header)
    {
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues(header)));
        Assert.Contains(response.Headers.WwwAuthenticate, x => x.Scheme == JwtBearerDefaults.AuthenticationScheme);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(JsonSerializer.Deserialize<Response>(body)?.Message);
        Assert.DoesNotContain("Insecure!", body);
    }
}
