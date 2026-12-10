using System.Text.Json.Nodes;
using CodeDesignPlus.Net.Core.Abstractions.Attributes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Newtonsoft.Json.Serialization;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Marks every <see cref="long"/> property as an amount of money in the minor unit of the currency (cents).
/// </summary>
/// <remarks>
/// <para>
/// The convention of the microservices: a <see cref="long"/> on the wire is money in cents, and anything else that is a
/// <see cref="long"/> (a size in bytes, a counter, a consecutive) carries <see cref="NotMoneyAttribute"/>. Without the
/// mark a client, or an MCP agent, read <c>totalDue: 706167868</c> as pesos.
/// </para>
/// <para>
/// The property gets the extension <c>x-money-unit: minor</c> and a sentence in its description.
/// </para>
/// </remarks>
/// <param name="contract">The Newtonsoft contract of the microservice.</param>
public sealed class MinorUnitsSchemaTransformer(NewtonsoftContract contract) : IOpenApiSchemaTransformer
{
    /// <summary>
    /// The extension that marks an amount in the minor unit.
    /// </summary>
    public const string Extension = "x-money-unit";

    /// <summary>
    /// The sentence the description of each amount gets.
    /// </summary>
    public const string Description = "Amount in the minor unit of the currency (cents): 12500050 is 125,000.50 COP.";

    /// <summary>
    /// SDK types with a <see cref="long"/> that is not money and that cannot carry <see cref="NotMoneyAttribute"/>.
    /// </summary>
    private static readonly Dictionary<string, string[]> SdkNotMoney = new(StringComparer.Ordinal)
    {
        ["CodeDesignPlus.Net.File.Storage.Abstractions.Models.File"] = ["Size"]
    };

    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        if (schema.Properties is null || schema.Properties.Count == 0)
            return Task.CompletedTask;

        var type = context.JsonTypeInfo.Type;

        if (contract.Resolver.ResolveContract(type) is not JsonObjectContract objectContract)
            return Task.CompletedTask;

        var sdkNotMoney = SdkNotMoney.GetValueOrDefault(type.FullName ?? string.Empty) ?? [];

        foreach (var (name, property) in schema.Properties)
        {
            var member = objectContract.Properties.GetClosestMatchProperty(name);

            if (member is null || (Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType) != typeof(long))
                continue;

            if (IsNotMoney(member) || sdkNotMoney.Contains(member.UnderlyingName, StringComparer.OrdinalIgnoreCase))
                continue;

            if (property is OpenApiSchema inline)
                Mark(inline);
        }

        return Task.CompletedTask;
    }

    private static bool IsNotMoney(Newtonsoft.Json.Serialization.JsonProperty member) =>
        member.AttributeProvider?.GetAttributes(typeof(NotMoneyAttribute), true).Count > 0;

    private static void Mark(OpenApiSchema property)
    {
        property.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        property.Extensions[Extension] = new JsonNodeExtension(JsonValue.Create("minor"));

        // Money.amount already says it (MoneySchemaTransformer): it is not repeated.
        if (property.Description?.Contains("minor unit", StringComparison.OrdinalIgnoreCase) == true)
            return;

        property.Description = OpenApiSchemaHelpers.Append(property.Description, Description);
    }
}
