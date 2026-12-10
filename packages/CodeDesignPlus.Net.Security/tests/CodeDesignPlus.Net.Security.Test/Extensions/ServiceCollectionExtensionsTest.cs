using CodeDesignPlus.Net.Security.Extensions;
using CodeDesignPlus.Net.Security.Middlewares;
using CodeDesignPlus.Net.Security.MIddlewares;
using CodeDesignPlus.Net.Security.Test.Helpers.Server;
using CodeDesignPlus.Net.xUnit.Extensions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;
using Moq;
using System.Net;
using System.Net.Http.Headers;

namespace CodeDesignPlus.Net.Security.Test.Extensions;

public class ServiceCollectionExtensionsTest
{

    [Fact]
    public void AddSecurity_ServiceCollectionIsNull_ArgumentNullException()
    {
        // Arrange
        ServiceCollection? serviceCollection = null;

        // Act
        var exception = Assert.Throws<ArgumentNullException>(() => serviceCollection.AddSecurity(null));

        // Assert
        Assert.Equal("Value cannot be null. (Parameter 'services')", exception.Message);
    }

    [Fact]
    public void AddSecurity_ConfigurationIsNull_ArgumentNullException()
    {
        // Arrange
        var serviceCollection = new ServiceCollection();

        // Act
        var exception = Assert.Throws<ArgumentNullException>(() => serviceCollection.AddSecurity(null));

        // Assert
        Assert.Equal("Value cannot be null. (Parameter 'configuration')", exception.Message);
    }

    [Fact]
    public void AddSecurity_SectionNotExist_SecurityException()
    {
        // Arrange
        var configuration = ConfigurationUtil.GetConfiguration(new object() { });

        var serviceCollection = new ServiceCollection();

        // Act
        var exception = Assert.Throws<SecurityException>(() => serviceCollection.AddSecurity(configuration));

        // Assert
        Assert.Equal($"The section {SecurityOptions.Section} is required.", exception.Message);
    }

    [Fact]
    public void AddSecurity_CheckServices_Success()
    {
        // Arrange
        var configuration = ConfigurationUtil.GetConfiguration(new { Security = OptionsUtil.SecurityOptions });

        var serviceCollection = new ServiceCollection();

        // Act
        serviceCollection.AddSecurity(configuration);

        // Assert
        var libraryService = serviceCollection.FirstOrDefault(x => x.ServiceType == typeof(IUserContext));

        Assert.NotNull(libraryService);
        Assert.Equal(ServiceLifetime.Scoped, libraryService.Lifetime);
        Assert.Equal(typeof(UserContext), libraryService.ImplementationType);
    }

    [Fact]
    public void AddSecurity_SameOptions_Success()
    {
        // Arrange
        var configuration = ConfigurationUtil.GetConfiguration(new { Security = OptionsUtil.SecurityOptions });

        var serviceCollection = new ServiceCollection();

        // Act
        serviceCollection.AddSecurity(configuration);

        // Assert
        var serviceProvider = serviceCollection.BuildServiceProvider();

        var options = serviceProvider.GetService<IOptions<SecurityOptions>>();
        var value = options?.Value;

        Assert.NotNull(options);
        Assert.NotNull(value);
    }

    [Fact]
    public async Task Middleware_Authentication_JwtBearer()
    {
        // Arrange
        var serverAuth = new ServerAuth();
        var serverApi = new ServerApi();

        var accessToken = await serverAuth.GetAccessTokenAsync();

        // Act
        var client = serverApi.Server.CreateClient();

        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var response = await client.SendAsync(request);

        var json = await response.Content.ReadAsStringAsync();

        var info = JsonSerializer.Deserialize<UserInfo>(json);

        // Assert
        Assert.NotNull(client);
        Assert.NotNull(response);
        Assert.NotNull(info);
        Assert.NotNull(info.User);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Jaramillo Jaramillo Lina Marcela", info.User.Name);
        Assert.Equal("Jaramillo Jaramillo", info!.User.FirstName);
        Assert.Equal("Lina Marcela", info!.User.LastName);
        Assert.Equal("Bogotá", info!.User.City);
        Assert.Equal("Colombia", info!.User.Country);
        Assert.Equal("111611", info!.User.PostalCode);
        Assert.Equal("Calle Siempre Viva", info!.User.StreetAddress);
        Assert.Equal("Bogotá D.C", info!.User.State);
        Assert.Equal("Arquitecto", info!.User.JobTitle);
        Assert.Equal("802b1e5c-6e40-4e01-8095-c735b4c9959e", info.User.IdUser);
        Assert.Equal("wliscano@codedesignplus.com", info!.User.Email);
    }

    [Fact]
    public async Task Middleware_CheckOptions_JwtBearer()
    {
        // Arrange
        var optionsIsInvoke = false;
        var serverAuth = new ServerAuth();
        var serverApi = new ServerApi(x =>
        {
            optionsIsInvoke = true;
        });

        var accessToken = await serverAuth.GetAccessTokenAsync();

        // Act
        var client = serverApi.Server.CreateClient();

        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var response = await client.SendAsync(request);

        var json = await response.Content.ReadAsStringAsync();

        var info = JsonSerializer.Deserialize<UserInfo>(json);

        // Assert
        Assert.True(optionsIsInvoke);
        Assert.NotNull(client);
        Assert.NotNull(response);
        Assert.NotNull(info);
        Assert.NotNull(info.User);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Jaramillo Jaramillo Lina Marcela", info.User.Name);
        Assert.Equal("Jaramillo Jaramillo", info!.User.FirstName);
        Assert.Equal("Lina Marcela", info!.User.LastName);
        Assert.Equal("Bogotá", info!.User.City);
        Assert.Equal("Colombia", info!.User.Country);
        Assert.Equal("111611", info!.User.PostalCode);
        Assert.Equal("Calle Siempre Viva", info!.User.StreetAddress);
        Assert.Equal("Bogotá D.C", info!.User.State);
        Assert.Equal("Arquitecto", info!.User.JobTitle);
        Assert.Equal("802b1e5c-6e40-4e01-8095-c735b4c9959e", info.User.IdUser);
        Assert.Equal("wliscano@codedesignplus.com", info!.User.Email);
    }

    [Fact]
    public async Task Challenge_TokenFailed_WritesTokenFailure()
    {
        // Arrange
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();

        var context = CreateChallengeContext(httpContext, new SecurityTokenExpiredException("Token has expired"));

        // Act
        await ServiceCollectionExtensions.Challenge(context);

        // Assert
        Assert.True(context.Handled);
        Assert.Equal(StatusCodes.Status401Unauthorized, httpContext.Response.StatusCode);
        Assert.Equal("true", httpContext.Response.Headers["Token-Expired"]);
    }

    [Fact]
    public async Task Challenge_WithoutToken_KeepsDefaultChallenge()
    {
        // Arrange
        var httpContext = new DefaultHttpContext();

        var context = CreateChallengeContext(httpContext, null);

        // Act
        await ServiceCollectionExtensions.Challenge(context);

        // Assert
        Assert.False(context.Handled);
    }

    [Fact]
    public void AddSecurity_EnableValidateRbac_RegisterServiceRbac()
    {
        // Arrange
        var security = OptionsUtil.SecurityOptions;
        security.ValidateRbac = true;
        security.ServerRbac = new Uri("https://localhost:5001");

        var configuration = ConfigurationUtil.GetConfiguration(new { Security = security });

        var serviceCollection = new ServiceCollection();

        // Act
        serviceCollection.AddSecurity(configuration);

        // Assert
        var serviceProvider = serviceCollection.BuildServiceProvider();
        var rbacClient = serviceProvider.GetService<gRpc.Rbac.RbacClient>();
        var rbacService = serviceCollection.FirstOrDefault(x => x.ServiceType == typeof(IRbac));

        Assert.NotNull(rbacClient);

        Assert.NotNull(rbacService);
        // Singleton: la carga en segundo plano y el middleware tienen que ver la misma lista (plan 031 de pendings).
        Assert.Equal(ServiceLifetime.Singleton, rbacService.Lifetime);
        Assert.Equal(typeof(Rbac), rbacService.ImplementationType);
        using var scopeA = serviceProvider.CreateScope();
        using var scopeB = serviceProvider.CreateScope();
        Assert.Same(scopeA.ServiceProvider.GetRequiredService<IRbac>(), scopeB.ServiceProvider.GetRequiredService<IRbac>());
    }

    private static JwtBearerChallengeContext CreateChallengeContext(HttpContext httpContext, Exception? failure)
    {
        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme, typeof(JwtBearerHandler));

        return new JwtBearerChallengeContext(httpContext, scheme, new JwtBearerOptions(), new AuthenticationProperties())
        {
            AuthenticateFailure = failure
        };
    }

}

