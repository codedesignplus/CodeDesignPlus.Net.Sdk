using CodeDesignPlus.Net.Security.Extensions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;

namespace CodeDesignPlus.Net.Security.Test.Extensions;

public class AuthenticationFailedContextExtensionsTest
{
    public static TheoryData<Exception, string, string> Failures => new()
    {
        { new SecurityTokenExpiredException("Token has expired"), "Token-Expired", "Token has expired" },
        { new SecurityTokenInvalidAudienceException("Invalid audience"), "Token-InvalidAudience", "Invalid audience" },
        { new SecurityTokenInvalidIssuerException("Invalid issuer"), "Token-InvalidIssuer", "Invalid issuer" },
        { new SecurityTokenInvalidSignatureException("Invalid signature"), "Token-Validation", "Invalid signature" },
        { new SecurityTokenValidationException("Token validation failed"), "Token-Validation", "Token validation failed" },
        { new SecurityTokenMalformedException("IDX14100: JWT is not well formed: 'abc'"), "Token-Malformed", "The token is malformed." },
        { new SecurityTokenException("General token exception"), "Token-Exception", "General token exception" },
        { new AggregateException(new SecurityTokenExpiredException("Token has expired")), "Token-Expired", "Token has expired" },
        { new ArgumentException("Unexpected"), "Token-Error", "The token could not be validated." },
        { new InvalidOperationException("IDX20803: Unable to obtain configuration"), "Token-Error", "The token could not be validated." }
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task HandleTokenException_AnyFailure_Unauthorized(Exception exception, string header, string message)
    {
        // Arrange
        var httpContext = CreateHttpContext();
        var context = CreateAuthenticationFailedContext(httpContext, exception);

        // Act
        await context.HandleTokenException(exception);

        // Assert
        Assert.Equal(StatusCodes.Status401Unauthorized, httpContext.Response.StatusCode);
        Assert.Equal("true", httpContext.Response.Headers[header]);
        Assert.Equal("Bearer error=\"invalid_token\"", httpContext.Response.Headers.WWWAuthenticate);
        Assert.Equal("application/json", httpContext.Response.ContentType);
        Assert.Equal(message, (await ReadBodyAsync(httpContext)).Message);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task WriteTokenExceptionAsync_AnyFailure_HeaderNamesAreValid(Exception exception, string header, string message)
    {
        // Arrange
        var httpContext = CreateHttpContext();

        // Act
        await httpContext.WriteTokenExceptionAsync(exception);

        // Assert
        Assert.All(httpContext.Response.Headers.Keys, x => Assert.Matches("^[!#$%&'*+.^_`|~0-9A-Za-z-]+$", x));
        Assert.Contains(header, httpContext.Response.Headers.Keys);
        Assert.NotNull(message);
    }

    [Fact]
    public async Task WriteTokenExceptionAsync_GrpcRequest_UnauthorizedWithoutBody()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Request.ContentType = "application/grpc";

        // Act
        await httpContext.WriteTokenExceptionAsync(new SecurityTokenMalformedException("abc"));

        // Assert
        Assert.Equal(StatusCodes.Status401Unauthorized, httpContext.Response.StatusCode);
        Assert.Equal(0, httpContext.Response.Body.Length);
    }

    private static DefaultHttpContext CreateHttpContext()
    {
        var httpContext = new DefaultHttpContext();

        httpContext.Response.Body = new MemoryStream();

        return httpContext;
    }

    private static AuthenticationFailedContext CreateAuthenticationFailedContext(HttpContext httpContext, Exception exception)
    {
        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme, typeof(JwtBearerHandler));

        return new AuthenticationFailedContext(httpContext, scheme, new JwtBearerOptions())
        {
            Exception = exception
        };
    }

    private static async Task<Response> ReadBodyAsync(HttpContext httpContext)
    {
        httpContext.Response.Body.Seek(0, SeekOrigin.Begin);

        using var reader = new StreamReader(httpContext.Response.Body, Encoding.UTF8);

        return JsonSerializer.Deserialize<Response>(await reader.ReadToEndAsync())!;
    }
}
