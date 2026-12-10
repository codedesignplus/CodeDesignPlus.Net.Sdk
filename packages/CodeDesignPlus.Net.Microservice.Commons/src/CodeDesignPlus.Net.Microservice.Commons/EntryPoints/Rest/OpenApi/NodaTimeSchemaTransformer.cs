using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using NodaTime;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Describes the NodaTime types as the text the Newtonsoft converters of NodaTime write (<c>ConfigureForNodaTime</c>).
/// </summary>
/// <remarks>
/// Without it they were objects with their internal properties (<c>calendar</c>, <c>era</c>, <c>dayOfYear</c>...), which
/// is not what travels on the wire. The schema stays inline, without a component, like a <see cref="DateTime"/>.
/// <para>
/// The description and the example of each type are the generic ones; a property that documents its own
/// (<c>summary</c> and <c>example</c>) keeps them.
/// </para>
/// </remarks>
public sealed class NodaTimeSchemaTransformer : IOpenApiSchemaTransformer
{
    private static readonly Dictionary<Type, (string Format, string Example, string Description)> Types = new()
    {
        [typeof(Instant)] = ("date-time", "2026-11-25T15:00:00Z", "An instant in UTC, ISO 8601."),
        [typeof(OffsetDateTime)] = ("date-time", "2026-11-25T10:00:00-05:00", "A date and time with its UTC offset, ISO 8601."),
        [typeof(LocalDate)] = ("date", "2026-11-25", "A calendar date without time zone, yyyy-MM-dd."),
        [typeof(LocalDateTime)] = (null, "2026-11-25T10:00:00", "A date and time without time zone, yyyy-MM-ddTHH:mm:ss."),
        [typeof(LocalTime)] = (null, "10:00:00", "A time of day without time zone, HH:mm:ss."),
        [typeof(ZonedDateTime)] = (null, "2026-11-25T10:00:00-05 America/Bogota", "A date and time in an IANA time zone."),
        [typeof(Duration)] = (null, "1:30:00", "A duration in hours, minutes and seconds, H:mm:ss; the hours can exceed 24."),
        [typeof(Offset)] = (null, "-05", "A UTC offset."),
        [typeof(Period)] = (null, "P1DT2H", "A period, ISO 8601."),
        [typeof(DateTimeZone)] = (null, "America/Bogota", "An IANA time zone identifier.")
    };

    /// <summary>
    /// Whether the type, or the type inside a <see cref="Nullable{T}"/>, is one of the NodaTime types described here.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> if it is described as text.</returns>
    public static bool Describes(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return Types.ContainsKey(Nullable.GetUnderlyingType(type) ?? type);
    }

    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        var type = context.JsonTypeInfo.Type;
        var underlying = Nullable.GetUnderlyingType(type);

        if (!Types.TryGetValue(underlying ?? type, out var map))
            return Task.CompletedTask;

        // A struct only admits null inside a Nullable<T>; a class (Period, DateTimeZone) always does.
        var nullable = underlying is not null || !type.IsValueType;

        schema.Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String;
        schema.Format = map.Format;

        // What the property says of itself (its summary and its example, set by XmlCommentsSchemaTransformer) goes
        // first; the generic text only fills what the property does not say.
        if (schema.Examples is null || schema.Examples.Count == 0)
            schema.Examples = [JsonValue.Create(map.Example)];
        else
            schema.Examples = [.. schema.Examples.Select(x => x is JsonValue value && value.TryGetValue<string>(out _) ? x : JsonValue.Create(x?.ToJsonString().Trim('"')))];

        if (string.IsNullOrWhiteSpace(schema.Description))
            schema.Description = map.Description;
        schema.Properties?.Clear();
        schema.Required?.Clear();
        schema.AdditionalProperties = null;
        schema.AnyOf = null;
        schema.OneOf = null;
        schema.AllOf = null;

        return Task.CompletedTask;
    }
}
