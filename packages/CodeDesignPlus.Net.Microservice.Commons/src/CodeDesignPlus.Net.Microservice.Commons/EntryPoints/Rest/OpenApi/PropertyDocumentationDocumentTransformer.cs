using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Gives the description, the example and the read-only mark of a property to the properties whose schema is a
/// reference to a component: an enum, a value object, an <c>Item&lt;T&gt;</c>, and their nullable form
/// (<c>oneOf [null, $ref]</c>).
/// </summary>
/// <remarks>
/// <para>
/// A schema transformer cannot do it: while it runs, the schema of the property is the same that becomes the component,
/// and the description of one property would end up in every property of that type. Here the components already
/// exist and the reference of each property is its own.
/// </para>
/// <para>
/// In OpenAPI 3.1 the description and the example go next to the <c>$ref</c>, as JSON Schema 2020-12 allows. OpenAPI
/// 3.0 ignores whatever is next to a <c>$ref</c>, so in that version the reference goes inside an <c>allOf</c> that
/// carries them. A read-only property goes inside an <c>allOf</c> with <c>readOnly</c> in both versions, so a client
/// and the contract verifier see it on the property and not on the component. The nullable form is already an inline
/// <c>oneOf</c>, and they go on it.
/// </para>
/// <para>
/// What to say of each property comes from <see cref="XmlCommentsSchemaTransformer"/>, and whether it is read-only from
/// <see cref="ContractSchemaTransformer"/>, in the extension <see cref="Extension"/> of the component, which is
/// removed here.
/// </para>
/// </remarks>
public sealed class PropertyDocumentationDocumentTransformer : IOpenApiDocumentTransformer
{
    /// <summary>
    /// The extension with the documentation and the read-only mark of the properties that are a reference, by property
    /// name. It does not reach the document.
    /// </summary>
    public const string Extension = "x-property-documentation";

    /// <summary>
    /// The key of the description in each property of <see cref="Extension"/>.
    /// </summary>
    internal const string Description = "description";

    /// <summary>
    /// The key of the example in each property of <see cref="Extension"/>.
    /// </summary>
    internal const string Example = "example";

    /// <summary>
    /// The key of the read-only mark in each property of <see cref="Extension"/>.
    /// </summary>
    internal const string ReadOnly = "readOnly";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);

        if (document.Components?.Schemas is not { Count: > 0 } schemas)
            return Task.CompletedTask;

        var version = context.ApplicationServices.GetService<IOptionsMonitor<OpenApiOptions>>()?.Get(context.DocumentName).OpenApiVersion ?? OpenApiSpecVersion.OpenApi3_1;

        foreach (var schema in schemas.Values.OfType<OpenApiSchema>())
        {
            if (schema.Extensions is null || !schema.Extensions.Remove(Extension, out var extension))
                continue;

            if (extension is not JsonNodeExtension { Node: JsonObject properties } || schema.Properties is null)
                continue;

            foreach (var (name, documentation) in properties)
            {
                if (!schema.Properties.TryGetValue(name, out var property))
                    continue;

                var description = documentation?[Description]?.GetValue<string>();
                var example = documentation?[Example]?.GetValue<string>();
                var readOnly = documentation?[ReadOnly]?.GetValue<bool>() == true;

                schema.Properties[name] = Describe(property, description, example, readOnly, document, version);
            }
        }

        return Task.CompletedTask;
    }

    private static IOpenApiSchema Describe(IOpenApiSchema property, string description, string example, bool readOnly, OpenApiDocument document, OpenApiSpecVersion version)
    {
        if (property is OpenApiSchemaReference reference && reference.Reference?.Id is { } id)
        {
            var target = (document.Components.Schemas.TryGetValue(id, out var found) ? found : null);
            var examples = example is null ? null : new List<JsonNode> { XmlCommentsSchemaTransformer.Example(example, target) };

            if (readOnly || version == OpenApiSpecVersion.OpenApi3_0)
                return new OpenApiSchema { AllOf = [reference], Description = description, Examples = examples, ReadOnly = readOnly };

            var described = new OpenApiSchemaReference(id, document);

            described.Reference.Description = description;
            described.Reference.Examples = examples;

            return described;
        }

        if (property is OpenApiSchema inline)
        {
            if (readOnly)
                inline.ReadOnly = true;

            if (string.IsNullOrWhiteSpace(inline.Description))
                inline.Description = description;

            if (example is not null && (inline.Examples is null || inline.Examples.Count == 0))
                inline.Examples = [XmlCommentsSchemaTransformer.Example(example, Resolve(inline, document))];
        }

        return property;
    }

    /// <summary>
    /// The schema that says what type the value is: the component behind a reference, or the branch of a nullable
    /// <c>oneOf</c>/<c>anyOf</c> that is not <c>null</c>.
    /// </summary>
    private static IOpenApiSchema Resolve(IOpenApiSchema schema, OpenApiDocument document)
    {
        if (schema is OpenApiSchemaReference reference)
            return reference.Reference?.Id is { } id ? (document.Components?.Schemas?.TryGetValue(id, out var found) == true ? found : null) : null;

        if (schema.Type is not null)
            return schema;

        var branch = (schema.OneOf ?? []).Concat(schema.AnyOf ?? []).FirstOrDefault(x => x is OpenApiSchemaReference || (x.Type is { } type && type != JsonSchemaType.Null));

        return branch is null ? schema : Resolve(branch, document);
    }
}
