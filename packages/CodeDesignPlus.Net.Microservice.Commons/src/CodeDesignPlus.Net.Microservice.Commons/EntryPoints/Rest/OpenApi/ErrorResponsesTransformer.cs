using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Declares the errors every operation can answer, with the body the <c>ExceptionMiddleware</c> really writes.
/// </summary>
/// <remarks>
/// <para>
/// The controllers only declare their success, so a client could not know that a rejected request comes back as a
/// <c>400</c> with a <c>ProblemDetails</c> (RFC 9457). What the middleware adds to the standard fields goes inside
/// <c>extensions</c>, because Newtonsoft writes the dictionary as one more property: <c>invalid_params</c> on a
/// validation error, <c>layer</c> and <c>error_code</c> on a business error.
/// </para>
/// <para>
/// <c>400</c> and <c>500</c> go on every operation; <c>401</c> and <c>403</c> only on the ones that check the token.
/// A response the action already declares is kept.
/// </para>
/// </remarks>
public sealed class ErrorResponsesTransformer : IOpenApiOperationTransformer, IOpenApiDocumentTransformer
{
    /// <summary>
    /// The id of the schema of the error body.
    /// </summary>
    public const string SchemaId = "ProblemDetails";

    /// <summary>
    /// The media type of the error body.
    /// </summary>
    public const string MediaType = "application/problem+json";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        operation.Responses ??= [];

        Add(operation, context.Document, "400", "The request was rejected: a field is not valid (`extensions.invalid_params` lists each one with its reason) or a business rule does not allow it (`extensions.error_code` identifies the rule). `title` and `detail` come in the language of `Accept-Language`.", withBody: true);

        if (!SecurityOperationTransformer.IsAnonymous(context))
        {
            Add(operation, context.Document, "401", "There is no access token, or it is not valid or has expired. The response has no body.", withBody: false);
            Add(operation, context.Document, "403", "The user cannot do this operation, or the license of the property only allows reading.", withBody: true);
        }

        Add(operation, context.Document, "500", "Unexpected error. Report the value of `instance`: it is the trace id of the request.", withBody: true);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        document.Components ??= new OpenApiComponents();
        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        document.Components.Schemas.TryAdd(SchemaId, Schema());

        return Task.CompletedTask;
    }

    private static void Add(OpenApiOperation operation, OpenApiDocument document, string code, string description, bool withBody)
    {
        if (operation.Responses.ContainsKey(code))
            return;

        var response = new OpenApiResponse { Description = description };

        if (withBody)
            response.Content = new Dictionary<string, OpenApiMediaType>
            {
                [MediaType] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(SchemaId, document) }
            };

        operation.Responses[code] = response;
    }

    private static OpenApiSchema Schema() => new()
    {
        Type = JsonSchemaType.Object,
        Description = "An error in the format of RFC 9457 (Problem Details for HTTP APIs).",
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["type"] = Text("Address that identifies the kind of error."),
            ["title"] = Text("Short summary of the error, in the language of the request."),
            ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32", Description = "The HTTP status code." },
            ["detail"] = Text("What happened, in the language of the request."),
            ["instance"] = Text("The trace id of the request: give it when reporting the error."),
            ["extensions"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "What the error adds to the standard fields.",
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["error_code"] = Text("Code of the business rule that rejected the request."),
                    ["layer"] = Text("Layer of the microservice that rejected it: `Domain`, `Application` or `Infrastructure`."),
                    ["invalid_params"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Array,
                        Description = "The fields that are not valid.",
                        Items = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Properties = new Dictionary<string, IOpenApiSchema>
                            {
                                ["name"] = Text("The field, as it is written in the request."),
                                ["reason"] = Text("Why it is not valid, in the language of the request."),
                                ["code"] = Text("Code of the validation that failed.")
                            }
                        }
                    }
                }
            }
        },
        Examples = [JsonNode.Parse("""
            {
              "type": "https://api.codedesignplus.com/docs/validation-error",
              "title": "Validation error.",
              "status": 400,
              "detail": "One or more fields did not pass validation.",
              "instance": "00-cef59852b0ca42e951432b81011f9871-ceefce13850699e0-03",
              "extensions": {
                "invalid_params": [ { "name": "name", "reason": "Name is required.", "code": "9300" } ]
              }
            }
            """)]
    };

    private static OpenApiSchema Text(string description) => new() { Type = JsonSchemaType.String, Description = description };
}
