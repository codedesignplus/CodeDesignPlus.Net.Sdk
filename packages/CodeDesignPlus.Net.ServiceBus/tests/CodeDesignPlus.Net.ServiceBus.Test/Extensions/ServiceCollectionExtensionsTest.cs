namespace CodeDesignPlus.Net.ServiceBus.Test.Extensions;

public class ServiceCollectionExtensionsTest
{
    [Fact]
    public void AddServiceBus_ServicesIsNull_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ServiceCollectionExtensions.AddServiceBus<Startup>(null!, ConfigurationUtil.GetConfiguration()));
    }

    [Fact]
    public void AddServiceBus_ConfigurationIsNull_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddServiceBus<Startup>(null!));
    }

    [Fact]
    public void AddServiceBus_SectionNotExist_ThrowServiceBusPubSubException()
    {
        var configuration = ConfigurationUtil.GetConfiguration(new { Core = ConfigurationUtil.CoreOptions });

        var exception = Assert.Throws<ServiceBusPubSubException>(() => new ServiceCollection().AddServiceBus<Startup>(configuration));

        Assert.Equal($"The section {ServiceBusOptions.Section} is required.", exception.Message);
    }

    [Fact]
    public void AddServiceBus_NotEnable_DoesNotRegisterTheTransport()
    {
        // Registrar el transporte con la seccion apagada abriria una conexion contra un namespace que quiza no
        // existe, y el fallo apareceria en el arranque del pod en vez de en la configuracion.
        var configuration = ConfigurationUtil.GetConfiguration(new
        {
            Core = ConfigurationUtil.CoreOptions,
            ServiceBus = new ServiceBusOptions { Enable = false }
        });

        var services = new ServiceCollection();

        services.AddServiceBus<Startup>(configuration);

        Assert.DoesNotContain(services, x => x.ServiceType == typeof(IMessage));
        Assert.DoesNotContain(services, x => x.ServiceType == typeof(IServiceBusPubSub));
    }

    [Fact]
    public void AddServiceBus_Enable_DoesNotRegisterAnySubscriberIndex()
    {
        // Todo evento se publica, tenga o no suscriptores su topic (Kappali pendings/801): no hay nada que pregunte cuales
        // los tienen.
        var services = new ServiceCollection();

        services.AddServiceBus<Startup>(ConfigurationUtil.GetConfiguration());

        Assert.DoesNotContain(services, x => (x.ServiceType.Name + x.ImplementationType?.Name).Contains("SubscriberIndex", StringComparison.Ordinal));
    }

    [Fact]
    public void AddServiceBus_Enable_RegisterTheTransport()
    {
        var services = new ServiceCollection();

        services.AddServiceBus<Startup>(ConfigurationUtil.GetConfiguration());

        Assert.Contains(services, x => x.ServiceType == typeof(IMessage));
        Assert.Contains(services, x => x.ServiceType == typeof(IServiceBusPubSub));
        Assert.Contains(services, x => x.ServiceType == typeof(IServiceBusClientProvider));
        Assert.Contains(services, x => x.ServiceType == typeof(ISubscriptionNameResolver));
        Assert.Contains(services, x => x.ServiceType == typeof(IEntityProvisioner));
    }

    [Fact]
    public void AddServiceBus_Enable_BindsTheOptions()
    {
        var services = new ServiceCollection();

        services.AddServiceBus<Startup>(ConfigurationUtil.GetConfiguration());

        var options = services.BuildServiceProvider().GetRequiredService<IOptions<ServiceBusOptions>>();

        Assert.True(options.Value.Enable);
        Assert.Equal(ConfigurationUtil.ServiceBusOptions.FullyQualifiedNamespace, options.Value.FullyQualifiedNamespace);
    }

    [Fact]
    public void AddServiceBus_Enable_ResolvesTheSameInstanceForBothContracts()
    {
        // IMessage y IServiceBusPubSub son dos caras del mismo servicio: si se registraran por separado habria
        // dos juegos de procesadores y cada suscripcion se duplicaria.
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddServiceBus<Startup>(ConfigurationUtil.GetConfiguration());

        var provider = services.BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<IMessage>(), provider.GetRequiredService<IServiceBusPubSub>());
    }

    [Fact]
    public void AddServiceBus_Enable_TheOutboxSendsThroughTheSameInstance()
    {
        // Sin transporte de la bandeja de salida, IPubSub publicaría directo (pendings/245).
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddServiceBus<Startup>(ConfigurationUtil.GetConfiguration());

        var provider = services.BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<IMessage>(), provider.GetRequiredService<IOutboxTransport>());
    }

    private static IConfiguration GetConfiguration(string? azureSdkEventLevel)
    {
        // Las mismas claves que dejan las variables de entorno SERVICEBUS__DIAGNOSTIC__AZURESDKEVENTLEVEL del chart.
        var settings = new Dictionary<string, string?>
        {
            ["Core:AppName"] = ConfigurationUtil.CoreOptions.AppName,
            ["Core:TypeEntryPoint"] = ConfigurationUtil.CoreOptions.TypeEntryPoint,
            ["Core:Business"] = ConfigurationUtil.CoreOptions.Business,
            ["Core:Description"] = ConfigurationUtil.CoreOptions.Description,
            ["Core:Version"] = ConfigurationUtil.CoreOptions.Version,
            ["Core:Contact:Name"] = ConfigurationUtil.CoreOptions.Contact.Name,
            ["Core:Contact:Email"] = ConfigurationUtil.CoreOptions.Contact.Email,
            ["ServiceBus:Enable"] = "true",
            ["ServiceBus:RegisterHealthCheck"] = "false",
            ["ServiceBus:FullyQualifiedNamespace"] = ConfigurationUtil.ServiceBusOptions.FullyQualifiedNamespace
        };

        if (azureSdkEventLevel is not null)
        {
            settings["SERVICEBUS:DIAGNOSTIC:AZURESDKEVENTLEVEL"] = azureSdkEventLevel;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    /// <summary>
    /// Sin la opción no hay oyente: el diagnóstico del SDK de Azure no corre en ningún micro que no lo pida.
    /// </summary>
    [Fact]
    public void AddServiceBus_DiagnosticNotConfigured_DoesNotRegisterTheAzureSdkListener()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddServiceBus<Startup>(GetConfiguration(null));

        // Assert
        Assert.DoesNotContain(services, x => x.ImplementationType == typeof(CodeDesignPlus.Net.ServiceBus.Diagnostics.AzureSdkEventLogService));
    }

    [Fact]
    public void AddServiceBus_DiagnosticEnabled_RegistersTheAzureSdkListenerAsHostedService()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddServiceBus<Startup>(GetConfiguration("Verbose"));

        // Assert
        Assert.Single(services, x => x.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService) && x.ImplementationType == typeof(CodeDesignPlus.Net.ServiceBus.Diagnostics.AzureSdkEventLogService));
    }

    /// <summary>
    /// Primero de los servicios en segundo plano, para ver también los enlaces que abren los consumidores al arrancar.
    /// </summary>
    [Fact]
    public void AddServiceBus_DiagnosticEnabled_TheAzureSdkListenerStartsBeforeTheOtherHostedServices()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddServiceBus<Startup>(GetConfiguration("Informational"));

        // Assert
        Assert.Equal(typeof(CodeDesignPlus.Net.ServiceBus.Diagnostics.AzureSdkEventLogService), services.First(x => x.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)).ImplementationType);
    }

    [Fact]
    public void AddServiceBus_DiagnosticEnabledTwice_RegistersTheAzureSdkListenerOnce()
    {
        // Arrange
        var services = new ServiceCollection();
        var configuration = GetConfiguration("Verbose");

        // Act
        services.AddServiceBus<Startup>(configuration);
        services.AddServiceBus<Startup>(configuration);

        // Assert
        Assert.Single(services, x => x.ImplementationType == typeof(CodeDesignPlus.Net.ServiceBus.Diagnostics.AzureSdkEventLogService));
    }

    [Fact]
    public void AddServiceBus_DiagnosticEnabled_BindsTheEventLevel()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddServiceBus<Startup>(GetConfiguration("Verbose"));

        // Assert
        var options = services.BuildServiceProvider().GetRequiredService<IOptions<ServiceBusOptions>>();

        Assert.Equal(System.Diagnostics.Tracing.EventLevel.Verbose, options.Value.Diagnostic.AzureSdkEventLevel);
    }

    private sealed class Startup { }
}
