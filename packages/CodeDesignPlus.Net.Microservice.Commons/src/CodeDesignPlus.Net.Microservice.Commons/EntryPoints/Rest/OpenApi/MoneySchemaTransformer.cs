using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Says in which unit each money type carries its amount.
/// </summary>
/// <remarks>
/// <c>Money</c>, the one the responses carry, has the amount in the minor unit of the currency (cents);
/// <c>MoneyInput</c>, the one the requests carry, in the major unit with decimals. Both are serialized as an object
/// with <c>amount</c> and <c>currency</c>, and the schema alone does not say which is which.
/// </remarks>
public sealed class MoneySchemaTransformer : IOpenApiSchemaTransformer
{
    /// <summary>
    /// The full name of the type the responses carry.
    /// </summary>
    public const string MoneyType = "CodeDesignPlus.Net.ValueObjects.Financial.Money";

    /// <summary>
    /// The full name of the type the requests carry.
    /// </summary>
    public const string MoneyInputType = "CodeDesignPlus.Net.ValueObjects.Financial.MoneyInput";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        var description = context.JsonTypeInfo.Type.FullName switch
        {
            MoneyType => MinorUnitsSchemaTransformer.Description,
            MoneyInputType => "Amount in the major unit of the currency, with decimals: 125000.50 is 125,000.50 COP.",
            _ => null
        };

        if (description is null || schema.Properties is null)
            return Task.CompletedTask;

        if (Find(schema, "amount") is OpenApiSchema amount)
            amount.Description = description;

        if (Find(schema, "currency") is OpenApiSchema currency)
            currency.Description = "ISO 4217 currency code, such as COP.";

        return Task.CompletedTask;
    }

    private static IOpenApiSchema Find(OpenApiSchema schema, string name) =>
        schema.Properties.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}
