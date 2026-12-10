using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Helpers shared by the transformers.
/// </summary>
internal static class OpenApiSchemaHelpers
{
    /// <summary>
    /// Whether the schema of a type is written inline, so a transformer can change it for one property without
    /// changing every other use of the type: numbers, text, dates, identifiers and the values a converter writes.
    /// Objects and enums become components, shared by every property that uses them.
    /// </summary>
    /// <param name="type">The type of the property.</param>
    /// <param name="contract">The Newtonsoft contract of the microservice.</param>
    /// <returns><see langword="true"/> if the schema of the type is not a component.</returns>
    public static bool IsInline(Type type, NewtonsoftContract contract)
    {
        if (type is null)
            return false;

        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type.IsEnum)
            return false;

        return type.IsPrimitive
            || type == typeof(string)
            || type == typeof(decimal)
            || type == typeof(Guid)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(DateOnly)
            || type == typeof(TimeOnly)
            || type == typeof(TimeSpan)
            || type == typeof(Uri)
            || type.IsArray
            || (type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && !typeof(System.Collections.IDictionary).IsAssignableFrom(type))
            || contract.IsConverted(type);
    }

    /// <summary>
    /// Whether the schema has the given JSON type, alone or with others (<c>["integer", "null"]</c>).
    /// </summary>
    public static bool Has(this IOpenApiSchema schema, JsonSchemaType type) => schema?.Type is { } value && (value & type) == type;

    /// <summary>
    /// Appends a sentence to a description, once.
    /// </summary>
    public static string Append(string description, string text, string separator = " ")
    {
        if (string.IsNullOrWhiteSpace(description))
            return text;

        return description.Contains(text, StringComparison.Ordinal) ? description : $"{description.TrimEnd()}{separator}{text}";
    }
}
