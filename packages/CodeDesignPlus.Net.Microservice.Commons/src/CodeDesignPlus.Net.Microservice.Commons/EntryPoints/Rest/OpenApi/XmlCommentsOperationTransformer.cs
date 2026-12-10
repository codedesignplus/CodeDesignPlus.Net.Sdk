using System.Reflection;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Takes the XML documentation of each action to its operation: <c>summary</c>, <c>remarks</c>, <c>param</c>,
/// <c>returns</c> and <c>response</c>, and the <c>summary</c> of the controller to its tag.
/// </summary>
/// <remarks>
/// <para>
/// What an attribute already says (<c>[EndpointSummary]</c>, <c>[EndpointDescription]</c>) is kept.
/// </para>
/// <para>
/// The summary is the title of the operation in Scalar and the name of the tool for an agent: it goes without the final
/// period. The <c>param</c> of an object bound from the query (<c>[FromQuery] Criteria criteria</c>) is not copied to
/// its first property: the object opens into several parameters, and each one has its own description.
/// </para>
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

        this.DescribeTag(operation, context, action);

        if (string.IsNullOrWhiteSpace(operation.Summary))
            operation.Summary = Title(XmlComments.Text(member.Element("summary")));

        if (string.IsNullOrWhiteSpace(operation.Description))
            operation.Description = XmlComments.Text(member.Element("remarks"));

        foreach (var element in member.Elements("param"))
        {
            var name = element.Attribute("name")?.Value;
            var text = XmlComments.Text(element);

            if (name is null || text is null)
                continue;

            var parameters = context.Description.ParameterDescriptions.Where(x => x.ParameterDescriptor?.Name == name).ToList();

            // An object bound from the query opens into several parameters: none of them is the one documented.
            if (parameters.Count > 1)
                continue;

            var parameter = parameters.FirstOrDefault();

            if (parameter?.Source == Microsoft.AspNetCore.Mvc.ModelBinding.BindingSource.Body && operation.RequestBody is OpenApiRequestBody body)
            {
                body.Description ??= text;
                continue;
            }

            foreach (var target in operation.Parameters?.OfType<OpenApiParameter>().Where(x => string.Equals(x.Name, parameter?.Name ?? name, StringComparison.OrdinalIgnoreCase)) ?? [])
                target.Description ??= text;
        }

        var returns = XmlComments.Text(member.Element("returns"));
        var success = operation.Responses?.Where(x => x.Key.StartsWith('2')).Select(x => x.Value).OfType<OpenApiResponse>().FirstOrDefault();

        if (returns is not null && success is not null && IsReasonPhrase(success.Description))
            success.Description = returns;

        foreach (var element in member.Elements("response"))
        {
            var code = element.Attribute("code")?.Value;
            var text = XmlComments.Text(element);

            if (code is not null && text is not null && operation.Responses?.TryGetValue(code, out var response) == true && response is OpenApiResponse concrete)
                concrete.Description = text;
        }

        return Task.CompletedTask;
    }
    /// <summary>
    /// The summary as a title: without the final period.
    /// </summary>
    /// <param name="summary">The summary of the action.</param>
    /// <returns>The title, or <see langword="null"/>.</returns>
    internal static string Title(string summary) =>
        summary is not null && summary.EndsWith('.') && !summary.EndsWith("..", StringComparison.Ordinal) ? summary[..^1] : summary;

    /// <summary>
    /// Whether the description of a response is only the reason phrase the generator writes (<c>OK</c>,
    /// <c>No Content</c>), which says nothing of what comes back.
    /// </summary>
    private static bool IsReasonPhrase(string description) =>
        string.IsNullOrWhiteSpace(description) || Enumerable.Range(200, 100).Any(code => string.Equals(description, Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(code), StringComparison.Ordinal));

    /// <summary>
    /// Gives the tag of the operation the <c>summary</c> of its controller.
    /// </summary>
    private void DescribeTag(OpenApiOperation operation, OpenApiOperationTransformerContext context, ControllerActionDescriptor action)
    {
        var name = operation.Tags?.FirstOrDefault()?.Name;
        var description = XmlComments.Text(comments.Find(action.ControllerTypeInfo.AsType())?.Element("summary"));

        if (name is null || description is null || context.Document is null)
            return;

        context.Document.Tags ??= new HashSet<OpenApiTag>();

        var tag = context.Document.Tags.FirstOrDefault(x => x.Name == name);

        if (tag is null)
            context.Document.Tags.Add(new OpenApiTag { Name = name, Description = description });
        else if (string.IsNullOrWhiteSpace(tag.Description))
            tag.Description = description;
    }
}
