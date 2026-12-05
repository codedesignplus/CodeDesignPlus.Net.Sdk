using Mediator;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.Helpers.Application.Queries;

public class ProductQueryHandler : IQueryHandler<ProductRequest, ProductResponse>
{
    public ValueTask<ProductResponse> Handle(ProductRequest query, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(new ProductResponse());
    }
}