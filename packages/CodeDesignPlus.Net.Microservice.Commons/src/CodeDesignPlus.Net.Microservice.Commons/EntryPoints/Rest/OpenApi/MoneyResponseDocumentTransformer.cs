using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Says in the description of an operation that the amounts of its response are in cents.
/// </summary>
/// <remarks>
/// <see cref="MinorUnitsSchemaTransformer"/> marks every amount in the schema, but the MCP gateway only gives the agent
/// the input schema of each tool, not the one of the response: the mark of <c>totalDue: 706167868</c> did not reach it
/// and it read pesos. The description does reach it, so the notice goes there, only on the operations whose successful
/// response carries an amount.
/// <para>
/// The summary is the title of the operation, and in the main document, the one Scalar shows to the clients, the
/// notice stays out of it: the title read «Gets a lease Money amounts in the response are…». Only the MCP document
/// also adds it to the summary, because when an operation has one the gateway uses the summary and drops the
/// description. A summary without a final period gets one before the notice.
/// </para>
/// </remarks>
public sealed class MoneyResponseDocumentTransformer : IOpenApiDocumentTransformer
{
    /// <summary>
    /// The sentence the description gets.
    /// </summary>
    public const string Notice = "Money amounts in the response are integers in the minor unit of the currency (cents): 12500050 is 125,000.50 COP.";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);

        foreach (var operation in document.Paths?.Values.SelectMany(x => x.Operations?.Values.AsEnumerable() ?? []) ?? [])
        {
            var success = operation.Responses?
                .Where(x => x.Key.StartsWith('2'))
                .SelectMany(x => x.Value.Content?.Values ?? [])
                .Select(x => x.Schema)
                .Where(x => x is not null) ?? [];

            if (!success.Any(schema => HasMoney(schema, document, [])))
                continue;

            operation.Description = OpenApiSchemaHelpers.Append(operation.Description, Notice, "\n\n");

            if (context.DocumentName == OpenApiDocuments.Mcp && !string.IsNullOrWhiteSpace(operation.Summary))
                operation.Summary = OpenApiSchemaHelpers.Append(operation.Summary, Notice, EndsASentence(operation.Summary) ? " " : ". ");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Whether the text already ends a sentence, so the notice follows it after a space and not glued to its last word
    /// («Gets an accounting entry Money amounts…»).
    /// </summary>
    private static bool EndsASentence(string text) => text.TrimEnd() is { Length: > 0 } trimmed && trimmed[^1] is '.' or '!' or '?' or ':';

    private static bool HasMoney(IOpenApiSchema schema, OpenApiDocument document, HashSet<string> visited)
    {
        if (schema is null)
            return false;

        if (schema is OpenApiSchemaReference reference)
        {
            var id = reference.Reference?.Id;

            if (id is null || !visited.Add(id) || document.Components?.Schemas?.TryGetValue(id, out var target) != true)
                return false;

            return HasMoney(target, document, visited);
        }

        if (schema.Extensions?.ContainsKey(MinorUnitsSchemaTransformer.Extension) == true)
            return true;

        return (schema.Properties?.Values.Any(x => HasMoney(x, document, visited)) ?? false)
            || HasMoney(schema.Items, document, visited)
            || HasMoney(schema.AdditionalProperties, document, visited)
            || (schema.AllOf?.Any(x => HasMoney(x, document, visited)) ?? false)
            || (schema.OneOf?.Any(x => HasMoney(x, document, visited)) ?? false)
            || (schema.AnyOf?.Any(x => HasMoney(x, document, visited)) ?? false);
    }
}
