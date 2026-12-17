using Moq;
using Microsoft.Extensions.Hosting;
using CodeDesignPlus.Net.xUnit.Extensions;
using CodeDesignPlus.Net.Observability.Extensions;
using CodeDesignPlus.Net.Observability.Processors;
using Activity = System.Diagnostics.Activity;
using ActivityContext = System.Diagnostics.ActivityContext;
using ActivityKind = System.Diagnostics.ActivityKind;
using ActivitySource = System.Diagnostics.ActivitySource;
using ActivitySpanId = System.Diagnostics.ActivitySpanId;
using ActivityTraceFlags = System.Diagnostics.ActivityTraceFlags;
using ActivityTraceId = System.Diagnostics.ActivityTraceId;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace CodeDesignPlus.Net.Observability.Test.Extensions;

public class ServiceCollectionExtensionsTest
{
    [Fact]
    public void AddObservability_ServiceCollectionIsNull_ArgumentNullException()
    {
        // Arrange
        ServiceCollection? serviceCollection = null;

        // Act
        var exception = Assert.Throws<ArgumentNullException>(() => serviceCollection.AddObservability(null, null));

        // Assert
        Assert.Equal("Value cannot be null. (Parameter 'services')", exception.Message);
    }

    [Fact]
    public void AddObservability_ConfigurationIsNull_ArgumentNullException()
    {
        // Arrange
        var serviceCollection = new ServiceCollection();

        // Act
        var exception = Assert.Throws<ArgumentNullException>(() => serviceCollection.AddObservability(configuration: null, environment: null));

        // Assert
        Assert.Equal("Value cannot be null. (Parameter 'configuration')", exception.Message);
    }

    [Fact]
    public void AddObservability_EnvironmentIsNull_ArgumentNullException()
    {
        // Arrange
        var serviceCollection = new ServiceCollection();
        var options = ConfigurationUtil.GetConfiguration(Test.Helpers.ConfigurationUtil.ObservabilityOptions);

        // Act
        var exception = Assert.Throws<ArgumentNullException>(() => serviceCollection.AddObservability(options, null));

        // Assert
        Assert.Equal("Value cannot be null. (Parameter 'environment')", exception.Message);
    }

    [Fact]
    public void AddObservability_SectionNotExist_ObservabilityException()
    {
        // Arrange
        var configuration = ConfigurationUtil.GetConfiguration(new object() { });
        var environment = Mock.Of<IHostEnvironment>();

        var serviceCollection = new ServiceCollection();

        // Act
        var exception = Assert.Throws<ObservabilityException>(() => serviceCollection.AddObservability(configuration, environment));

        // Assert
        Assert.Equal($"The section {ObservabilityOptions.Section} is required.", exception.Message);
    }

    [Fact]
    public void AddObservability_AddServices_Success()
    {
        // Arrange
        var configuration = ConfigurationUtil.GetConfiguration(new
        {
            Core = Test.Helpers.ConfigurationUtil.CoreOptions,
            Observability = Test.Helpers.ConfigurationUtil.ObservabilityOptions
        });
        var environment = Mock.Of<IHostEnvironment>();

        var serviceCollection = new ServiceCollection();

        // Act
        serviceCollection.AddObservability(configuration, environment);

        // Assert
        Assert.NotEmpty(serviceCollection);
    }

    [Fact]
    public void AddObservability_DisableMetricsAndTracing_Success()
    {
        // Arrange
        var options = Test.Helpers.ConfigurationUtil.ObservabilityOptions;
        options.Metrics.Enable = false;
        options.Trace.Enable = false;

        var configuration = ConfigurationUtil.GetConfiguration(new
        {
            Core = Test.Helpers.ConfigurationUtil.CoreOptions,
            Observability = options
        });
        var environment = Mock.Of<IHostEnvironment>();

        var serviceCollection = new ServiceCollection();

        // Act
        serviceCollection.AddObservability(configuration, environment);

        // Assert
        Assert.NotEmpty(serviceCollection);
        Assert.Equal(27, serviceCollection.Count);
    }

    [Fact]
    public void AddObservability_OnlyMetrics_CheckNumberServices()
    {
        // Arrange
        var options = new ObservabilityOptions()
        {
            Enable = true,
            ServerOtel = new Uri("http://localhost:4317"),
            Metrics = new Metrics()
            {
                Enable = true,
                AspNetCore = true
            },
            Trace = new Trace()
            {
                Enable = false,
                AspNetCore = true,
                CodeDesignPlusSdk = true,
                Redis = true,
                Kafka = true,
                SqlClient = true,
                GrpcClient = true
            }
        };

        var configuration = ConfigurationUtil.GetConfiguration(new
        {
            Core = Test.Helpers.ConfigurationUtil.CoreOptions,
            Observability = options
        });
        var environmentMock = new Mock<IHostEnvironment>();

        environmentMock.SetupGet(x => x.EnvironmentName).Returns(Environments.Development);

        var serviceCollection = new ServiceCollection();

        // Act
        serviceCollection.AddObservability(configuration, environmentMock.Object);

        // Assert
        Assert.NotEmpty(serviceCollection);
        // 42: AddMeter("CodeDesignPlus.Net.PubSub") registers one more (pendings/794).
        Assert.Equal(42, serviceCollection.Count);
    }

    [Fact]
    public void AddObservability_OnlyTrace_CheckNumberServices()
    {
        // Arrange
        var options = new ObservabilityOptions()
        {
            Enable = true,
            ServerOtel = new Uri("http://localhost:4317"),
            Metrics = new Metrics()
            {
                Enable = false
            },
            Trace = new Trace()
            {
                Enable = true,
                AspNetCore = true,
                CodeDesignPlusSdk = true,
                Redis = true,
                Kafka = true,
                SqlClient = true,
                GrpcClient = true
            }
        };

        var configuration = ConfigurationUtil.GetConfiguration(new
        {
            Core = Test.Helpers.ConfigurationUtil.CoreOptions,
            Observability = options
        });
        var environmentMock = new Mock<IHostEnvironment>();

        environmentMock.SetupGet(x => x.EnvironmentName).Returns(Environments.Development);

        var serviceCollection = new ServiceCollection();

        // Act
        serviceCollection.AddObservability(configuration, environmentMock.Object);

        // Assert
        Assert.NotEmpty(serviceCollection);
        // 55: cada AddProcessor registra un servicio, y la traza lleva dos (el filtro de ruido y el
        // del tenant).
        Assert.Equal(62, serviceCollection.Count);
    }

    [Fact]
    public void AddObservability_CodeDesignPlusSdkTrace_ExportsTheMongoDriverSpans()
    {
        // Arrange
        var exported = new List<string>();
        var configuration = ConfigurationUtil.GetConfiguration(new
        {
            Core = Test.Helpers.ConfigurationUtil.CoreOptions,
            Observability = Test.Helpers.ConfigurationUtil.ObservabilityOptions
        });
        var environmentMock = new Mock<IHostEnvironment>();

        environmentMock.SetupGet(x => x.EnvironmentName).Returns(Environments.Production);

        var serviceCollection = new ServiceCollection();

        serviceCollection.AddObservability(configuration, environmentMock.Object, traceBuilder: x => x.AddProcessor(new SimpleActivityExportProcessor(new CollectingExporter(exported))));

        using var serviceProvider = serviceCollection.BuildServiceProvider();
        using var driver = new ActivitySource(TelemetryNoiseFilterProcessor.MongoSourceName);

        _ = serviceProvider.GetRequiredService<TracerProvider>();

        // La operacion cuelga de una traza que llego de fuera: es trabajo, no sondeo.
        var remote = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded, isRemote: true);

        // Act
        driver.StartActivity("find db-ms-units.UnitAggregate", ActivityKind.Client, remote)?.Dispose();

        // Assert
        Assert.Contains("find db-ms-units.UnitAggregate", exported);
    }

    /// <summary>
    /// Exportador que solo anota el nombre de cada span recibido.
    /// </summary>
    private sealed class CollectingExporter(List<string> exported) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
                exported.Add(activity.DisplayName);

            return ExportResult.Success;
        }
    }
}
