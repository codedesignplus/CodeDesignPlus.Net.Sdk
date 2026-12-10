using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace CodeDesignPlus.Net.Microservice.Commons.Mediation;

/// <summary>
/// Extensions for configuring Mediator in the service container.
/// </summary>
/// <remarks>
/// Mediator (https://github.com/martinothamar/Mediator) builds the mediator with a source generator, so the
/// <c>AddMediator</c> method is generated in each microservice, not here. The entry project (Rest, gRpc or Worker)
/// references <c>Mediator.SourceGenerator</c>, points it to the assembly with the handlers and uses the scoped lifetime,
/// because the handlers depend on scoped services (repositories, the user context):
/// <code>
/// services.AddMediator(options =>
/// {
///     options.ServiceLifetime = ServiceLifetime.Scoped;
///     options.Assemblies = [typeof(Application.Startup)];
/// });
/// services.AddMediatorPipelines();
/// </code>
/// </remarks>
public static class MediatorExtensions
{
    /// <summary>
    /// Registers the pipeline behaviors every request goes through before its handler, in this order:
    /// <list type="number">
    /// <item><description><see cref="ValueObjectValidationPipeline{TMessage, TResponse}"/>: the value objects of the request.</description></item>
    /// <item><description><see cref="ValidationPipeline{TMessage, TResponse}"/>: the FluentValidation validators of the request.</description></item>
    /// </list>
    /// </summary>
    /// <param name="services">The service container.</param>
    /// <returns>The service container with the pipeline behaviors registered.</returns>
    /// <remarks>
    /// The behaviors are scoped, like the validators they resolve, so Mediator must use <see cref="ServiceLifetime.Scoped"/>.
    /// They run in the order they are registered.
    /// </remarks>
    public static IServiceCollection AddMediatorPipelines(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The value objects of the request first: their constructor no longer validates, and a request with an
        // invalid one is rejected with the error it was rejected with when the constructor did (Kappali pendings/737).
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValueObjectValidationPipeline<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationPipeline<,>));

        return services;
    }
}
