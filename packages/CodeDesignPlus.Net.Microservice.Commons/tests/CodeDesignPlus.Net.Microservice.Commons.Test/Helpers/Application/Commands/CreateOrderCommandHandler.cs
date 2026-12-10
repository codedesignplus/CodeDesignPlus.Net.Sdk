using Mediator;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.Helpers.Application.Commands;

public class CreateOrderCommandHandler() : ICommandHandler<CreateOrderCommand>
{
    public ValueTask<Unit> Handle(CreateOrderCommand command, CancellationToken cancellationToken)
    {
        return Unit.ValueTask;
    }
}

