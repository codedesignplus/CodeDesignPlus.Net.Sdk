using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Puts <c>application/json</c> first among the media types of a request body, and keeps
/// <c>application/json-patch+json</c> only on the <c>PATCH</c> operations.
/// </summary>
/// <remarks>
/// The body takes the media types of the input formatters, and Newtonsoft lists <c>application/json-patch+json</c>
/// first: Scalar picked it for the examples, and a client that copied the request sent a JSON Patch content type with
/// a plain JSON body.
/// </remarks>
public sealed class RequestBodyMediaTypeTransformer : IOpenApiOperationTransformer
{
    /// <summary>
    /// The media type a client sends.
    /// </summary>
    public const string Json = "application/json";

    /// <summary>
    /// The media type of a JSON Patch document (RFC 6902).
    /// </summary>
    public const string JsonPatch = "application/json-patch+json";

    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var content = operation.RequestBody?.Content;

        if (content is null || !content.ContainsKey(Json))
            return Task.CompletedTask;

        var isPatch = HttpMethods.IsPatch(context.Description.HttpMethod ?? string.Empty);
        var ordered = content.OrderBy(x => x.Key == Json ? 0 : 1).Where(x => isPatch || x.Key != JsonPatch).ToList();

        content.Clear();

        foreach (var (key, value) in ordered)
            content.Add(key, value);

        return Task.CompletedTask;
    }
}
