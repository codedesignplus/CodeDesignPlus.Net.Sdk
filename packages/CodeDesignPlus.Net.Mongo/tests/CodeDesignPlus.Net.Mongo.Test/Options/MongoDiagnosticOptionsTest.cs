using CodeDesignPlus.Net.Mongo.Extensions;
using CodeDesignPlus.Net.xUnit.Extensions;
using MongoDB.Driver;

namespace CodeDesignPlus.Net.Mongo.Test.Options;

/// <summary>
/// <c>Mongo:Diagnostic</c> decide si el driver traza las operaciones del cliente y si el span lleva el comando
/// (Kappali pendings/748).
/// </summary>
public class MongoDiagnosticOptionsTest
{
    [Fact]
    public void AddMongo_WithoutDiagnostic_DoesNotTrace()
    {
        // Arrange
        var options = OptionsUtil.MongoOptions;

        // Act
        var client = BuildClient(options);

        // Assert
        Assert.True(client.Settings.TracingOptions.Disabled);
    }

    [Fact]
    public void AddMongo_DiagnosticEnabled_Traces()
    {
        // Arrange
        var options = OptionsUtil.MongoOptions;

        options.Diagnostic = new MongoDiagnosticOptions { Enable = true };

        // Act
        var client = BuildClient(options);

        // Assert
        Assert.Equal((false, 0), (client.Settings.TracingOptions.Disabled, client.Settings.TracingOptions.QueryTextMaxLength));
    }

    [Fact]
    public void AddMongo_DiagnosticWithCommandText_KeepsTheTextUpToTheMaximum()
    {
        // Arrange
        var options = OptionsUtil.MongoOptions;

        options.Diagnostic = new MongoDiagnosticOptions { Enable = true, EnableCommandText = true, CommandTextMaxLength = 300 };

        // Act
        var client = BuildClient(options);

        // Assert
        Assert.Equal(300, client.Settings.TracingOptions.QueryTextMaxLength);
    }

    [Fact]
    public void ToTracingOptions_CommandTextWithoutTracing_KeepsNoText()
    {
        // Arrange
        var options = new MongoDiagnosticOptions { Enable = false, EnableCommandText = true };

        // Act
        var tracing = options.ToTracingOptions();

        // Assert
        Assert.Equal((true, 0), (tracing.Disabled, tracing.QueryTextMaxLength));
    }

    [Fact]
    public void Validate_CommandTextMaxLengthZero_IsInvalid()
    {
        // Arrange
        var options = OptionsUtil.MongoOptions;

        options.Diagnostic = new MongoDiagnosticOptions { CommandTextMaxLength = 0 };

        // Act
        var results = options.Validate();

        // Assert
        Assert.Contains(results, x => x.MemberNames.Contains(nameof(MongoDiagnosticOptions.CommandTextMaxLength)));
    }

    private static IMongoClient BuildClient(MongoOptions options)
    {
        var configuration = ConfigurationUtil.GetConfiguration(new { Mongo = options });
        var services = new ServiceCollection();

        services.AddMongo<StartupFake>(configuration);

        return services.BuildServiceProvider().GetRequiredService<IMongoClient>();
    }
}
