using System.Text.Json.Serialization.Metadata;
using CodeDesignPlus.Net.Core.Abstractions.Options;
using CodeDesignPlus.Net.Core.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;

/// <summary>
/// Extensions to describe a REST microservice with OpenAPI (Microsoft.AspNetCore.OpenApi) and show it with Scalar.
/// </summary>
public static class OpenApiExtensions
{
    /// <summary>
    /// The path Scalar is served at.
    /// </summary>
    public const string ScalarPath = "/scalar";

    /// <summary>
    /// Registers the two OpenAPI documents of the microservice, <see cref="OpenApiDocuments.Main"/> and
    /// <see cref="OpenApiDocuments.Mcp"/>, described with the Newtonsoft contract the microservice serializes with.
    /// </summary>
    /// <typeparam name="TProgram">A type of the entry assembly (the Rest project), whose XML documentation describes the operations.</typeparam>
    /// <param name="services">The service container.</param>
    /// <param name="configuration">The configuration, with the <see cref="CoreOptions"/> section.</param>
    /// <returns>The service container.</returns>
    /// <remarks>
    /// The documents keep the shape the clients and the MCP gateway already read: the schema ids of Swashbuckle
    /// (<see cref="SchemaIdSelector"/>), the <c>operationId</c> <c>Controller_Action</c>, the amounts in cents marked,
    /// the FluentValidation rules, the <c>X-Tenant</c> header and the Bearer authentication. The entry project must
    /// generate its XML documentation (<c>GenerateDocumentationFile</c>).
    /// </remarks>
    /// <exception cref="CoreException">The <see cref="CoreOptions"/> section is missing.</exception>
    public static IServiceCollection AddCoreOpenApi<TProgram>(this IServiceCollection services, IConfiguration configuration) where TProgram : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(CoreOptions.Section);

        if (!section.Exists())
            throw new CoreException($"The section {CoreOptions.Section} is required.");

        var coreOptions = section.Get<CoreOptions>();

        services.TryAddSingleton<NewtonsoftContract>();
        services.TryAddSingleton<SchemaIdSelector>();
        services.TryAddSingleton(new XmlComments(typeof(TProgram).Assembly));
        services.TryAddEnumerable(ServiceDescriptor.Transient<IConfigureOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>, ConfigureJsonOptionsForNewtonsoft>());

        foreach (var name in new[] { OpenApiDocuments.Main, OpenApiDocuments.Mcp })
        {
            services.AddOpenApi(name, options => Configure(options, name, coreOptions));

            // The schema ids need the application services (the operations of the controllers), so they are set here
            // and not in the lambda of AddOpenApi.
            services.AddOptions<OpenApiOptions>(name).Configure<SchemaIdSelector, NewtonsoftContract>((options, selector, contract) =>
                options.CreateSchemaReferenceId = info => SchemaId(info, selector, contract));
        }

        return services;
    }

    /// <summary>
    /// Serves the OpenAPI documents at <c>/openapi/{name}.json</c> and Scalar at <see cref="ScalarPath"/>, with the Bearer
    /// authentication ready to use.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    /// <remarks>
    /// Both paths are anonymous: the ingress closes them to the outside (<c>/svc/{*}/openapi/{**}</c> and
    /// <c>/svc/{*}/scalar/{**}</c>), and inside the cluster the MCP gateway reads <c>ms-xxx-rest:5000/openapi/mcp.json</c>.
    /// </remarks>
    public static IEndpointRouteBuilder UseCoreOpenApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var options = app.ServiceProvider.GetRequiredService<IOptions<CoreOptions>>().Value;

        app.MapOpenApi().AllowAnonymous();

        app.MapScalarApiReference(ScalarPath, scalar => scalar
            .WithTitle(options.AppName)
            .AddDocument(OpenApiDocuments.Main, $"{options.AppName} {options.Version}", isDefault: true)
            .AddDocument(OpenApiDocuments.Mcp, $"{options.AppName} MCP")
            .AddPreferredSecuritySchemes(CoreDocumentTransformer.SecurityScheme)
            .AddHttpAuthentication(CoreDocumentTransformer.SecurityScheme, _ => { }))
            .AllowAnonymous();

        return app;
    }

    private static void Configure(OpenApiOptions options, string name, CoreOptions coreOptions)
    {
        // agentgateway does not load OpenAPI 3.1 (issue #119); the main document stays in 3.1, the default.
        if (name == OpenApiDocuments.Mcp)
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;

        options.ShouldInclude = description => OpenApiDocuments.Includes(name, description);

        options.AddOperationTransformer<OperationIdTransformer>();
        options.AddOperationTransformer<XmlCommentsOperationTransformer>();
        options.AddOperationTransformer<TenantHeaderOperationTransformer>();

        // In this order: the description of the type first, so the legend of an enum and the money sentences go after
        // it; Money before MinorUnits, so an amount of Money does not get the sentence twice.
        options.AddSchemaTransformer<XmlCommentsSchemaTransformer>();
        options.AddSchemaTransformer<NodaTimeSchemaTransformer>();
        options.AddSchemaTransformer<EnumSchemaTransformer>();
        options.AddSchemaTransformer<ContractSchemaTransformer>();
        options.AddSchemaTransformer<MoneySchemaTransformer>();
        options.AddSchemaTransformer<MinorUnitsSchemaTransformer>();
        options.AddSchemaTransformer<FluentValidationSchemaTransformer>();

        options.AddDocumentTransformer(new CoreDocumentTransformer(coreOptions));
        options.AddDocumentTransformer<MoneyResponseDocumentTransformer>();
    }

    /// <summary>
    /// The id of the schema of a type: the one of <see cref="SchemaIdSelector"/>, or none for the types written inline
    /// (the base types and the values a Newtonsoft converter writes, such as NodaTime).
    /// </summary>
    private static string SchemaId(JsonTypeInfo info, SchemaIdSelector selector, NewtonsoftContract contract)
    {
        var type = Nullable.GetUnderlyingType(info.Type) ?? info.Type;

        if (contract.IsConverted(type) || NodaTimeSchemaTransformer.Describes(type))
            return null;

        return OpenApiOptions.CreateDefaultSchemaReferenceId(info) is null ? null : selector.Select(type);
    }
}
