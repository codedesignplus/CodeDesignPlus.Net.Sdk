using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Takes the XML documentation of the types of the microservice to their schemas: the <c>summary</c> of the type and
/// of each property, and the <c>example</c> of each property.
/// </summary>
/// <remarks>
/// <para>
/// The <c>example</c> of a property is its own element or, in a positional record, the one written inside the
/// <c>param</c> of the record, which the compiler copies into the <c>summary</c> of the property
/// (<see cref="XmlComments.Example"/>). Either way it becomes the example of the schema and stays out of the description.
/// </para>
/// <para>
/// A property written inline gets its description and its example here. The schema of an object or an enum becomes a
/// component shared by every property that uses it, and it carries the description of its type: what is said of the
/// property is kept in the extension <see cref="PropertyDocumentationDocumentTransformer.Extension"/> of the schema
/// that has it, and <see cref="PropertyDocumentationDocumentTransformer"/> puts it next to the reference once the
/// components exist.
/// </para>
/// </remarks>
/// <param name="comments">The documentation of the microservice.</param>
/// <param name="contract">The Newtonsoft contract of the microservice.</param>
public sealed class XmlCommentsSchemaTransformer(XmlComments comments, NewtonsoftContract contract) : IOpenApiSchemaTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;

        if (string.IsNullOrWhiteSpace(schema.Description) && (type.IsEnum || context.JsonTypeInfo.Kind == System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object))
            schema.Description = XmlComments.Text(comments.Find(type)?.Element("summary"));

        if (schema.Properties is null || context.JsonTypeInfo.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object)
            return Task.CompletedTask;

        var referenced = new JsonObject();

        foreach (var property in context.JsonTypeInfo.Properties)
        {
            if (property.AttributeProvider is not MemberInfo member || !schema.Properties.TryGetValue(property.Name, out var target))
                continue;

            var documentation = comments.Find(member);
            var description = XmlComments.Text(documentation?.Element("summary"));
            var example = XmlComments.Example(documentation);

            if (description is null && example is null)
                continue;

            if (target is OpenApiSchema inline && OpenApiSchemaHelpers.IsInline(property.PropertyType, contract))
            {
                if (string.IsNullOrWhiteSpace(inline.Description))
                    inline.Description = description;

                if (example is not null && (inline.Examples is null || inline.Examples.Count == 0))
                    inline.Examples = [Example(example, inline)];

                continue;
            }

            referenced[property.Name] = new JsonObject
            {
                [PropertyDocumentationDocumentTransformer.Description] = description,
                [PropertyDocumentationDocumentTransformer.Example] = example
            };
        }

        if (referenced.Count > 0)
        {
            schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            schema.Extensions[PropertyDocumentationDocumentTransformer.Extension] = new JsonNodeExtension(referenced);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The value of an <c>example</c>: the text as it is for a string; for anything else, the JSON it is written in
    /// (<c>true</c>, <c>3</c>, <c>["a","b"]</c>), or the text if it is not JSON.
    /// </summary>
    /// <param name="text">The content of the <c>example</c> element.</param>
    /// <param name="schema">The schema of the property, or the one it refers to.</param>
    /// <returns>The example.</returns>
    internal static JsonNode Example(string text, IOpenApiSchema schema)
    {
        if (schema?.Type is { } type && type.HasFlag(JsonSchemaType.String))
            return JsonValue.Create(text);

        try
        {
            return JsonNode.Parse(text) ?? JsonValue.Create(text);
        }
        catch (System.Text.Json.JsonException)
        {
            return JsonValue.Create(text);
        }
    }
}
