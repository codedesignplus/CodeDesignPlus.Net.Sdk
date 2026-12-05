using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// The JSON contract the microservice really uses: the Newtonsoft settings of MVC.
/// </summary>
/// <remarks>
/// The REST microservices serialize with Newtonsoft (<c>AddNewtonsoftJson</c>), and Microsoft.AspNetCore.OpenApi
/// describes the types with System.Text.Json. Without this, the document would describe a contract nobody sends: it
/// ignored <c>[Newtonsoft.Json.JsonIgnore]</c> and <c>[JsonProperty]</c>, obeyed System.Text.Json attributes that have
/// no effect on the wire, and described NodaTime values as objects.
/// </remarks>
/// <param name="options">The Newtonsoft options of MVC.</param>
public sealed class NewtonsoftContract(IOptions<MvcNewtonsoftJsonOptions> options)
{
    private readonly ConcurrentDictionary<Type, bool> converted = new();

    /// <summary>
    /// The Newtonsoft settings of MVC.
    /// </summary>
    public JsonSerializerSettings Settings { get; } = options.Value.SerializerSettings;

    /// <summary>
    /// The contract resolver of MVC, or the default one.
    /// </summary>
    public IContractResolver Resolver { get; } = options.Value.SerializerSettings.ContractResolver ?? new DefaultContractResolver();

    /// <summary>
    /// Whether a Newtonsoft converter writes the type, so it travels as a single value (NodaTime, for example).
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> if a converter of the settings or of the type writes it.</returns>
    /// <remarks>
    /// The types of the base library are left out: System.Text.Json already describes them as Newtonsoft writes them,
    /// and a converter such as <c>IsoDateTimeConverter</c> would otherwise hide their format.
    /// </remarks>
    public bool IsConverted(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return this.converted.GetOrAdd(type, x =>
        {
            if (x.IsPrimitive || x.IsGenericTypeDefinition || x.ContainsGenericParameters || Nullable.GetUnderlyingType(x) is not null)
                return false;

            if (x.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
                return false;

            return this.Settings.Converters.Any(c => c.CanConvert(x)) || this.Resolver.ResolveContract(x).Converter is not null;
        });
    }

    /// <summary>
    /// Changes the System.Text.Json contract of an object type to the Newtonsoft one: the same properties, with the
    /// same names.
    /// </summary>
    /// <param name="info">The System.Text.Json metadata of the type.</param>
    internal void Apply(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object || IsFramework(info.Type))
            return;

        if (this.Resolver.ResolveContract(info.Type) is not JsonObjectContract contract)
            return;

        var existing = info.Properties.ToList();

        info.Properties.Clear();

        foreach (var property in contract.Properties)
        {
            if (property.Ignored || (!property.Readable && !property.Writable))
                continue;

            // A property with [System.Text.Json...JsonIgnore] stays in the list without accessors: it is rebuilt from
            // the Newtonsoft contract, which is the one that decides.
            var json = existing.Find(x => x.AttributeProvider is MemberInfo member && member.Name == property.UnderlyingName && (x.Get is not null || x.Set is not null))
                ?? Create(info, property);

            json.Name = property.PropertyName;

            if (property.Required is Required.Always or Required.AllowNull)
                json.IsRequired = true;

            info.Properties.Add(json);
        }
    }

    /// <summary>
    /// A property Newtonsoft writes and System.Text.Json does not see: one with <c>[System.Text.Json...JsonIgnore]</c>
    /// or a non public member with <c>[JsonProperty]</c>.
    /// </summary>
    private static JsonPropertyInfo Create(JsonTypeInfo info, Newtonsoft.Json.Serialization.JsonProperty property)
    {
        var json = info.CreateJsonPropertyInfo(property.PropertyType, property.PropertyName);
        var provider = property.ValueProvider;

        json.AttributeProvider = property.DeclaringType?
            .GetMember(property.UnderlyingName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault();


        if (property.Readable && provider is not null)
            json.Get = provider.GetValue;

        if (property.Writable && provider is not null)
            json.Set = provider.SetValue;

        return json;
    }

    private static bool IsFramework(Type type) =>
        type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true
        || type.Namespace?.StartsWith("Microsoft", StringComparison.Ordinal) == true;
}

/// <summary>
/// Makes the System.Text.Json options of ASP.NET Core, which Microsoft.AspNetCore.OpenApi describes the types with,
/// follow the Newtonsoft contract of MVC.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>The properties and their names are the Newtonsoft ones (<see cref="NewtonsoftContract.Apply"/>).</description></item>
/// <item><description>A type a Newtonsoft converter writes goes through that converter, so it is described as a single value.</description></item>
/// <item><description>Numbers are only numbers: the web default also reads them from strings, and the document described every <c>long</c> as <c>integer | string</c>.</description></item>
/// </list>
/// The same options serialize what the microservice writes without MVC (<c>WriteAsJsonAsync</c>, minimal endpoints):
/// with this, that JSON also follows the Newtonsoft contract.
/// </remarks>
/// <param name="contract">The Newtonsoft contract of the microservice.</param>
internal sealed class ConfigureJsonOptionsForNewtonsoft(NewtonsoftContract contract) : IConfigureOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>
{
    /// <summary>
    /// Applies the Newtonsoft contract to the options.
    /// </summary>
    /// <param name="options">The System.Text.Json options of ASP.NET Core.</param>
    public void Configure(Microsoft.AspNetCore.Http.Json.JsonOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var serializer = options.SerializerOptions;

        serializer.NumberHandling = JsonNumberHandling.Strict;
        serializer.Converters.Add(new NewtonsoftConverterBridge(contract));
        serializer.TypeInfoResolver = (serializer.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(contract.Apply);
    }
}

/// <summary>
/// Sends through Newtonsoft the types a Newtonsoft converter writes.
/// </summary>
/// <param name="contract">The Newtonsoft contract of the microservice.</param>
internal sealed class NewtonsoftConverterBridge(NewtonsoftContract contract) : JsonConverterFactory
{
    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert) => contract.IsConverted(typeToConvert);

    /// <inheritdoc />
    public override System.Text.Json.Serialization.JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (System.Text.Json.Serialization.JsonConverter)Activator.CreateInstance(typeof(Bridge<>).MakeGenericType(typeToConvert), contract.Settings);

    private sealed class Bridge<T>(JsonSerializerSettings settings) : System.Text.Json.Serialization.JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);

            return (T)JsonConvert.DeserializeObject(document.RootElement.GetRawText(), typeToConvert, settings);
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            ArgumentNullException.ThrowIfNull(writer);

            writer.WriteRawValue(JsonConvert.SerializeObject(value, settings));
        }
    }
}
