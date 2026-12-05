using System.Reflection;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Takes the XML documentation of each action to its operation: <c>summary</c>, <c>remarks</c>, <c>param</c> and
/// <c>response</c>.
/// </summary>
/// <remarks>
/// What an attribute already says (<c>[EndpointSummary]</c>, <c>[EndpointDescription]</c>) is kept.
/// </remarks>
/// <param name="comments">The documentation of the microservice.</param>
public sealed class XmlCommentsOperationTransformer(XmlComments comments) : IOpenApiOperationTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action)
            return Task.CompletedTask;

        var member = comments.Find(action.MethodInfo);

        if (member is null)
            return Task.CompletedTask;

        if (string.IsNullOrWhiteSpace(operation.Summary))
            operation.Summary = XmlComments.Text(member.Element("summary"));

        if (string.IsNullOrWhiteSpace(operation.Description))
            operation.Description = XmlComments.Text(member.Element("remarks"));

        foreach (var element in member.Elements("param"))
        {
            var name = element.Attribute("name")?.Value;
            var text = XmlComments.Text(element);

            if (name is null || text is null)
                continue;

            var parameter = context.Description.ParameterDescriptions.FirstOrDefault(x => x.ParameterDescriptor?.Name == name);

            if (parameter?.Source == Microsoft.AspNetCore.Mvc.ModelBinding.BindingSource.Body && operation.RequestBody is OpenApiRequestBody body)
            {
                body.Description ??= text;
                continue;
            }

            foreach (var target in operation.Parameters?.OfType<OpenApiParameter>().Where(x => string.Equals(x.Name, parameter?.Name ?? name, StringComparison.OrdinalIgnoreCase)) ?? [])
                target.Description ??= text;
        }

        foreach (var element in member.Elements("response"))
        {
            var code = element.Attribute("code")?.Value;
            var text = XmlComments.Text(element);

            if (code is not null && text is not null && operation.Responses?.TryGetValue(code, out var response) == true && response is OpenApiResponse concrete)
                concrete.Description = text;
        }

        return Task.CompletedTask;
    }
}
