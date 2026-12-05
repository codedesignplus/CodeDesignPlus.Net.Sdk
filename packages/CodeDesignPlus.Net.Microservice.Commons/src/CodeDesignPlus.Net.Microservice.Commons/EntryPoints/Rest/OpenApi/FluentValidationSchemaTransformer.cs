using System.Collections.Concurrent;
using System.Globalization;
using FluentValidation;
using FluentValidation.Validators;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Newtonsoft.Json.Serialization;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Carries the FluentValidation rules to the schema: required, lengths, ranges, patterns and formats.
/// </summary>
/// <remarks>
/// <para>
/// The rules live in the validators and the document did not show them: no input of the microservices had
/// <c>required</c> or <c>maxLength</c>, and a caller found out with the 400.
/// </para>
/// <para>
/// The validators belong to the commands, not to the bodies: of 683 validators, 636 validate a command and 3 a body.
/// So the validator of a schema is the one of its own type if it has one (controllers that receive the command as the
/// body), and otherwise the one of the command named like the body without its suffix (<c>CreateLevelDto</c> to
/// <c>CreateLevelCommand</c>, <c>IssueDocumentRequest</c> to <c>IssueDocumentCommand</c>), which is how the
/// <c>MapsterConfig</c> of each microservice names them. Properties are matched by name.
/// </para>
/// <para>
/// Only unconditional rules are carried: a rule with <c>When</c> or <c>Unless</c> does not make the field required,
/// because it depends on other values. Child validators (<c>SetValidator</c>, <c>RuleForEach</c>) are not followed: the
/// schema of the child type gets its own rules if it has a validator. A rule only changes the schema of a property that
/// is written inline (text, numbers, dates, lists); the schema of an object or an enum is a component shared by every
/// property that uses it, so there the rule only makes the property required.
/// </para>
/// <para>
/// An exclusive bound is written as JSON Schema 2020-12 does (<c>exclusiveMinimum: 0</c>). The MCP document is OpenAPI
/// 3.0 (see <see cref="OpenApiDocuments.Mcp"/>), where it would be <c>minimum: 0</c> with <c>exclusiveMinimum: true</c>;
/// the MCP gateway copies the schema as is into the <c>inputSchema</c> of the tool and the clients validate it as JSON
/// Schema 2020-12, where a boolean <c>exclusiveMinimum</c> is invalid: Claude Code dropped the 36 tools that had one. So
/// in that document no exclusive bound is written: for an integer the bound becomes the exact inclusive one
/// (<c>&gt; 0</c> is <c>minimum: 1</c>), and for a decimal the inclusive bound stays and the strict condition goes in the
/// description. It is done here, where the bound is born, because Microsoft.OpenApi writes <c>exclusiveMinimum: false</c>
/// in 3.0 once a bound was exclusive, even after removing it.
/// </para>
/// </remarks>
/// <param name="services">The application services, where the validators are registered.</param>
/// <param name="contract">The Newtonsoft contract of the microservice.</param>
public sealed class FluentValidationSchemaTransformer(IServiceProvider services, NewtonsoftContract contract) : IOpenApiSchemaTransformer
{
    /// <summary>
    /// The suffixes the microservices name the body of a command with: <c>CreateLevelDto</c>, <c>IssueDocumentRequest</c>,
    /// <c>ChangeMeetingModalityBody</c>, <c>RateConfigurationInput</c>.
    /// </summary>
    private static readonly string[] BodySuffixes = ["Dto", "Request", "Body", "Input"];

    private static readonly ConcurrentDictionary<string, Type[]> TypesByName = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<Type, IValidatorDescriptor> descriptors = new();

    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        if (schema.Properties is null || schema.Properties.Count == 0)
            return Task.CompletedTask;

        var type = context.JsonTypeInfo.Type;
        var descriptor = this.descriptors.GetOrAdd(type, this.FindDescriptor);

        if (descriptor is null)
            return Task.CompletedTask;

        var objectContract = contract.Resolver.ResolveContract(type) as JsonObjectContract;

        foreach (var member in descriptor.GetMembersWithValidators())
        {
            var (name, property) = schema.Properties.FirstOrDefault(x => string.Equals(x.Key, member.Key, StringComparison.OrdinalIgnoreCase));

            if (property is null)
                continue;

            var inline = OpenApiSchemaHelpers.IsInline(objectContract?.Properties.GetClosestMatchProperty(name)?.PropertyType, contract) ? property as OpenApiSchema : null;

            foreach (var (validator, options) in member)
            {
                if (options.HasCondition || options.HasAsyncCondition)
                    continue;

                Apply(schema, name, inline, validator, context.DocumentName == OpenApiDocuments.Mcp);
            }
        }

        return Task.CompletedTask;
    }

    private static void Apply(OpenApiSchema schema, string name, OpenApiSchema property, IPropertyValidator validator, bool mcp)
    {
        switch (validator)
        {
            case INotNullValidator:
                Require(schema, name, property);
                break;
            case INotEmptyValidator:
                Require(schema, name, property);

                if (property.Has(JsonSchemaType.String))
                    property.MinLength = Math.Max(property.MinLength ?? 0, 1);
                else if (property.Has(JsonSchemaType.Array))
                    property.MinItems = Math.Max(property.MinItems ?? 0, 1);

                break;
            case ILengthValidator length when property.Has(JsonSchemaType.String):
                if (length.Min > 0)
                    property.MinLength = length.Min;

                if (length.Max > 0)
                    property.MaxLength = length.Max;

                break;
            case IRegularExpressionValidator regex when property.Has(JsonSchemaType.String):
                property.Pattern = regex.Expression;
                break;
            case IEmailValidator when property.Has(JsonSchemaType.String):
                property.Format = "email";
                break;
            case IBetweenValidator between when IsNumber(property):
                var exclusive = validator.Name.StartsWith("Exclusive", StringComparison.Ordinal);

                if (TryToDecimal(between.From, out var from))
                    SetMinimum(property, from, exclusive, mcp);

                if (TryToDecimal(between.To, out var to))
                    SetMaximum(property, to, exclusive, mcp);

                break;
            case IComparisonValidator comparison when IsNumber(property) && comparison.MemberToCompare is null && TryToDecimal(comparison.ValueToCompare, out var value):
                switch (comparison.Comparison)
                {
                    case Comparison.GreaterThan:
                        SetMinimum(property, value, true, mcp);
                        break;
                    case Comparison.GreaterThanOrEqual:
                        SetMinimum(property, value, false, mcp);
                        break;
                    case Comparison.LessThan:
                        SetMaximum(property, value, true, mcp);
                        break;
                    case Comparison.LessThanOrEqual:
                        SetMaximum(property, value, false, mcp);
                        break;
                }

                break;
        }
    }

    private static void Require(OpenApiSchema schema, string name, OpenApiSchema property)
    {
        schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
        schema.Required.Add(name);

        if (property?.Type is { } type)
            property.Type = type & ~JsonSchemaType.Null;
    }

    private static void SetMinimum(OpenApiSchema property, decimal value, bool exclusive, bool mcp)
    {
        if (!exclusive)
            property.Minimum = Format(value);
        else if (!mcp)
            property.ExclusiveMinimum = Format(value);
        else if (property.Has(JsonSchemaType.Integer))
            property.Minimum = Format(value + 1);
        else
        {
            property.Minimum = Format(value);
            property.Description = OpenApiSchemaHelpers.Append(property.Description, $"Must be greater than {Format(value)}.");
        }
    }

    private static void SetMaximum(OpenApiSchema property, decimal value, bool exclusive, bool mcp)
    {
        if (!exclusive)
            property.Maximum = Format(value);
        else if (!mcp)
            property.ExclusiveMaximum = Format(value);
        else if (property.Has(JsonSchemaType.Integer))
            property.Maximum = Format(value - 1);
        else
        {
            property.Maximum = Format(value);
            property.Description = OpenApiSchemaHelpers.Append(property.Description, $"Must be less than {Format(value)}.");
        }
    }

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The validator of the type itself, or the one of the command named like the body.
    /// </summary>
    private IValidatorDescriptor FindDescriptor(Type type)
    {
        using var scope = services.CreateScope();

        var own = Resolve(scope.ServiceProvider, type);

        if (own is not null)
            return own;

        var suffix = BodySuffixes.FirstOrDefault(x => type.Name.Length > x.Length && type.Name.EndsWith(x, StringComparison.Ordinal));

        if (suffix is null)
            return null;

        var commandName = string.Concat(type.Name.AsSpan(0, type.Name.Length - suffix.Length), "Command");

        return FindTypes(commandName)
            .Select(command => Resolve(scope.ServiceProvider, command))
            .FirstOrDefault(x => x is not null);
    }

    private static IValidatorDescriptor Resolve(IServiceProvider provider, Type type)
    {
        if (type.IsGenericTypeDefinition || type.ContainsGenericParameters)
            return null;

        var validator = provider.GetService(typeof(IValidator<>).MakeGenericType(type)) as IValidator;

        return validator?.CreateDescriptor();
    }

    private static Type[] FindTypes(string name) => TypesByName.GetOrAdd(name, key => AppDomain.CurrentDomain
        .GetAssemblies()
        .Where(x => !x.IsDynamic)
        .SelectMany(GetTypes)
        .Where(x => x.Name == key && !x.IsAbstract)
        .ToArray());

    private static IEnumerable<Type> GetTypes(System.Reflection.Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (System.Reflection.ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(x => x is not null);
        }
    }

    private static bool IsNumber(OpenApiSchema property) => property.Has(JsonSchemaType.Integer) || property.Has(JsonSchemaType.Number);

    private static bool TryToDecimal(object value, out decimal result)
    {
        result = 0;

        if (value is null || value is string || value is bool || value is char)
            return false;

        try
        {
            result = Convert.ToDecimal(value, CultureInfo.InvariantCulture);

            return true;
        }
        catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException)
        {
            return false;
        }
    }
}
