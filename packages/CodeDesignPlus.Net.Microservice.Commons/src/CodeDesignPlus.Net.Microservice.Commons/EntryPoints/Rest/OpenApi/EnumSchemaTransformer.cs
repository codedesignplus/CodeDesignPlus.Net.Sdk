using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Lists the values of an enum and names them.
/// </summary>
/// <remarks>
/// The enums travel as integers (Newtonsoft without <c>StringEnumConverter</c>), and an integer alone does not say what
/// it means. The schema gets the values in <c>enum</c>, their names in <c>x-enum-varnames</c> (the extension the client
/// generators read) and a legend in the description (<c>0 = Draft, 1 = Active, 5 = Cancelled</c>), which is what an MCP
/// agent reads. If a converter writes the enum as text, the values are the names.
/// </remarks>
public sealed class EnumSchemaTransformer : IOpenApiSchemaTransformer
{
    /// <summary>
    /// The extension with the names of the values, in the order of <c>enum</c>.
    /// </summary>
    public const string VarNamesExtension = "x-enum-varnames";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;

        if (!type.IsEnum || schema.Extensions?.ContainsKey(VarNamesExtension) == true)
            return Task.CompletedTask;

        var members = Enum.GetValues(type)
            .Cast<object>()
            .Select(value => (Value: Convert.ToInt64(value, CultureInfo.InvariantCulture), Name: Enum.GetName(type, value)))
            .ToList();

        var nullable = schema.Has(JsonSchemaType.Null);
        var asText = schema.Type is null || schema.Has(JsonSchemaType.String);

        schema.Type = (asText ? JsonSchemaType.String : JsonSchemaType.Integer) | (nullable ? JsonSchemaType.Null : 0);
        schema.Enum = members.Select(x => asText ? JsonValue.Create(x.Name) : (JsonNode)JsonValue.Create(x.Value)).ToList();

        if (nullable)
            schema.Enum.Add(null);

        schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        schema.Extensions[VarNamesExtension] = new JsonNodeExtension(new JsonArray(members.Select(x => (JsonNode)JsonValue.Create(x.Name)).ToArray()));

        if (!asText)
            schema.Description = OpenApiSchemaHelpers.Append(schema.Description, string.Join(", ", members.Select(x => $"{x.Value} = {x.Name}")), "\n\n");

        return Task.CompletedTask;
    }
}
