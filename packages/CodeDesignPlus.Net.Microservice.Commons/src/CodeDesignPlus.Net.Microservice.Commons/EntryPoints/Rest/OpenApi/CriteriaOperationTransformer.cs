using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using CriteriaModel = CodeDesignPlus.Net.Core.Abstractions.Models.Criteria.Criteria;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Explains the parameters of a search (<see cref="CriteriaModel"/>): the syntax of the filter and of the order, and the
/// paging, with an example of each.
/// </summary>
/// <remarks>
/// The <c>[FromQuery] Criteria</c> of an action opens into five query parameters, and the XML documentation of the
/// SDK does not travel with the microservice: without this, a client saw <c>Filters</c> and <c>OrderBy</c> with no
/// word on how to write them. A description the action already gives is kept.
/// </remarks>
public sealed class CriteriaOperationTransformer : IOpenApiOperationTransformer
{
    private static readonly Dictionary<string, (string Description, JsonNode Example)> Parameters = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(CriteriaModel.Filters)] = (
            "Conditions the records must meet, written as `property`, `operator` and `value`, and joined with `|and|` or " +
            "`|or|`. The property is written as in the response, and a nested one with a dot (`address.city`).\n\n" +
            "Operators: `=` equal, `!=` different, `<` `<=` `>` `>=` compare, `~=` contains, `^=` starts with, " +
            "`$=` ends with, `@=` is one of a comma-separated list.\n\n" +
            "`=null` and `!=null` look for the records without a value or with one. A property that does not exist, an " +
            "operator that does not apply to its type or a value of another type is answered with a `400`.",
            JsonValue.Create("name~=ced|and|isActive=true")),
        [nameof(CriteriaModel.OrderBy)] = ("The property to order by, written as in the response.", JsonValue.Create("name")),
        [nameof(CriteriaModel.OrderType)] = ("The direction of the order. It applies only with `orderBy`.", null),
        [nameof(CriteriaModel.Skip)] = ("How many records to skip from the start, to ask for the next page.", JsonValue.Create(0)),
        [nameof(CriteriaModel.Limit)] = ("How many records to return at most.", JsonValue.Create(10))
    };

    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        var names = context.Description.ParameterDescriptions
            .Where(x => x.ModelMetadata?.ContainerType == typeof(CriteriaModel))
            .Select(x => x.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (names.Count == 0)
            return Task.CompletedTask;

        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>().Where(x => x.In == ParameterLocation.Query && names.Contains(x.Name)) ?? [])
        {
            if (!Parameters.TryGetValue(parameter.Name, out var known))
                continue;

            if (string.IsNullOrWhiteSpace(parameter.Description))
                parameter.Description = known.Description;

            if (known.Example is not null && parameter.Example is null)
                parameter.Example = known.Example.DeepClone();
        }

        return Task.CompletedTask;
    }
}
