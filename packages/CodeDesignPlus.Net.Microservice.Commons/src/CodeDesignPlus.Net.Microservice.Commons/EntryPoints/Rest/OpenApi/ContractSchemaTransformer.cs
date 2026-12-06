using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Newtonsoft.Json.Serialization;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Marks as read-only the properties Newtonsoft writes and never reads, and leaves as required only what Newtonsoft
/// requires.
/// </summary>
/// <remarks>
/// A property is writable for Newtonsoft if it has a setter it can use, or if the constructor it deserializes with
/// (<c>[JsonConstructor]</c>) has a parameter with its name: the value objects of the domain have private setters and
/// are filled by the constructor. A computed property (<c>Label => $"Spot {Number}"</c>) is read-only, and a client
/// that sends it is ignored. The inline schemas are marked here. The schema of an object or an enum is a component,
/// shared by every property that uses it: the mark is kept in the extension
/// <see cref="PropertyDocumentationDocumentTransformer.Extension"/>, and
/// <see cref="PropertyDocumentationDocumentTransformer"/> puts it on the reference of that property alone.
/// <para>
/// The generator marks as required every parameter of the constructor without a default value; Newtonsoft fills a
/// missing one with its default. Here the list starts again with the properties Newtonsoft does require
/// (<c>Required.Always</c> or <c>Required.AllowNull</c>), and the rules of the validator add theirs later.
/// </para>
/// </remarks>
/// <param name="contract">The Newtonsoft contract of the microservice.</param>
public sealed class ContractSchemaTransformer(NewtonsoftContract contract) : IOpenApiSchemaTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        if (context.JsonTypeInfo.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object || schema.Properties is null || schema.Properties.Count == 0)
            return Task.CompletedTask;

        if (contract.Resolver.ResolveContract(context.JsonTypeInfo.Type) is not JsonObjectContract objectContract)
            return Task.CompletedTask;

        var creator = objectContract.CreatorParameters.Select(x => x.PropertyName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        schema.Required = objectContract.Properties
            .Where(x => !x.Ignored && x.Required is Newtonsoft.Json.Required.Always or Newtonsoft.Json.Required.AllowNull && schema.Properties.ContainsKey(x.PropertyName))
            .Select(x => x.PropertyName)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var (name, property) in schema.Properties)
        {
            var member = objectContract.Properties.GetClosestMatchProperty(name);

            if (member is null || member.Writable || creator.Contains(name))
                continue;

            if (OpenApiSchemaHelpers.IsInline(member.PropertyType, contract))
            {
                if (property is OpenApiSchema inline)
                    inline.ReadOnly = true;

                continue;
            }

            MarkReferenceAsReadOnly(schema, name);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Keeps in the extension of the schema that the property, a reference to a component, is read-only.
    /// </summary>
    /// <param name="schema">The schema of the object.</param>
    /// <param name="name">The name of the property on the wire.</param>
    private static void MarkReferenceAsReadOnly(OpenApiSchema schema, string name)
    {
        schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();

        if (!schema.Extensions.TryGetValue(PropertyDocumentationDocumentTransformer.Extension, out var extension) || extension is not JsonNodeExtension { Node: JsonObject properties })
        {
            properties = [];
            schema.Extensions[PropertyDocumentationDocumentTransformer.Extension] = new JsonNodeExtension(properties);
        }

        if (properties[name] is not JsonObject documentation)
        {
            documentation = [];
            properties[name] = documentation;
        }

        documentation[PropertyDocumentationDocumentTransformer.ReadOnly] = true;
    }
}
