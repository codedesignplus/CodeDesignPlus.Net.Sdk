using System.ComponentModel.DataAnnotations;
using System.Diagnostics.Tracing;

namespace CodeDesignPlus.Net.ServiceBus.Test.Options;

public class AzureSdkDiagnosticOptionsTest
{
    private static List<ValidationResult> Validate(AzureSdkDiagnosticOptions options)
    {
        var results = new List<ValidationResult>();

        options.Validate(results);

        return results;
    }

    /// <summary>
    /// Apagado por defecto: el diagnóstico escribe varios eventos por cada recepción y solo se enciende a propósito.
    /// </summary>
    [Fact]
    public void Constructor_Default_IsDisabled()
    {
        // Arrange
        var options = new AzureSdkDiagnosticOptions();

        // Act
        var enabled = options.IsEnabled;

        // Assert
        Assert.False(enabled);
    }

    /// <summary>
    /// Warning por defecto: es el nivel mínimo de los micros que no definen Logger:Level, y con uno menor los eventos no
    /// llegarían a SigNoz.
    /// </summary>
    [Fact]
    public void Constructor_Default_WritesAtWarning()
    {
        // Arrange
        var options = new AzureSdkDiagnosticOptions();

        // Act
        var level = options.LogLevel;

        // Assert
        Assert.Equal(LogLevel.Warning, level);
    }

    [Fact]
    public void IsEnabled_EventLevelDefined_ReturnsTrue()
    {
        // Arrange
        var options = new AzureSdkDiagnosticOptions { AzureSdkEventLevel = EventLevel.Verbose };

        // Act
        var enabled = options.IsEnabled;

        // Assert
        Assert.True(enabled);
    }

    [Fact]
    public void Validate_Default_ReturnsNoErrors()
    {
        // Arrange
        var options = new AzureSdkDiagnosticOptions();

        // Act
        var results = Validate(options);

        // Assert
        Assert.Empty(results);
    }

    [Fact]
    public void Validate_EventLevelUndefined_ReturnsError()
    {
        // Arrange
        var options = new AzureSdkDiagnosticOptions { AzureSdkEventLevel = (EventLevel)42 };

        // Act
        var results = Validate(options);

        // Assert
        Assert.Contains(results, x => x.MemberNames.Contains(nameof(AzureSdkDiagnosticOptions.AzureSdkEventLevel)));
    }

    /// <summary>
    /// Con None el oyente se encendería y cada evento se descartaría: costo sin diagnóstico.
    /// </summary>
    [Fact]
    public void Validate_LogLevelNone_ReturnsError()
    {
        // Arrange
        var options = new AzureSdkDiagnosticOptions { AzureSdkEventLevel = EventLevel.Verbose, LogLevel = LogLevel.None };

        // Act
        var results = Validate(options);

        // Assert
        Assert.Contains(results, x => x.MemberNames.Contains(nameof(AzureSdkDiagnosticOptions.LogLevel)));
    }

    [Fact]
    public void Validate_ResultsIsNull_ThrowArgumentNullException()
    {
        // Arrange
        var options = new AzureSdkDiagnosticOptions();

        // Act
        var exception = Record.Exception(() => options.Validate(null!));

        // Assert
        Assert.IsType<ArgumentNullException>(exception);
    }

    [Fact]
    public void ServiceBusOptionsValidate_DiagnosticInvalid_ReturnsError()
    {
        // Arrange
        var options = new ServiceBusOptions
        {
            Enable = true,
            FullyQualifiedNamespace = "contoso.servicebus.windows.net",
            Diagnostic = new AzureSdkDiagnosticOptions { AzureSdkEventLevel = (EventLevel)42 }
        };
        var results = new List<ValidationResult>();

        // Act
        Validator.TryValidateObject(options, new ValidationContext(options), results, true);

        // Assert
        Assert.Contains(results, x => x.MemberNames.Contains(nameof(AzureSdkDiagnosticOptions.AzureSdkEventLevel)));
    }
}
