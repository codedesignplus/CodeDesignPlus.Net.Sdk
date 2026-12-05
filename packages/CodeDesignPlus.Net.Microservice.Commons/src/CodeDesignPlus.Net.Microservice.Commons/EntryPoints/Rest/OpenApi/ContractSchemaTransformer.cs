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
/// that sends it is ignored. Only the inline schemas are marked: the schema of an object is a component, shared by
/// every property that uses it.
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

            if (property is OpenApiSchema inline && OpenApiSchemaHelpers.IsInline(member.PropertyType, contract))
                inline.ReadOnly = true;
        }

        return Task.CompletedTask;
    }
}
