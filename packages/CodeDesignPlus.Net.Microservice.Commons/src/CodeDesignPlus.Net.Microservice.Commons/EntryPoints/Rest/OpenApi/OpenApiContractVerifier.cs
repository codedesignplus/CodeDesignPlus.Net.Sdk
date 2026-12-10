using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// The kind of difference between the OpenAPI schema and what Newtonsoft serializes.
/// </summary>
public enum ContractMismatchKind
{
    /// <summary>
    /// Newtonsoft writes the property and the schema does not have it, or the document has no schema for the type.
    /// </summary>
    MissingInSchema,

    /// <summary>
    /// The schema has the property and Newtonsoft does not write it.
    /// </summary>
    NotSerialized,

    /// <summary>
    /// The body can carry the property and the schema marks it read-only.
    /// </summary>
    ReadOnlyButWritable,

    /// <summary>
    /// The schema lets a client send the property and Newtonsoft ignores it when deserializing.
    /// </summary>
    WritableButIgnored,

    /// <summary>
    /// A converter writes the type as a single value and the schema does not describe it that way: it describes it as an
    /// object, or leaves it without a type (<c>{}</c>).
    /// </summary>
    ConverterNotDescribedAsValue,

    /// <summary>
    /// The example of the schema cannot be deserialized into the type.
    /// </summary>
    InvalidExample
}

/// <summary>
/// A difference between the OpenAPI schema of a type and its Newtonsoft contract.
/// </summary>
/// <param name="Type">The .NET type.</param>
/// <param name="Property">The property, with its name on the wire; empty if the difference is about the whole type.</param>
/// <param name="Kind">The kind of difference.</param>
/// <param name="Detail">The explanation for whoever reads the test.</param>
public sealed record ContractMismatch(Type Type, string Property, ContractMismatchKind Kind, string Detail)
{
    /// <summary>
    /// The difference in one line, for the message of the test.
    /// </summary>
    public override string ToString() => $"{this.Type.FullName}.{this.Property}: {this.Kind} — {this.Detail}";
}

/// <summary>
/// Checks that the OpenAPI document of a microservice describes the contract Newtonsoft really serializes.
/// </summary>
/// <remarks>
/// The document is the contract a client or the MCP gateway calls the microservice with. This check walks the types of
/// every body and every response of the controllers, with the Newtonsoft settings of MVC of the microservice itself,
/// and compares them with the schemas of the generated document. It works in the integration tests of any microservice,
/// on its test server, and fails the day someone adds a type with a shape the document does not describe.
/// </remarks>
public static class OpenApiContractVerifier
{
    /// <summary>
    /// Verifies every operation of the registered controllers that the document includes.
    /// </summary>
    /// <param name="services">The application services, with MVC, Newtonsoft and the OpenAPI documents registered.</param>
    /// <param name="documentName">The document to verify.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The differences found; empty if the contract is faithful.</returns>
    /// <remarks>
    /// The operations are filtered with the same <see cref="OpenApiOptions.ShouldInclude"/> the document is generated
    /// with, so an operation the document leaves out (for example one marked with <see cref="ExcludeFromMcpAttribute"/>
    /// in <see cref="OpenApiDocuments.Mcp"/>) is not verified against it. A type that an included operation also uses
    /// is still verified.
    /// </remarks>
    public static Task<IReadOnlyList<ContractMismatch>> VerifyAsync(IServiceProvider services, string documentName = OpenApiDocuments.Main, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.GetRequiredService<IOptionsMonitor<OpenApiOptions>>().Get(documentName);

        var descriptions = services.GetRequiredService<IApiDescriptionGroupCollectionProvider>()
            .ApiDescriptionGroups.Items
            .SelectMany(x => x.Items)
            .Where(options.ShouldInclude)
            .ToList();

        var inputs = descriptions
            .SelectMany(x => x.ParameterDescriptions)
            .Where(x => x.Source == BindingSource.Body && x.Type is not null)
            .Select(x => x.Type);

        var outputs = descriptions
            .SelectMany(x => x.SupportedResponseTypes)
            .Where(x => x.Type is not null && x.Type != typeof(void))
            .Select(x => x.Type);

        return VerifyAsync(services, inputs, outputs, documentName, cancellationToken);
    }

    /// <summary>
    /// Verifies some given input and output types, with everything they contain.
    /// </summary>
    /// <param name="services">The application services, with MVC, Newtonsoft and the OpenAPI documents registered.</param>
    /// <param name="inputs">The types that arrive in a body.</param>
    /// <param name="outputs">The types that leave in a response.</param>
    /// <param name="documentName">The document to verify.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The differences found; empty if the contract is faithful.</returns>
    public static async Task<IReadOnlyList<ContractMismatch>> VerifyAsync(IServiceProvider services, IEnumerable<Type> inputs, IEnumerable<Type> outputs, string documentName = OpenApiDocuments.Main, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(outputs);

        var settings = services.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value.SerializerSettings;
        var resolver = settings.ContractResolver ?? new DefaultContractResolver();
        var document = await services.GetRequiredKeyedService<IOpenApiDocumentProvider>(documentName).GetOpenApiDocumentAsync(cancellationToken).ConfigureAwait(false);
        var json = services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        var options = services.GetRequiredService<IOptionsMonitor<OpenApiOptions>>().Get(documentName);

        var walker = new Walker(settings, resolver, document, type => options.CreateSchemaReferenceId(json.GetTypeInfo(type)));

        foreach (var type in inputs.Distinct())
            walker.Visit(type, isInput: true);

        foreach (var type in outputs.Distinct())
            walker.Visit(type, isInput: false);

        return walker.Mismatches;
    }

    /// <summary>
    /// Walks a type and the ones it contains, once per type and direction.
    /// </summary>
    private sealed class Walker(JsonSerializerSettings settings, IContractResolver resolver, OpenApiDocument document, Func<Type, string> schemaId)
    {
        private readonly HashSet<(Type, bool)> visited = [];

        private readonly HashSet<Type> converted = [];

        public List<ContractMismatch> Mismatches { get; } = [];

        public void Visit(Type type, bool isInput)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;

            // A converted type is checked where it is used, in the schema of the property: it has no component.
            if (IsFramework(type) || this.HasConverter(type) || !this.visited.Add((type, isInput)))
                return;

            switch (resolver.ResolveContract(type))
            {
                case JsonArrayContract array when array.CollectionItemType is not null:
                    this.Visit(array.CollectionItemType, isInput);
                    break;
                case JsonDictionaryContract dictionary when dictionary.DictionaryValueType is not null:
                    this.Visit(dictionary.DictionaryValueType, isInput);
                    break;
                case JsonObjectContract contract when contract.ExtensionDataSetter is null && contract.ExtensionDataGetter is null:
                    this.VerifyObject(type, contract, isInput);
                    break;
            }
        }

        private void VerifyObject(Type type, JsonObjectContract contract, bool isInput)
        {
            var schema = this.Component(type);

            if (schema is null)
            {
                this.Add(type, string.Empty, ContractMismatchKind.MissingInSchema, "The document has no schema for the type.");
                return;
            }

            var properties = schema.Properties ?? new Dictionary<string, IOpenApiSchema>();
            var creator = contract.CreatorParameters.Select(x => x.PropertyName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var serialized = contract.Properties.Where(x => !x.Ignored && x.Readable).ToList();

            foreach (var property in serialized.Where(x => !properties.ContainsKey(x.PropertyName)))
                this.Add(type, property.PropertyName, ContractMismatchKind.MissingInSchema, "Newtonsoft writes it and the schema does not describe it.");

            foreach (var name in properties.Keys.Where(name => !serialized.Exists(x => x.PropertyName == name) && !creator.Contains(name)))
                this.Add(type, name, ContractMismatchKind.NotSerialized, "The schema describes it and Newtonsoft neither writes nor reads it.");

            if (isInput)
            {
                foreach (var (name, propertySchema) in properties)
                {
                    var json = contract.Properties.GetClosestMatchProperty(name);
                    var writable = creator.Contains(name) || (json is not null && !json.Ignored && json.Writable);

                    if (writable && propertySchema.ReadOnly)
                        this.Add(type, name, ContractMismatchKind.ReadOnlyButWritable, "Newtonsoft reads it from the body and the schema marks it read-only.");

                    if (!writable && !propertySchema.ReadOnly && serialized.Exists(x => x.PropertyName == name))
                        this.Add(type, name, ContractMismatchKind.WritableButIgnored, "The schema lets a client send it and Newtonsoft ignores it.");
                }
            }

            foreach (var property in contract.Properties.Where(x => !x.Ignored && x.PropertyType is not null))
            {
                var propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

                if (this.HasConverter(propertyType))
                    this.VerifyConverted(propertyType, properties.TryGetValue(property.PropertyName, out var found) ? found : null);
                else
                    this.Visit(propertyType, isInput);
            }
        }

        private void VerifyConverted(Type type, IOpenApiSchema schema)
        {
            if (IsFramework(type) || schema is null || !this.converted.Add(type))
                return;

            schema = this.Unwrap(schema);

            if (schema.Type is null || schema.Has(JsonSchemaType.Object) || schema.Properties?.Count > 0)
            {
                this.Add(type, string.Empty, ContractMismatchKind.ConverterNotDescribedAsValue, $"A JSON converter writes it as a single value and the schema describes it as '{schema.Type?.ToString() ?? "anything"}'.");
                return;
            }

            if (schema.Examples?.FirstOrDefault() is not JsonValue example || !example.TryGetValue<string>(out var text))
                return;

            try
            {
                JsonConvert.DeserializeObject(JsonConvert.ToString(text), type, settings);
            }
            catch (JsonException exception)
            {
                this.Add(type, string.Empty, ContractMismatchKind.InvalidExample, $"The example \"{text}\" cannot be read: {exception.Message}");
            }
        }

        private bool HasConverter(Type type) => resolver.ResolveContract(type).Converter is not null || settings.Converters.Any(x => x.CanConvert(type));

        private IOpenApiSchema Component(Type type)
        {
            var id = schemaId(type);

            return id is not null && document.Components?.Schemas?.TryGetValue(id, out var schema) == true ? schema : null;
        }

        /// <summary>
        /// The schema behind a reference, or the only branch of a <c>oneOf</c>/<c>anyOf</c>/<c>allOf</c> that is not
        /// <c>null</c>.
        /// </summary>
        private IOpenApiSchema Unwrap(IOpenApiSchema schema)
        {
            if (schema is OpenApiSchemaReference reference && reference.Reference?.Id is { } id && document.Components?.Schemas?.TryGetValue(id, out var target) == true)
                return this.Unwrap(target);

            var branches = (schema.OneOf ?? []).Concat(schema.AnyOf ?? []).Concat(schema.AllOf ?? []).Where(x => x.Type != JsonSchemaType.Null).ToList();

            return schema.Type is null && branches.Count == 1 ? this.Unwrap(branches[0]) : schema;
        }

        private void Add(Type type, string property, ContractMismatchKind kind, string detail) => this.Mismatches.Add(new ContractMismatch(type, property, kind, detail));

        /// <summary>
        /// Types that are not of the microservice: the simple ones and the ones of the framework.
        /// </summary>
        private static bool IsFramework(Type type) =>
            type.IsPrimitive
            || type.IsEnum
            || type == typeof(string)
            || type == typeof(decimal)
            || type == typeof(Guid)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(TimeSpan)
            || type == typeof(Uri)
            || type == typeof(object)
            || type == typeof(ProblemDetails)
            || (type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !type.IsGenericType)
            || type.Namespace?.StartsWith("Microsoft", StringComparison.Ordinal) == true
            || type.Namespace?.StartsWith("Newtonsoft", StringComparison.Ordinal) == true;
    }
}
