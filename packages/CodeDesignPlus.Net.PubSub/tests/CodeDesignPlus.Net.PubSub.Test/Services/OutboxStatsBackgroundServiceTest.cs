using System.Diagnostics.Metrics;
using CodeDesignPlus.Net.Core.Abstractions.Outbox;
using CodeDesignPlus.Net.PubSub.Diagnostics;
using CodeDesignPlus.Net.PubSub.Test.Helpers.Services;

namespace CodeDesignPlus.Net.PubSub.Test.Services;

/// <summary>
/// El estado de la bandeja de salida se publica como métrica con lo que dejó la última lectura periódica: pendientes,
/// antigüedad del más viejo y agotados; si una lectura falla, se conservan los valores anteriores (pendings/794).
/// </summary>
public class OutboxStatsBackgroundServiceTest
{
    private const string Topic = "codedesignplus.xunit-pub-sub.v1.user.created";

    private readonly InMemoryOutboxStore store = new();
    private readonly ListLogger<OutboxStatsBackgroundService> logger = new();
    private readonly PubSubOptions options = new();

    [Fact]
    public async Task RefreshAsync_PendingAndExhausted_PublishesTheCountsAndTheOldestAge()
    {
        // Arrange: tres pendientes, el más viejo de hace una hora, y uno agotado.
        var now = SystemClock.Instance.GetCurrentInstant();
        var messages = new[] { NewMessage(now - Duration.FromHours(1)), NewMessage(now - Duration.FromMinutes(5)), NewMessage(now), NewMessage(now - Duration.FromHours(5)) };

        await this.store.AddAsync(messages, CancellationToken.None);
        await this.store.MarkFailedAsync(messages[3].Id, "Service Bus is down.", null, CancellationToken.None);

        // Act
        await this.Create().RefreshAsync(CancellationToken.None);

        // Assert
        var observed = Observe();

        Assert.Equal((3d, true, 1d), (observed[PubSubMetrics.OutboxPendingName], observed[PubSubMetrics.OutboxOldestPendingAgeName] is >= 3600 and < 3660, observed[PubSubMetrics.OutboxFailedName]));
    }

    [Fact]
    public async Task RefreshAsync_EmptyOutbox_PublishesZeros()
    {
        // Act
        await this.Create().RefreshAsync(CancellationToken.None);

        // Assert
        var observed = Observe();

        Assert.Equal((0d, 0d, 0d), (observed[PubSubMetrics.OutboxPendingName], observed[PubSubMetrics.OutboxOldestPendingAgeName], observed[PubSubMetrics.OutboxFailedName]));
    }

    [Fact]
    public async Task RefreshAsync_ReadFails_KeepsTheLastValues()
    {
        // Arrange
        await this.store.AddAsync([NewMessage(), NewMessage()], CancellationToken.None);

        var service = this.Create();

        await service.RefreshAsync(CancellationToken.None);

        await this.store.AddAsync([NewMessage()], CancellationToken.None);

        this.store.FailOnStats = true;

        // Act
        var refreshed = await service.RefreshAsync(CancellationToken.None);

        // Assert
        Assert.Equal((false, 2d), (refreshed, Observe()[PubSubMetrics.OutboxPendingName]));
    }

    [Fact]
    public async Task RefreshAsync_ReadFails_LogsAWarning()
    {
        // Arrange
        this.store.FailOnStats = true;

        // Act
        await this.Create().RefreshAsync(CancellationToken.None);

        // Assert
        Assert.Contains(this.logger.Entries, x => x.Level == LogLevel.Warning && x.Message.Contains("outbox stats"));
    }

    [Fact]
    public async Task ExecuteAsync_Running_RefreshesEveryInterval()
    {
        // Arrange
        this.options.Outbox.StatsIntervalSeconds = 1;

        await this.store.AddAsync([.. Enumerable.Range(0, 7).Select(_ => NewMessage())], CancellationToken.None);

        var service = this.Create();

        // Act
        await service.StartAsync(CancellationToken.None);

        await Task.Delay(TimeSpan.FromMilliseconds(1600));

        await service.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(7d, Observe()[PubSubMetrics.OutboxPendingName]);
    }

    [Fact]
    public async Task ExecuteAsync_NoStore_EndsWithoutReading()
    {
        // Arrange
        var service = new OutboxStatsBackgroundService(Microsoft.Extensions.Options.Options.Create(this.options), this.logger);

        // Act
        await service.StartAsync(CancellationToken.None);

        // Assert
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(service.ExecuteTask.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ExecuteAsync_IntervalZero_EndsWithoutReading()
    {
        // Arrange
        this.options.Outbox.StatsIntervalSeconds = 0;
        this.store.FailOnStats = true;

        var service = this.Create();

        // Act
        await service.StartAsync(CancellationToken.None);

        // Assert
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal((true, 0), (service.ExecuteTask.IsCompletedSuccessfully, this.logger.Entries.Count));
    }

    private OutboxStatsBackgroundService Create() => new(Microsoft.Extensions.Options.Options.Create(this.options), this.logger, this.store);

    /// <summary>
    /// Pide a las métricas de la bandeja su valor, como lo haría el exportador de OpenTelemetry.
    /// </summary>
    private static Dictionary<string, double> Observe()
    {
        var observed = new Dictionary<string, double>();

        using var listener = new MeterListener();

        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == PubSubMetrics.MeterName && instrument.Name.StartsWith("codedesignplus.outbox.", StringComparison.Ordinal))
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };

        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) => observed[instrument.Name] = value);
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) => observed[instrument.Name] = value);

        listener.Start();
        listener.RecordObservableInstruments();

        return observed;
    }

    private static OutboxMessage NewMessage(Instant? createdAt = null)
    {
        return new OutboxMessage(Guid.NewGuid(), Topic, "UserCreatedEvent", Guid.NewGuid(), "{}", [], createdAt ?? SystemClock.Instance.GetCurrentInstant(), 0);
    }
}
