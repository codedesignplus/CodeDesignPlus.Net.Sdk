using System.Reflection;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Takes the XML documentation of the types of the microservice to their schemas: the <c>summary</c> of the type and
/// of each property.
/// </summary>
/// <remarks>
/// Only the properties written inline get their own description; the schema of an object or an enum is a component
/// shared by every property that uses it, and it carries the description of its type.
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

        foreach (var property in context.JsonTypeInfo.Properties)
        {
            if (property.AttributeProvider is not MemberInfo member || !schema.Properties.TryGetValue(property.Name, out var target) || target is not OpenApiSchema inline)
                continue;

            if (!string.IsNullOrWhiteSpace(inline.Description) || !OpenApiSchemaHelpers.IsInline(property.PropertyType, contract))
                continue;

            inline.Description = XmlComments.Text(comments.Find(member)?.Element("summary"));
        }

        return Task.CompletedTask;
    }
}
