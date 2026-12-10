using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Gives every type the schema id it always had, and tells apart, always the same way, the names two types share.
/// </summary>
/// <remarks>
/// <para>
/// The id of a schema is the short name of its type, and a generic one has its arguments in front
/// (<c>CityDtoPagination</c> for <c>Pagination&lt;CityDto&gt;</c>): the ids Swashbuckle gave, which the clients and
/// the MCP gateway already know. Microsoft.AspNetCore.OpenApi would name them differently (<c>PaginationOfCityDto</c>).
/// </para>
/// <para>
/// Two types of different namespaces with the same name (<c>LicenseDto</c> of <c>License</c> and of <c>Order</c> in
/// ms-licenses, the two <c>File</c> of ms-filestorage) would share an id. Before giving the first id, the types of every
/// operation are walked (bodies, responses and what they contain): a short name more than one type carries is ambiguous,
/// and <b>all</b> those types get the segment of the namespace that tells them apart (<c>LicenseLicenseDto</c> and
/// <c>OrderLicenseDto</c>). It does not depend on the order the schemas are generated in.
/// </para>
/// </remarks>
/// <param name="services">The application services, to read the operations of the controllers.</param>
public sealed class SchemaIdSelector(IServiceProvider services)
{
    /// <summary>
    /// Namespace segments that tell nothing apart: they are skipped when looking for the prefix.
    /// </summary>
    private static readonly HashSet<string> GenericSegments = new(StringComparer.Ordinal)
    {
        "DataTransferObjects", "Dtos", "Dto", "Models", "Model", "ValueObjects", "Abstractions", "Domain", "Application",
        "Rest", "Contracts", "Entities", "Inputs"
    };

    private readonly Lazy<HashSet<string>> ambiguous = new(() => FindAmbiguousNames(services));

    private readonly ConcurrentDictionary<Type, string> ids = new();

    private readonly ConcurrentDictionary<string, Type> owners = new(StringComparer.Ordinal);

    /// <summary>
    /// The schema id of a type; always the same for the same type.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The schema id.</returns>
    public string Select(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return this.ids.GetOrAdd(type, this.Assign);
    }

    private string Assign(Type type)
    {
        var id = this.Default(type);

        if (this.ambiguous.Value.Contains(ShortName(type)))
            id = Prefix(type) + id;

        // Safety net: a type the walk did not reach (one a transformer adds, for example) that collides with another.
        // The full name is used so the generation does not break.
        if (this.owners.GetOrAdd(id, type) == type)
            return id;

        var full = (type.FullName ?? type.Name).Replace('.', '_').Replace('+', '_').Replace('`', '_');

        this.owners.TryAdd(full, type);

        return full;
    }

    /// <summary>
    /// The short name, and in a generic type the arguments in front.
    /// </summary>
    private string Default(Type type)
    {
        if (!type.IsConstructedGenericType)
            return type.Name;

        var arguments = string.Join("And", type.GetGenericArguments().Select(this.Select));

        return arguments + ShortName(type);
    }

    private static string ShortName(Type type) => type.IsGenericType ? type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)] : type.Name;

    private static string Prefix(Type type)
    {
        var segments = (type.Namespace ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);

        return segments.Reverse().FirstOrDefault(x => !GenericSegments.Contains(x)) ?? string.Empty;
    }

    /// <summary>
    /// The short names two or more of the types the operations use share.
    /// </summary>
    private static HashSet<string> FindAmbiguousNames(IServiceProvider services)
    {
        var provider = services.GetService<IApiDescriptionGroupCollectionProvider>();

        if (provider is null)
            return [];

        var roots = provider.ApiDescriptionGroups.Items
            .SelectMany(x => x.Items)
            .SelectMany(x => x.ParameterDescriptions.Where(p => p.Source == BindingSource.Body || p.Source == BindingSource.Query).Select(p => p.Type)
                .Concat(x.SupportedResponseTypes.Select(r => r.Type)))
            .Where(x => x is not null);

        var seen = new HashSet<Type>();
        var pending = new Stack<Type>(roots);

        while (pending.Count > 0)
        {
            var next = pending.Pop();
            var type = next is null ? null : Nullable.GetUnderlyingType(next) ?? next;

            if (type is null || !seen.Add(type))
                continue;

            if (type.IsArray)
                pending.Push(type.GetElementType());

            foreach (var argument in type.IsGenericType ? type.GetGenericArguments() : [])
                pending.Push(argument);

            if (IsFramework(type))
                continue;

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                pending.Push(property.PropertyType);
        }

        return seen
            .Where(x => !IsFramework(x) && !x.IsGenericParameter)
            .GroupBy(ShortName, StringComparer.Ordinal)
            .Where(x => x.Select(t => t.IsGenericType ? t.GetGenericTypeDefinition() : t).Distinct().Count() > 1)
            .Select(x => x.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsFramework(Type type) =>
        type.IsPrimitive
        || type.Namespace is null
        || type.Namespace.StartsWith("System", StringComparison.Ordinal)
        || type.Namespace.StartsWith("Microsoft", StringComparison.Ordinal)
        || type.Namespace.StartsWith("Newtonsoft", StringComparison.Ordinal)
        || type.Namespace.StartsWith("NodaTime", StringComparison.Ordinal);
}
