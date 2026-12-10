using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// The XML documentation of the assemblies of the microservice, read at run time.
/// </summary>
/// <remarks>
/// <para>
/// The summaries of the actions are the descriptions the MCP gateway gives the agents for each tool, so the document
/// has to carry them. Microsoft.AspNetCore.OpenApi reads XML comments with a source generator that intercepts the
/// <c>AddOpenApi</c> calls of the project it compiles, and in the microservices that call is inside the SDK
/// (<c>AddCoreOpenApi</c>): the comments are read here instead, from <c>{assembly}.xml</c> next to the binaries, as
/// Swashbuckle did.
/// </para>
/// <para>
/// Each type is looked up in the documentation of its own assembly: the actions in the Rest project, the DTOs in the
/// Application project. Reading only the entry assembly left every DTO without its descriptions. An assembly is read
/// the first time one of its types is asked for.
/// </para>
/// <para>
/// Without the file the document is generated anyway, without the descriptions.
/// </para>
/// </remarks>
public sealed partial class XmlComments
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Assembly, Dictionary<string, XElement>> assemblies = new();

    /// <summary>
    /// Reads the documentation of the entry assembly; the others are read when one of their types is asked for.
    /// </summary>
    /// <param name="assembly">The entry assembly; its documentation is <c>{name}.xml</c> in the folder of the application.</param>
    public XmlComments(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        this.Members(assembly);
    }

    private Dictionary<string, XElement> Members(Assembly assembly) => this.assemblies.GetOrAdd(assembly, static assembly =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"{assembly.GetName().Name}.xml");

        return File.Exists(path)
            ? XDocument.Load(path).Descendants("member")
                .Where(x => x.Attribute("name") is not null)
                .GroupBy(x => x.Attribute("name").Value, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal)
            : new Dictionary<string, XElement>(StringComparer.Ordinal);
    });

    /// <summary>
    /// The documentation of a method, or <see langword="null"/> if it has none.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns>The <c>member</c> element of the method.</returns>
    public XElement Find(MethodInfo method)
    {
        ArgumentNullException.ThrowIfNull(method);

        return method.DeclaringType is null ? null : this.Members(method.DeclaringType.Assembly).GetValueOrDefault(MethodId(method));
    }

    /// <summary>
    /// The documentation of a type, or <see langword="null"/> if it has none.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The <c>member</c> element of the type.</returns>
    public XElement Find(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return this.Members(type.Assembly).GetValueOrDefault($"T:{TypeName(type)}");
    }

    /// <summary>
    /// The documentation of a property or a field, or <see langword="null"/> if it has none.
    /// </summary>
    /// <param name="member">The property or the field.</param>
    /// <returns>The <c>member</c> element.</returns>
    public XElement Find(MemberInfo member)
    {
        ArgumentNullException.ThrowIfNull(member);

        var prefix = member.MemberType switch
        {
            MemberTypes.Property => "P",
            MemberTypes.Field => "F",
            _ => null
        };

        return prefix is null || member.DeclaringType is null ? null : this.Members(member.DeclaringType.Assembly).GetValueOrDefault($"{prefix}:{TypeName(member.DeclaringType)}.{member.Name}");
    }

    /// <summary>
    /// The text of an element of the documentation, ready to show: references by their short name, code between
    /// backticks, paragraphs separated by a blank line and the indentation of the source removed. An <c>example</c>
    /// inside the element is left out: it is the example of the schema (<see cref="Example"/>).
    /// </summary>
    /// <param name="element">The element, such as <c>summary</c> or <c>remarks</c>.</param>
    /// <returns>The text, or <see langword="null"/> if the element is missing or empty.</returns>
    public static string Text(XElement element)
    {
        if (element is null)
            return null;

        var text = new StringBuilder();

        Write(element, text);

        var lines = text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(x => x.Trim());
        var result = MultipleBlankLines().Replace(string.Join("\n", lines), "\n\n").Trim();

        // Lines broken only by the formatting of the source code join back into one.
        result = SoftBreak().Replace(result, " ");

        return result.Length == 0 ? null : result;
    }

    /// <summary>
    /// The <c>example</c> of a member: its own element, or the one inside its <c>summary</c>.
    /// </summary>
    /// <remarks>
    /// The property of a positional record is documented with a <c>param</c> of the record, and the compiler copies that
    /// <c>param</c> whole into the <c>summary</c> of the property: an <c>example</c> written inside the <c>param</c> ends
    /// inside the <c>summary</c>.
    /// </remarks>
    /// <param name="member">The <c>member</c> element of a property or a field.</param>
    /// <returns>The text of the example, or <see langword="null"/> if it has none.</returns>
    public static string Example(XElement member)
    {
        var example = member?.Element("example") ?? member?.Element("summary")?.Element("example");
        var text = example?.Value.Trim();

        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static void Write(XElement element, StringBuilder text)
    {
        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XText value:
                    text.Append(value.Value);
                    break;
                case XElement { Name.LocalName: "see" or "seealso" } reference:
                    text.Append(reference.Attribute("langword")?.Value ?? ShortName(reference.Attribute("cref")?.Value) ?? reference.Value);
                    break;
                case XElement { Name.LocalName: "paramref" or "typeparamref" } reference:
                    text.Append(reference.Attribute("name")?.Value);
                    break;
                case XElement { Name.LocalName: "example" }:
                    // The example is a value of the schema, not part of the text (see Example).
                    break;
                case XElement { Name.LocalName: "c" } code:
                    text.Append('`').Append(code.Value).Append('`');
                    break;
                case XElement { Name.LocalName: "para" or "code" or "list" } block:
                    text.Append("\n\n");
                    Write(block, text);
                    text.Append("\n\n");
                    break;
                case XElement { Name.LocalName: "item" } item:
                    text.Append("\n\n- ");
                    Write(item, text);
                    break;
                case XElement other:
                    Write(other, text);
                    break;
            }
        }
    }

    private static string ShortName(string cref)
    {
        if (string.IsNullOrEmpty(cref))
            return null;

        var name = cref.Contains(':', StringComparison.Ordinal) ? cref[(cref.IndexOf(':', StringComparison.Ordinal) + 1)..] : cref;

        name = name.Split('(')[0];

        return name[(name.LastIndexOf('.') + 1)..];
    }

    private static string MethodId(MethodInfo method)
    {
        var parameters = method.GetParameters();
        var id = $"M:{TypeName(method.DeclaringType)}.{method.Name}";

        if (method.IsGenericMethod)
            id += $"``{method.GetGenericArguments().Length}";

        return parameters.Length == 0 ? id : $"{id}({string.Join(",", parameters.Select(x => ParameterTypeName(x.ParameterType)))})";
    }

    private static string TypeName(Type type)
    {
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
            type = type.GetGenericTypeDefinition();

        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    private static string ParameterTypeName(Type type)
    {
        if (type.IsGenericParameter)
            return (type.DeclaringMethod is null ? "`" : "``") + type.GenericParameterPosition;

        if (type.IsByRef)
            return ParameterTypeName(type.GetElementType()) + "@";

        if (type.IsArray)
            return ParameterTypeName(type.GetElementType()) + "[]";

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition().FullName ?? type.Name;
            var name = definition[..definition.IndexOf('`', StringComparison.Ordinal)].Replace('+', '.');

            return $"{name}{{{string.Join(",", type.GetGenericArguments().Select(ParameterTypeName))}}}";
        }

        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultipleBlankLines();

    [GeneratedRegex(@"(?<=\S)\n(?=\S)")]
    private static partial Regex SoftBreak();
}
