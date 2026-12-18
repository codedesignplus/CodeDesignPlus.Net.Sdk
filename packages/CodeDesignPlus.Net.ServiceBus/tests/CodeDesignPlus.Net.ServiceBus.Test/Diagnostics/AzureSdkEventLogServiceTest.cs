using System.Diagnostics.Tracing;
using Azure.Messaging.ServiceBus;
using CodeDesignPlus.Net.ServiceBus.Diagnostics;

namespace CodeDesignPlus.Net.ServiceBus.Test.Diagnostics;

public class AzureSdkEventLogServiceTest
{
    // Nadie escucha en el puerto 1 de localhost: la conexión se rechaza enseguida y el SDK escribe sus eventos de
    // apertura y de fallo sin depender de la red ni de un namespace real.
    private const string UnreachableConnectionString = "Endpoint=sb://localhost:1/;SharedAccessKeyName=test;SharedAccessKey=test";

    private static AzureSdkEventLogService BuildService(CapturingLoggerProvider loggerProvider, EventLevel? level, LogLevel logLevel = LogLevel.Warning)
    {
        var options = new ServiceBusOptions
        {
            Enable = true,
            ConnectionString = UnreachableConnectionString,
            Diagnostic = new AzureSdkDiagnosticOptions { AzureSdkEventLevel = level, LogLevel = logLevel }
        };

        return new AzureSdkEventLogService(Microsoft.Extensions.Options.Options.Create(options), loggerProvider);
    }

    private static async Task SendToUnreachableNamespaceAsync()
    {
        var clientOptions = new ServiceBusClientOptions
        {
            RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(5) }
        };

        await using var client = new ServiceBusClient(UnreachableConnectionString, clientOptions);
        await using var sender = client.CreateSender("diagnostic-test");

        await Assert.ThrowsAnyAsync<Exception>(() => sender.SendMessageAsync(new ServiceBusMessage("ping")));
    }

    private static List<CategorizedLog> SdkEvents(CapturingLoggerProvider loggerProvider, string eventSource)
    {
        return [.. loggerProvider.Logs.Where(x => x.Category == AzureSdkEventLogService.LoggerCategory && Equals(x.Properties.GetValueOrDefault("EventSource"), eventSource))];
    }

    /// <summary>
    /// Encendido, cada evento de Service Bus llega al logger con su categoría, su nombre y su identificador.
    /// </summary>
    [Fact]
    public async Task StartAsync_Enabled_WritesTheServiceBusEvents()
    {
        // Arrange
        var loggerProvider = new CapturingLoggerProvider();
        using var service = BuildService(loggerProvider, EventLevel.Verbose);

        // Act
        await service.StartAsync(CancellationToken.None);
        await SendToUnreachableNamespaceAsync();
        await service.StopAsync(CancellationToken.None);

        // Assert
        Assert.Contains(SdkEvents(loggerProvider, "Azure-Messaging-ServiceBus"), x => x.Level == LogLevel.Warning && x.Properties.ContainsKey("EventName") && x.Properties.ContainsKey("EventId"));
    }

    /// <summary>
    /// La fuente del transporte AMQP no lleva el rasgo que sigue AzureEventSourceListener: sin el oyente propio no se
    /// vería la apertura de la conexión.
    /// </summary>
    [Fact]
    public async Task StartAsync_Enabled_WritesTheAmqpEvents()
    {
        // Arrange
        var loggerProvider = new CapturingLoggerProvider();
        using var service = BuildService(loggerProvider, EventLevel.Verbose);

        // Act
        await service.StartAsync(CancellationToken.None);
        await SendToUnreachableNamespaceAsync();
        await service.StopAsync(CancellationToken.None);

        // Assert
        Assert.NotEmpty(SdkEvents(loggerProvider, "Microsoft-Azure-Amqp"));
    }

    [Fact]
    public async Task StartAsync_Enabled_WritesWithTheConfiguredLogLevel()
    {
        // Arrange
        var loggerProvider = new CapturingLoggerProvider();
        using var service = BuildService(loggerProvider, EventLevel.Verbose, LogLevel.Information);

        // Act
        await service.StartAsync(CancellationToken.None);
        await SendToUnreachableNamespaceAsync();
        await service.StopAsync(CancellationToken.None);

        // Assert
        Assert.All(loggerProvider.Logs.Where(x => x.Category == AzureSdkEventLogService.LoggerCategory), x => Assert.Equal(LogLevel.Information, x.Level));
    }

    [Fact]
    public async Task StartAsync_Disabled_WritesNothing()
    {
        // Arrange
        var loggerProvider = new CapturingLoggerProvider();
        using var service = BuildService(loggerProvider, null);

        // Act
        await service.StartAsync(CancellationToken.None);
        await SendToUnreachableNamespaceAsync();
        await service.StopAsync(CancellationToken.None);

        // Assert
        Assert.DoesNotContain(loggerProvider.Logs, x => x.Category == AzureSdkEventLogService.LoggerCategory);
    }

    /// <summary>
    /// Detenido, deja de escuchar: el diagnóstico no sigue escribiendo mientras el pod se apaga.
    /// </summary>
    [Fact]
    public async Task StopAsync_AfterStart_StopsWritingEvents()
    {
        // Arrange
        var loggerProvider = new CapturingLoggerProvider();
        using var service = BuildService(loggerProvider, EventLevel.Verbose);

        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);
        loggerProvider.Logs.Clear();

        // Act
        await SendToUnreachableNamespaceAsync();

        // Assert
        Assert.DoesNotContain(loggerProvider.Logs, x => x.Category == AzureSdkEventLogService.LoggerCategory);
    }
}
