using Mediator;

namespace CodeDesignPlus.Net.xUnit.Microservice.Test.Helpers;

public record GetOrderByIdQuery(Guid Id) : IQuery<OrderResponse>;

public class OrderResponse
{
}

public class GetOrderByIdQueryHandler : IQueryHandler<GetOrderByIdQuery, OrderResponse>
{
    public ValueTask<OrderResponse> Handle(GetOrderByIdQuery query, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(new OrderResponse());
    }
}
