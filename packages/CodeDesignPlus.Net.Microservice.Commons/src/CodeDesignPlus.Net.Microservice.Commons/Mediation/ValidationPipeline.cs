using FluentValidation;
using Mediator;

namespace CodeDesignPlus.Net.Microservice.Commons.Mediation;

/// <summary>
/// Validation pipeline for handling requests and responses.
/// </summary>
/// <typeparam name="TMessage">Type of the message (command, query or request).</typeparam>
/// <typeparam name="TResponse">Type of the response.</typeparam>
/// <param name="validators">Collection of validators for the message.</param>
public class ValidationPipeline<TMessage, TResponse>(IEnumerable<IValidator<TMessage>> validators)
    : IPipelineBehavior<TMessage, TResponse> where TMessage : notnull, IMessage
{
    private readonly IEnumerable<IValidator<TMessage>> validators = validators;

    /// <summary>
    /// Handles the message and performs validation.
    /// </summary>
    /// <param name="message">Client message.</param>
    /// <param name="next">Delegate for the next action in the pipeline.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Server response.</returns>
    /// <exception cref="ValidationException">Thrown when there are validation errors.</exception>
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        var context = new ValidationContext<TMessage>(message);

        var failures = validators
            .Select(x => x.Validate(context))
            .SelectMany(x => x.Errors)
            .Where(x => x != null)
            .ToList();

        if (failures.Count != 0)
            throw new ValidationException(failures);

        return await next(message, cancellationToken);
    }
}
