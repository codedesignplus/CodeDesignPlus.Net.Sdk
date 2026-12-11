using CodeDesignPlus.Net.Observability.Abstractions;
using OpenTelemetry;

namespace CodeDesignPlus.Net.Observability.Test;

public class TenantTelemetryTest : IDisposable
{
    public TenantTelemetryTest()
    {
        Baggage.Current = default;
    }

    public void Dispose()
    {
        Baggage.Current = default;

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void GetLogScope_WhenTenantWasSeeded_UsesTheBaggage()
    {
        var seeded = Guid.NewGuid();

        TenantTelemetry.Seed(seeded, "Conjunto Los Alamos");

        var scope = TenantTelemetry.GetLogScope(Guid.NewGuid());

        Assert.Equal(seeded.ToString(), scope[TenantTelemetry.IdKey]);
        Assert.Equal("Conjunto Los Alamos", scope[TenantTelemetry.NameKey]);
    }

    [Fact]
    public void GetLogScope_WhenNothingWasSeeded_FallsBackToTheGivenTenantWithoutName()
    {
        var fallback = Guid.NewGuid();

        var scope = TenantTelemetry.GetLogScope(fallback);

        Assert.Equal(fallback.ToString(), scope[TenantTelemetry.IdKey]);
        Assert.False(scope.ContainsKey(TenantTelemetry.NameKey));
    }

    [Fact]
    public void GetLogScope_WhenThereIsNoTenant_ReturnsAnEmptyScope()
    {
        var scope = TenantTelemetry.GetLogScope(Guid.Empty);

        Assert.Empty(scope);
    }
}
