using Mediator;
using CodeDesignPlus.Net.Microservice.Domain.Entities;

namespace CodeDesignPlus.Net.xUnit.Microservice.Test.Helpers;

public record CreateOrderCommand(Guid Id, string Status, ClientEntity Client) : ICommand;

public class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand>
{
    public ValueTask<Unit> Handle(CreateOrderCommand command, CancellationToken cancellationToken)
    {
        return Unit.ValueTask;
    }
}
