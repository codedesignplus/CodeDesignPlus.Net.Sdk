using CodeDesignPlus.Net.Microservice.Commons.FluentValidation;
using CodeDesignPlus.Net.Microservice.Commons.Mediation;
using CodeDesignPlus.Net.Microservice.Commons.Test.Helpers.Application.Commands;
using CodeDesignPlus.Net.Microservice.Commons.Test.Helpers.Application.Queries;
using CodeDesignPlus.Net.Microservice.Commons.Test.Helpers.Models;
using FluentValidation;
using Mediator;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.Mediation;

/// <summary>
/// Wires Mediator the way a microservice does: the AddMediator generated in this project plus the SDK pipelines.
/// </summary>
public class MediatorExtensionsTest
{
    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddFluentValidation<Startup>();
        services.AddMediator(options => options.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddMediatorPipelines();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    public void AddMediatorPipelines_RegistersBothPipelinesInOrder()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddMediatorPipelines();

        // Assert
        var pipelines = services.Where(x => x.ServiceType == typeof(IPipelineBehavior<,>)).ToList();

        Assert.Equal(2, pipelines.Count);
        Assert.Equal(typeof(ValueObjectValidationPipeline<,>), pipelines[0].ImplementationType);
        Assert.Equal(typeof(ValidationPipeline<,>), pipelines[1].ImplementationType);
        Assert.All(pipelines, x => Assert.Equal(ServiceLifetime.Scoped, x.Lifetime));
    }

    [Fact]
    public void AddMediatorPipelines_ServicesIsNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => MediatorExtensions.AddMediatorPipelines(null!));
    }

    [Fact]
    public async Task Send_ValidCommand_ReachesTheHandler()
    {
        // Arrange
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        // Act
        var result = await mediator.Send(new CreateOrderCommand(Guid.NewGuid(), new Client { Id = Guid.NewGuid(), Name = "Client", LastName = "Test" }));

        // Assert
        Assert.Equal(Unit.Value, result);
    }

    [Fact]
    public async Task Send_InvalidCommand_ThrowsValidationException()
    {
        // Arrange
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(async () => await mediator.Send(new CreateOrderCommand(Guid.Empty, null!)));
    }

    [Fact]
    public async Task Send_Query_ReturnsTheResponse()
    {
        // Arrange
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        // Act
        var response = await mediator.Send(new ProductRequest());

        // Assert
        Assert.NotNull(response);
    }
}
