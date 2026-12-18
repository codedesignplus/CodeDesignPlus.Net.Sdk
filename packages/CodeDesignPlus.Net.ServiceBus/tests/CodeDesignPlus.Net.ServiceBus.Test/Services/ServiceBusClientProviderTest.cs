using System.Diagnostics.Tracing;

namespace CodeDesignPlus.Net.ServiceBus.Test.Services;

public class ServiceBusClientProviderTest
{
    private const string ConnectionString = "Endpoint=sb://localhost:1/;SharedAccessKeyName=test;SharedAccessKey=test";

    private static (ServiceBusClientProvider Provider, CapturingLogger<ServiceBusClientProvider> Logger) Build(AzureSdkDiagnosticOptions? diagnostic = null)
    {
        var logger = new CapturingLogger<ServiceBusClientProvider>();
        var options = new ServiceBusOptions { Enable = true, ConnectionString = ConnectionString, Diagnostic = diagnostic ?? new() };

        return (new ServiceBusClientProvider(Microsoft.Extensions.Options.Options.Create(options), logger), logger);
    }

    [Fact]
    public void Constructor_LoggerIsNull_ThrowArgumentNullException()
    {
        // Arrange
        var options = Microsoft.Extensions.Options.Options.Create(new ServiceBusOptions { Enable = true, ConnectionString = ConnectionString });

        // Act
        var exception = Record.Exception(() => new ServiceBusClientProvider(options, null!));

        // Assert
        Assert.IsType<ArgumentNullException>(exception);
    }

    /// <summary>
    /// Al arrancar queda en el log con qué transporte, reintentos y plazos trabaja el cliente (Kappali pendings/801).
    /// </summary>
    [Fact]
    public async Task Constructor_Always_LogsTheEffectiveClientOptions()
    {
        // Arrange
        var (provider, logger) = Build();
        await using var _ = provider;
        var retry = provider.ClientOptions.RetryOptions;

        // Act
        var log = Assert.Single(logger.Logs);

        // Assert
        Assert.Equal(
            (provider.ClientOptions.TransportType, retry.Mode, retry.MaxRetries, retry.Delay, retry.MaxDelay, retry.TryTimeout, provider.ClientOptions.ConnectionIdleTimeout),
            (log.Properties["TransportType"], log.Properties["RetryMode"], log.Properties["MaxRetries"], log.Properties["RetryDelay"], log.Properties["RetryMaxDelay"], log.Properties["TryTimeout"], log.Properties["ConnectionIdleTimeout"]));
    }

    /// <summary>
    /// Los valores son los del SDK de Azure sin cambiar: este cambio solo los deja a la vista.
    /// </summary>
    [Fact]
    public async Task Constructor_Always_KeepsTheAzureSdkDefaults()
    {
        // Arrange
        var defaults = new Azure.Messaging.ServiceBus.ServiceBusClientOptions();

        // Act
        var (provider, _) = Build();
        await using var __ = provider;

        // Assert
        Assert.Equal(
            (defaults.TransportType, defaults.ConnectionIdleTimeout, defaults.RetryOptions.Mode, defaults.RetryOptions.MaxRetries, defaults.RetryOptions.Delay, defaults.RetryOptions.MaxDelay, defaults.RetryOptions.TryTimeout),
            (provider.ClientOptions.TransportType, provider.ClientOptions.ConnectionIdleTimeout, provider.ClientOptions.RetryOptions.Mode, provider.ClientOptions.RetryOptions.MaxRetries, provider.ClientOptions.RetryOptions.Delay, provider.ClientOptions.RetryOptions.MaxDelay, provider.ClientOptions.RetryOptions.TryTimeout));
    }

    [Fact]
    public async Task Constructor_DiagnosticDisabled_LogsAtInformation()
    {
        // Arrange
        var (provider, logger) = Build();
        await using var _ = provider;

        // Act
        var log = Assert.Single(logger.Logs);

        // Assert
        Assert.Equal(LogLevel.Information, log.Level);
    }

    /// <summary>
    /// Con el diagnóstico encendido sale con su nivel, que sí pasa el nivel mínimo habitual de los micros.
    /// </summary>
    [Fact]
    public async Task Constructor_DiagnosticEnabled_LogsAtTheDiagnosticLevel()
    {
        // Arrange
        var (provider, logger) = Build(new AzureSdkDiagnosticOptions { AzureSdkEventLevel = EventLevel.Informational, LogLevel = LogLevel.Warning });
        await using var _ = provider;

        // Act
        var log = Assert.Single(logger.Logs);

        // Assert
        Assert.Equal(LogLevel.Warning, log.Level);
    }
}
