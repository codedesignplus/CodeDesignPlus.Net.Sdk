using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.OpenApi;
using CodeDesignPlus.Net.Microservice.Commons.FluentValidation;
using CodeDesignPlus.Net.ValueObjects.Financial;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.TestHost;
using Microsoft.OpenApi;
using NodaTime;
using NodaTime.Serialization.JsonNet;

namespace CodeDesignPlus.Net.Microservice.Commons.Test.EntryPoints.Rest.OpenApi;

/// <summary>
/// The OpenAPI documents <c>AddCoreOpenApi</c> builds describe the contract Newtonsoft serializes.
/// </summary>
/// <remarks>
/// The control test (<see cref="Verify_WithoutTheSdkSetup_DetectsEveryDefect"/>) is what gives value to the rest: with
/// Microsoft.AspNetCore.OpenApi without the SDK setup, the verifier has to find every defect of the default generator.
/// If one day it stops finding them, the green of the others proves nothing.
/// </remarks>
public class OpenApiContractTest
{
    private static readonly Type[] Inputs = [typeof(CreateSampleDto)];

    private static readonly Type[] Outputs = [typeof(SampleDto)];

    private static readonly Dictionary<string, string> Settings = new()
    {
        ["Core:Id"] = Guid.NewGuid().ToString(),
        ["Core:Business"] = "CodeDesignPlus",
        ["Core:AppName"] = "ms-sample",
        ["Core:TypeEntryPoint"] = "rest",
        ["Core:Version"] = "v1",
        ["Core:Description"] = "Sample contract",
        ["Core:Contact:Name"] = "CodeDesignPlus",
        ["Core:Contact:Email"] = "contact@codedesignplus.com"
    };

    [Fact]
    public async Task Verify_WithTheSdkSetup_FindsNoMismatch()
    {
        var services = Build(withSdk: true);

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services, Inputs, Outputs);

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    [Fact]
    public async Task Verify_TheMcpDocument_FindsNoMismatch()
    {
        var services = Build(withSdk: true);

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services, Inputs, Outputs, OpenApiDocuments.Mcp);

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    [Fact]
    public async Task Verify_WithoutTheSdkSetup_DetectsEveryDefect()
    {
        var services = Build(withSdk: false);

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services, Inputs, Outputs);

        // A computed property: Newtonsoft ignores it in the body and the schema lets a client send it.
        Assert.Contains(mismatches, x => x.Type == typeof(SampleSpot) && x.Property == "label" && x.Kind == ContractMismatchKind.WritableButIgnored);

        // NodaTime described as an object.
        Assert.Contains(mismatches, x => x.Type == typeof(LocalDate) && x.Kind == ContractMismatchKind.ConverterNotDescribedAsValue);

        // [Newtonsoft.Json.JsonIgnore] the schema does not see.
        Assert.Contains(mismatches, x => x.Type == typeof(CreateSampleDto) && x.Property == "platformIssuer" && x.Kind == ContractMismatchKind.NotSerialized);
        Assert.Contains(mismatches, x => x.Type == typeof(SampleSpot) && x.Property == "isAssigned" && x.Kind == ContractMismatchKind.NotSerialized);

        // [System.Text.Json...JsonIgnore] hiding what Newtonsoft does write.
        Assert.Contains(mismatches, x => x.Type == typeof(SampleDto) && x.Property == "key" && x.Kind == ContractMismatchKind.MissingInSchema);
    }

    [Fact]
    public async Task Verify_ScanningTheControllers_ReachesTheBodyTypes()
    {
        var services = Build(withSdk: false);

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services);

        Assert.Contains(mismatches, x => x.Type == typeof(SampleSpot) && x.Kind == ContractMismatchKind.WritableButIgnored);
    }

    /// <summary>
    /// A controller marked with <see cref="ExcludeFromMcpAttribute"/> is not in the MCP document, so its types are not
    /// verified against it (pendings/785: ms-assistant reported MissingInSchema for every type of its controllers).
    /// </summary>
    [Fact]
    public async Task Verify_ScanningTheMcpDocument_SkipsTheControllerExcludedFromMcp()
    {
        var services = Build(withSdk: true, typeof(ExcludedFromMcpController));

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services, OpenApiDocuments.Mcp);

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    /// <summary>
    /// An action marked with <see cref="ExcludeFromMcpAttribute"/> is skipped in the MCP document, and a type an included
    /// action also uses is still verified: a real difference in it is still found.
    /// </summary>
    [Fact]
    public async Task Verify_ScanningTheMcpDocument_SkipsTheExcludedActionAndKeepsTheSharedTypes()
    {
        var services = Create(withSdk: true, [typeof(PartlyExcludedFromMcpController)], null, collection =>
            collection.Configure<OpenApiOptions>(OpenApiDocuments.Mcp, options => options.AddSchemaTransformer((schema, context, _) =>
            {
                // A defect in the MCP document: the schema loses a property Newtonsoft writes.
                if (context.JsonTypeInfo.Type == typeof(McpSharedDto))
                    schema.Properties?.Remove("note");

                return Task.CompletedTask;
            }))).Services;

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services, OpenApiDocuments.Mcp);

        Assert.DoesNotContain(mismatches, x => x.Type == typeof(ExcludedActionBodyDto));
        var mismatch = Assert.Single(mismatches);
        Assert.Equal(typeof(McpSharedDto), mismatch.Type);
        Assert.Equal("note", mismatch.Property);
        Assert.Equal(ContractMismatchKind.MissingInSchema, mismatch.Kind);
    }

    /// <summary>
    /// The main document has every operation, so the ones excluded from MCP are still verified against it.
    /// </summary>
    [Fact]
    public async Task Verify_ScanningTheMainDocument_KeepsTheOperationsExcludedFromMcp()
    {
        var services = Create(withSdk: true, [typeof(ExcludedFromMcpController)], null, collection =>
            collection.Configure<OpenApiOptions>(OpenApiDocuments.Main, options => options.AddSchemaTransformer((schema, context, _) =>
            {
                if (context.JsonTypeInfo.Type == typeof(ExcludedControllerBodyDto))
                    schema.Properties?.Remove("text");

                return Task.CompletedTask;
            }))).Services;

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services, OpenApiDocuments.Main);

        Assert.Contains(mismatches, x => x.Type == typeof(ExcludedControllerBodyDto) && x.Property == "text" && x.Kind == ContractMismatchKind.MissingInSchema);
    }

    [Fact]
    public async Task GetDocument_NodaTimeTypes_AreInlineStrings()
    {
        var document = await Document();
        var properties = document.Components.Schemas[nameof(CreateSampleDto)].Properties;

        AssertString(properties["startDate"], "date", "2026-11-25");
        AssertString(properties["endDate"], "date", "2026-11-25");
        AssertString(properties["at"], "date-time", "2026-11-25T15:00:00Z");
        AssertString(properties["opensAt"], null, "10:00:00");
        AssertString(properties["length"], null, "1:30:00");

        Assert.True(properties["endDate"].Has(JsonSchemaType.Null));
        Assert.False(properties["startDate"].Has(JsonSchemaType.Null));

        // No component for NodaTime nor for what it has inside.
        Assert.DoesNotContain(document.Components.Schemas.Keys, x => x is "LocalDate" or "Instant" or "CalendarSystem" or "Era");
    }

    [Fact]
    public async Task GetDocument_ValueObjectFilledByTheConstructor_IsWritable()
    {
        var spot = (await Document()).Components.Schemas[nameof(SampleSpot)].Properties;

        Assert.False(spot["id"].ReadOnly);
        Assert.False(spot["number"].ReadOnly);

        // Computed and without a constructor parameter: read-only.
        Assert.True(spot["label"].ReadOnly);

        Assert.False(spot.ContainsKey("isAssigned"));
    }

    [Fact]
    public async Task GetDocument_JsonIgnoreOfEachEngine_FollowsNewtonsoft()
    {
        var schemas = (await Document()).Components.Schemas;

        Assert.False(schemas[nameof(CreateSampleDto)].Properties.ContainsKey("platformIssuer"));
        Assert.True(schemas[nameof(SampleDto)].Properties.ContainsKey("key"));
    }

    [Fact]
    public async Task GetDocument_Long_IsOnlyAnInteger()
    {
        var total = (await Document()).Components.Schemas[nameof(SampleSummaryDto)].Properties["totalDue"];

        Assert.Equal(JsonSchemaType.Integer, total.Type);
        Assert.Null(total.Pattern);
    }

    [Fact]
    public async Task GetDocument_Enum_KeepsIntegersAndNamesThem()
    {
        var status = (await Document()).Components.Schemas[nameof(SampleStatus)];

        Assert.Equal(JsonSchemaType.Integer, status.Type);
        Assert.Equal([0L, 1L, 5L], status.Enum.Select(x => x.GetValue<long>()));

        var names = Assert.IsType<JsonNodeExtension>(status.Extensions[EnumSchemaTransformer.VarNamesExtension]);

        Assert.Equal(["Draft", "Active", "Cancelled"], names.Node.AsArray().Select(x => x.GetValue<string>()));
        Assert.Contains("5 = Cancelled", status.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetDocument_Money_SaysTheUnitOfEachAmount()
    {
        var schemas = (await Document()).Components.Schemas;

        Assert.Contains("major unit", schemas[nameof(MoneyInput)].Properties["amount"].Description, StringComparison.Ordinal);
        Assert.Contains("minor unit", schemas[nameof(Money)].Properties["amount"].Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetDocument_TenantHeader_OnlyOnOperationsThatNeedAUser()
    {
        var paths = (await Document()).Paths;

        var create = paths["/api/Sample"].Operations[HttpMethod.Post];
        var header = Assert.Single(create.Parameters!, x => x.Name == TenantHeaderOperationTransformer.HeaderName);

        Assert.Equal(ParameterLocation.Header, header.In);
        Assert.Equal("uuid", header.Schema.Format);

        var anonymous = paths["/api/Sample/public"].Operations[HttpMethod.Get];

        Assert.DoesNotContain(anonymous.Parameters ?? [], x => x.Name == TenantHeaderOperationTransformer.HeaderName);
    }

    [Fact]
    public async Task GetDocument_CommandValidator_ReachesTheDtoSchema()
    {
        var schema = (await Document()).Components.Schemas[nameof(CreateSampleDto)];
        var properties = schema.Properties;

        Assert.Contains("id", schema.Required!);
        Assert.Contains("code", schema.Required!);

        // A rule with When depends on another value: not required.
        Assert.DoesNotContain("notes", schema.Required);

        Assert.Equal(1, properties["code"].MinLength);
        Assert.Equal(32, properties["code"].MaxLength);
        Assert.Equal("^[A-Z0-9-]+$", properties["code"].Pattern);
        Assert.False(properties["code"].Has(JsonSchemaType.Null));
        Assert.Equal("email", properties["email"].Format);
        Assert.Equal("1", properties["seats"].Minimum);
        Assert.Equal("500", properties["seats"].Maximum);

        // JSON Schema 2020-12: the exclusive bound is a number.
        Assert.Equal("0", properties["rate"].ExclusiveMinimum);
        Assert.Null(properties["rate"].Minimum);

        // A rule of the command on something the body does not have does not invent a property.
        Assert.False(properties.ContainsKey("internal"));
    }

    [Fact]
    public async Task GetDocument_BodyThatIsTheCommand_UsesItsOwnValidator()
    {
        var schema = (await Document()).Components.Schemas[nameof(RenameSampleCommand)];

        Assert.Contains("name", schema.Required!);
        Assert.Equal(3, schema.Properties["name"].MinLength);
        Assert.Equal(64, schema.Properties["name"].MaxLength);
        Assert.DoesNotContain("id", schema.Required ?? new HashSet<string>());
    }

    [Fact]
    public async Task GetDocument_TwoTypesWithTheSameName_GetDistinctIds()
    {
        var schemas = (await Document(OpenApiDocuments.Main, typeof(DuplicateNamesController))).Components.Schemas;

        var licenses = schemas.Where(x => x.Key.EndsWith("LicenseDto", StringComparison.Ordinal)).ToList();

        // Both get a prefix: neither keeps the short name, so the result does not depend on the order the schemas are
        // generated in.
        Assert.Equal(2, licenses.Count);
        Assert.DoesNotContain(licenses, x => x.Key == "LicenseDto");
        Assert.True(schemas["LicenseLicenseDto"].Properties.ContainsKey("name"));
        Assert.True(schemas["OrderLicenseDto"].Properties.ContainsKey("seats"));

        // The usual ids do not change, the generic ones included.
        Assert.True(schemas.ContainsKey(nameof(SampleDto)));
        Assert.True(schemas.ContainsKey("SampleDtoPagination"));
    }

    [Theory]
    [InlineData("/openapi/v1.json", 200)]
    [InlineData("/openapi/mcp.json", 200)]
    [InlineData("/scalar/", 200)]
    [InlineData("/swagger/v1/swagger.json", 404)]
    [InlineData("/swagger/index.html", 404)]
    public async Task UseCoreOpenApi_ServesTheDocumentsAndScalar(string path, int expected)
    {
        await using var app = await Start(withSdk: true);

        var response = await app.GetTestClient().GetAsync(path);

        Assert.Equal(expected, (int)response.StatusCode);
    }

    [Fact]
    public async Task UseCoreOpenApi_DocumentVersions_MainIs31AndMcpIs30()
    {
        Assert.StartsWith("3.1", (await Json(OpenApiDocuments.Main))["openapi"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("3.0", (await Json(OpenApiDocuments.Mcp))["openapi"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetDocument_OperationIds_AreControllerAndActionAndUnique()
    {
        var document = await Document();
        var operations = document.Paths.SelectMany(x => x.Value.Operations.Values).ToList();

        Assert.All(operations, x => Assert.False(string.IsNullOrWhiteSpace(x.OperationId)));
        Assert.Equal(operations.Count, operations.Select(x => x.OperationId).Distinct().Count());
        Assert.Equal("Sample_Create", document.Paths["/api/Sample"].Operations[HttpMethod.Post].OperationId);
        Assert.Equal("Sample_GetSummary", document.Paths["/api/Sample/summary"].Operations[HttpMethod.Get].OperationId);
    }

    [Fact]
    public async Task GetDocument_McpDocument_HasEveryOperationButTheExcluded()
    {
        var normal = await Document();
        var mcp = await Document(OpenApiDocuments.Mcp);

        Assert.True(normal.Paths.ContainsKey("/api/Sample/internal"));
        Assert.False(mcp.Paths.ContainsKey("/api/Sample/internal"));

        // Everything else, as in the main document.
        Assert.Equal(normal.Paths.Keys.Where(x => x != "/api/Sample/internal").OrderBy(x => x), mcp.Paths.Keys.OrderBy(x => x));

        Assert.Equal("/", Assert.Single(mcp.Servers!).Url);
        Assert.Empty(normal.Servers ?? []);
        Assert.Equal("Sample_GetSummary", mcp.Paths["/api/Sample/summary"].Operations[HttpMethod.Get].OperationId);
        Assert.Equal("ms-sample MCP", mcp.Info.Title);
    }

    [Fact]
    public async Task GetDocument_Security_IsBearerJwt()
    {
        var document = await Document();
        var scheme = document.Components.SecuritySchemes[CoreDocumentTransformer.SecurityScheme];

        Assert.Equal(SecuritySchemeType.Http, scheme.Type);
        Assert.Equal("bearer", scheme.Scheme);
        Assert.Equal("JWT", scheme.BearerFormat);

        // In the main document the token goes on each operation that checks it, so the anonymous ones show no lock.
        Assert.Empty(document.Security ?? []);
        Assert.Single(document.Paths["/api/Sample"].Operations[HttpMethod.Post].Security!);
        Assert.Empty(document.Paths["/api/Sample/public"].Operations[HttpMethod.Get].Security ?? []);

        // The MCP gateway forwards the token to every tool: one requirement for the whole document.
        Assert.Single((await Document(OpenApiDocuments.Mcp)).Security!);
    }

    [Fact]
    public async Task GetDocument_OAuth_IsAnAlternativeToTheBearer()
    {
        var document = await Build(withSdk: true, [], OAuthSettings).GetRequiredKeyedService<IOpenApiDocumentProvider>(OpenApiDocuments.Main).GetOpenApiDocumentAsync();
        var scheme = document.Components.SecuritySchemes[CoreDocumentTransformer.OAuthScheme];
        var flow = scheme.Flows.AuthorizationCode;

        Assert.Equal(SecuritySchemeType.OAuth2, scheme.Type);
        Assert.Equal("https://login.example.com/authorize", flow.AuthorizationUrl.ToString());
        Assert.Equal("https://login.example.com/token", flow.TokenUrl.ToString());
        Assert.Equal("Access the API", flow.Scopes["api://sample/access_as_user"]);

        var security = document.Paths["/api/Sample"].Operations[HttpMethod.Post].Security!;

        Assert.Equal(2, security.Count);
        Assert.Contains(security, x => x.Values.Any(scopes => scopes.Contains("api://sample/access_as_user")));

        // The MCP document does not offer the sign-in.
        var mcp = await Build(withSdk: true, [], OAuthSettings).GetRequiredKeyedService<IOpenApiDocumentProvider>(OpenApiDocuments.Mcp).GetOpenApiDocumentAsync();

        Assert.False(mcp.Components.SecuritySchemes.ContainsKey(CoreDocumentTransformer.OAuthScheme));
    }

    [Fact]
    public void AddCoreOpenApi_OAuthWithoutClientId_Throws()
    {
        var settings = OAuthSettings.Where(x => x.Key != "ApiReference:OAuth:ClientId").ToDictionary();

        Assert.Throws<CodeDesignPlus.Net.Core.Exceptions.CoreException>(() => Build(withSdk: true, [], settings));
    }

    [Fact]
    public async Task GetDocument_ErrorResponses_CarryTheProblemDetails()
    {
        var document = await Document();
        var create = document.Paths["/api/Sample"].Operations[HttpMethod.Post];
        var anonymous = document.Paths["/api/Sample/public"].Operations[HttpMethod.Get];

        Assert.Equal(["204", "400", "401", "403", "500"], create.Responses.Keys.Order());
        Assert.Equal(["200", "400", "500"], anonymous.Responses.Keys.Order());

        var body = Assert.IsType<OpenApiSchemaReference>(create.Responses["400"].Content[ErrorResponsesTransformer.MediaType].Schema);

        Assert.Equal(ErrorResponsesTransformer.SchemaId, body.Reference.Id);
        Assert.Null(create.Responses["401"].Content);

        // What the ExceptionMiddleware adds goes inside extensions, as Newtonsoft writes it.
        var extensions = document.Components.Schemas[ErrorResponsesTransformer.SchemaId].Properties["extensions"].Properties;

        Assert.Contains("invalid_params", extensions.Keys);
        Assert.Contains("error_code", extensions.Keys);
    }

    [Fact]
    public async Task GetDocument_RequestBody_OffersPlainJsonFirst()
    {
        var create = (await Document()).Paths["/api/Sample"].Operations[HttpMethod.Post];

        Assert.Equal(RequestBodyMediaTypeTransformer.Json, create.RequestBody!.Content!.Keys.First());
        Assert.DoesNotContain(RequestBodyMediaTypeTransformer.JsonPatch, create.RequestBody.Content.Keys);
    }

    [Fact]
    public async Task GetDocument_Criteria_ExplainsEachParameter()
    {
        var search = (await Document()).Paths["/api/Sample/search"].Operations[HttpMethod.Get];
        var parameters = search.Parameters!.ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

        Assert.Contains("|and|", parameters["filters"].Description, StringComparison.Ordinal);
        Assert.Equal("name~=ced|and|isActive=true", parameters["filters"].Example!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(parameters["orderBy"].Description));
        Assert.Equal(10, parameters["limit"].Example!.GetValue<int>());

        // The param of the action does not land on the first property of the criteria.
        Assert.DoesNotContain(parameters.Values, x => x.Description == "Filters, order and paging.");

        // The returns describes the success.
        Assert.Equal("A page of samples.", search.Responses["200"].Description);
    }

    [Fact]
    public async Task GetDocument_XmlComments_ReachTheTagsAndTheExamples()
    {
        var document = await Document();

        Assert.Contains(document.Tags!, x => x.Name == "Sample" && x.Description == "The samples of the contract.");

        var code = document.Components.Schemas[nameof(CreateSampleDto)].Properties["code"];

        Assert.Equal("The short code of the sample.", code.Description);
        Assert.Equal("CC", Assert.Single(code.Examples!).GetValue<string>());
    }

    [Fact]
    public async Task GetDocument_MinorUnits_ConventionAndExceptions()
    {
        var schemas = (await Document()).Components.Schemas;
        var summary = schemas[nameof(SampleSummaryDto)].Properties;
        var amount = schemas[nameof(SampleAmountDto)].Properties;

        // Every long is money in cents (rule 74), the nullable one too.
        AssertMinor(summary["totalDue"]);
        AssertMinor(summary["accruedInterest"]);

        // int: a counter. [NotMoney]: out even if it is a long.
        Assert.False(HasMinor(summary["units"]));
        Assert.False(HasMinor(summary["sizeInBytes"]));

        // Without currency it is money too; the [NotMoney] one is not.
        AssertMinor(amount["amount"]);
        Assert.False(HasMinor(amount["consecutive"]));

        // The size of the File of ValueObjects is not money either.
        Assert.False(HasMinor(schemas["File"].Properties["size"]));

        // The total of the pagination of the SDK carries [NotMoney].
        Assert.False(HasMinor(schemas["SampleDtoPagination"].Properties["totalCount"]));

        // Money already had its description: it gets the mark and does not repeat the text.
        var money = schemas[nameof(Money)].Properties["amount"];

        Assert.True(HasMinor(money));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(money.Description, "minor unit"));
    }

    [Fact]
    public async Task GetDocument_ResponseWithMoney_SaysItInTheDescription()
    {
        var paths = (await Document(OpenApiDocuments.Mcp)).Paths;
        var notice = MoneyResponseDocumentTransformer.Notice;

        // The MCP gateway only gives the agent the description and the input: the unit goes in the description.
        Assert.Contains(notice, paths["/api/Sample/summary"].Operations[HttpMethod.Get].Description, StringComparison.Ordinal);

        // Through a reference and a generic: SampleDto carries Money.
        Assert.Contains(notice, paths["/api/Sample/page"].Operations[HttpMethod.Get].Description, StringComparison.Ordinal);

        // With a summary the gateway uses the summary and not the description: in the MCP document the notice goes
        // there too, once.
        var summary = paths["/api/Sample/summary"].Operations[HttpMethod.Get].Summary;

        Assert.StartsWith("Returns the portfolio summary.", summary, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(summary, System.Text.RegularExpressions.Regex.Escape(notice)));

        // Without a summary none is invented.
        Assert.True(string.IsNullOrEmpty(paths["/api/Sample/page"].Operations[HttpMethod.Get].Summary));

        // Without amounts in the response, or without a response: nothing.
        Assert.DoesNotContain(notice, paths["/api/Sample/spot"].Operations[HttpMethod.Get].Description ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(notice, paths["/api/Sample"].Operations[HttpMethod.Post].Description ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// En el documento principal, el que Scalar muestra a los clientes, el aviso de dinero va en la descripción y el
    /// título queda intacto: antes se leía «Gets a lease Money amounts in the response are…».
    /// </summary>
    [Fact]
    public async Task GetDocument_ResponseWithMoney_LeavesTheTitleAloneInTheMainDocument()
    {
        var operation = (await Document()).Paths["/api/Sample/summary"].Operations[HttpMethod.Get];

        Assert.Equal("Returns the portfolio summary.", operation.Summary);
        Assert.Contains(MoneyResponseDocumentTransformer.Notice, operation.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// En un record posicional el compilador copia el <c>param</c> al <c>summary</c> de la propiedad, con el
    /// <c>example</c> adentro: sale como ejemplo del esquema y la descripción queda limpia.
    /// </summary>
    [Fact]
    public async Task GetDocument_PositionalRecord_TakesTheExampleOutOfTheParam()
    {
        var properties = (await Document(OpenApiDocuments.Main, typeof(LeaseController))).Components.Schemas[nameof(RegisterLeaseDto)].Properties;

        Assert.Equal("The identifier of the lease.", properties["id"].Description);
        Assert.Equal("3fa85f64-5717-4562-b3fc-2c963f66afa6", Assert.Single(properties["id"].Examples!).GetValue<string>());

        // Without a space before the example, and with the example on its own line.
        Assert.Equal("The name of the tenant.", properties["tenant"].Description);
        Assert.Equal("Ana Pérez", Assert.Single(properties["tenant"].Examples!).GetValue<string>());
        Assert.Equal("How many months the lease lasts.", properties["months"].Description);
        Assert.Equal(12, Assert.Single(properties["months"].Examples!).GetValue<int>());

        // Without an example: the description alone.
        Assert.Equal("Free notes, without an example.", properties["notes"].Description);
        Assert.True(properties["notes"].Examples is null || properties["notes"].Examples.Count == 0);
    }

    /// <summary>
    /// Una fecha de NodaTime conserva lo que dice su propiedad; el texto y el ejemplo genéricos solo llenan lo que
    /// falta.
    /// </summary>
    [Fact]
    public async Task GetDocument_NodaTime_KeepsWhatThePropertyDocuments()
    {
        var schemas = (await Document(OpenApiDocuments.Main, typeof(LeaseController))).Components.Schemas;
        var register = schemas[nameof(RegisterLeaseDto)].Properties;
        var lease = schemas[nameof(LeaseDto)].Properties;

        // Summary and example of the property (inside the param of the record, or its own elements).
        Assert.Equal("When the lease starts.", register["startsAt"].Description);
        AssertString(register["startsAt"], "date-time", "2027-01-01T05:00:00Z");
        Assert.Equal("The day the lease was signed.", register["signedOn"].Description);
        AssertString(register["signedOn"], "date", "2026-12-20");
        Assert.Equal("When the lease ends.", lease["endsAt"].Description);
        AssertString(lease["endsAt"], "date-time", "2027-12-31T05:00:00Z");

        // Only a summary: the generic example.
        Assert.Equal("The last day of the lease.", lease["lastDay"].Description);
        AssertString(lease["lastDay"], "date", "2026-11-25");

        // Nothing documented: the generic text and example.
        var at = schemas[nameof(CreateSampleDto)].Properties["at"];

        Assert.Equal("An instant in UTC, ISO 8601.", at.Description);
        AssertString(at, "date-time", "2026-11-25T15:00:00Z");
    }

    /// <summary>
    /// Una propiedad que es un <c>$ref</c> (enum, value object, <c>Item&lt;T&gt;</c>) lleva su descripción y su ejemplo
    /// al lado de la referencia en OpenAPI 3.1, sin tocar el componente que comparten las demás.
    /// </summary>
    [Fact]
    public async Task GetDocument_ReferencedProperty_CarriesItsDescriptionNextToTheRef()
    {
        var json = await Json(OpenApiDocuments.Main, typeof(LeaseController));
        var schemas = json["components"]!["schemas"]!;
        var properties = schemas[nameof(LeaseDto)]!["properties"]!;

        var kind = properties["kind"]!;

        Assert.Equal("#/components/schemas/LeaseKind", kind["$ref"]!.GetValue<string>());
        Assert.Equal("What the unit is leased for.", kind["description"]!.GetValue<string>());
        Assert.Equal(2, kind["examples"]![0]!.GetValue<int>());

        var spot = properties["spot"]!;

        Assert.Equal("#/components/schemas/SampleSpot", spot["$ref"]!.GetValue<string>());
        Assert.Equal("The parking spot that comes with the lease.", spot["description"]!.GetValue<string>());

        Assert.Equal("The unit leased.", properties["unit"]!["description"]!.GetValue<string>());
        Assert.Equal("The monthly rent.", schemas[nameof(RegisterLeaseDto)]!["properties"]!["rent"]!["description"]!.GetValue<string>());

        // The nullable one is an inline oneOf: the description and the example go on it.
        var previous = properties["previousKind"]!;

        Assert.NotNull(previous["oneOf"]);
        Assert.Equal("What the unit was leased for before, if it was.", previous["description"]!.GetValue<string>());
        Assert.Equal(1, previous["examples"]![0]!.GetValue<int>());

        // The components keep the description of their type.
        Assert.StartsWith("The kind of a lease.", schemas["LeaseKind"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("Como `Unit` de parking", schemas[nameof(SampleSpot)]!["description"]!.GetValue<string>(), StringComparison.Ordinal);

        Assert.DoesNotContain(PropertyDocumentationDocumentTransformer.Extension, json.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// OpenAPI 3.0 ignora lo que va al lado de un <c>$ref</c>: en el documento MCP la referencia va dentro de un
    /// <c>allOf</c> que lleva la descripción y el ejemplo.
    /// </summary>
    [Fact]
    public async Task GetDocument_ReferencedPropertyInTheMcpDocument_GoesInsideAnAllOf()
    {
        var json = await Json(OpenApiDocuments.Mcp, typeof(LeaseController));
        var properties = json["components"]!["schemas"]![nameof(RegisterLeaseDto)]!["properties"]!;

        var kind = properties["kind"]!;

        Assert.Null(kind["$ref"]);
        Assert.Equal("#/components/schemas/LeaseKind", Assert.Single(kind["allOf"]!.AsArray())!["$ref"]!.GetValue<string>());
        Assert.Equal("What the unit is leased for.", kind["description"]!.GetValue<string>());
        Assert.Equal(2, kind["example"]!.GetValue<int>());

        var rent = properties["rent"]!;

        Assert.Equal("#/components/schemas/MoneyInput", Assert.Single(rent["allOf"]!.AsArray())!["$ref"]!.GetValue<string>());
        Assert.Equal("The monthly rent.", rent["description"]!.GetValue<string>());

        var previous = properties["previousKind"]!;

        Assert.Equal("What the unit was leased for before, if it was.", previous["description"]!.GetValue<string>());
        Assert.Equal(1, previous["example"]!.GetValue<int>());

        Assert.DoesNotContain(PropertyDocumentationDocumentTransformer.Extension, json.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Una propiedad que es un <c>$ref</c> y que Newtonsoft no lee del body (como <c>AccountingLine.Rule</c>) sale de solo
    /// lectura en los dos documentos: la referencia va dentro de un <c>allOf</c> con <c>readOnly</c>, sin marcar el
    /// componente que comparten las propiedades escribibles. La anulable lleva la marca en su <c>oneOf</c>.
    /// </summary>
    [Theory]
    [InlineData(OpenApiDocuments.Main)]
    [InlineData(OpenApiDocuments.Mcp)]
    public async Task GetDocument_ReadOnlyReferencedProperty_IsMarkedOnTheProperty(string name)
    {
        var json = await Json(name, typeof(LeaseController));
        var schemas = json["components"]!["schemas"]!;
        var properties = schemas[nameof(RegisterLeaseDto)]!["properties"]!;

        var assigned = properties["assignedSpot"]!;

        Assert.Null(assigned["$ref"]);
        Assert.Equal("#/components/schemas/SampleSpot", Assert.Single(assigned["allOf"]!.AsArray())!["$ref"]!.GetValue<string>());
        Assert.True(assigned["readOnly"]!.GetValue<bool>());
        Assert.Equal("The spot the administration assigned. The body does not carry it.", assigned["description"]!.GetValue<string>());

        var approved = properties["approvedKind"]!;

        Assert.NotNull(approved["oneOf"]);
        Assert.True(approved["readOnly"]!.GetValue<bool>());

        // The writable properties of the same types, and the components, stay writable.
        Assert.Null(properties["spot"]!["readOnly"]);
        Assert.Null(properties["previousKind"]!["readOnly"]);
        Assert.Null(schemas[nameof(SampleSpot)]!["readOnly"]);
        Assert.Null(schemas["LeaseKind"]!["readOnly"]);

        Assert.DoesNotContain(PropertyDocumentationDocumentTransformer.Extension, json.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// En el documento MCP el aviso de dinero va al final del <c>summary</c>; si el título no termina en punto, se le
    /// pone uno: antes quedaba «Gets an accounting entry Money amounts…».
    /// </summary>
    [Fact]
    public async Task GetDocument_ResponseWithMoney_SeparatesTheNoticeFromASummaryWithoutAPeriod()
    {
        var mcp = (await Document(OpenApiDocuments.Mcp, typeof(LeaseController))).Paths["/api/Lease/{id}/balance"].Operations[HttpMethod.Get];

        Assert.Equal($"Gets the balance of a lease. {MoneyResponseDocumentTransformer.Notice}", mcp.Summary);

        var main = (await Document(OpenApiDocuments.Main, typeof(LeaseController))).Paths["/api/Lease/{id}/balance"].Operations[HttpMethod.Get];

        Assert.Equal("Gets the balance of a lease", main.Summary);
    }

    /// <summary>
    /// Los contratos documentados, con las referencias envueltas, siguen pasando el verificador en los dos documentos.
    /// </summary>
    [Theory]
    [InlineData(OpenApiDocuments.Main)]
    [InlineData(OpenApiDocuments.Mcp)]
    public async Task Verify_DocumentedContract_FindsNoMismatch(string name)
    {
        var services = Build(withSdk: true, typeof(LeaseController));

        var mismatches = await OpenApiContractVerifier.VerifyAsync(services, [typeof(RegisterLeaseDto)], [typeof(LeaseDto)], name);

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    /// <summary>
    /// Los tipos de entrada del SDK llegan con su descripción para el cliente y un ejemplo en cada propiedad.
    /// </summary>
    [Fact]
    public async Task GetDocument_SdkTypes_AreDocumented()
    {
        var schemas = (await Document(OpenApiDocuments.Main, typeof(LeaseController))).Components.Schemas;

        var money = schemas[nameof(MoneyInput)];

        Assert.StartsWith("An amount of money as the user types it", money.Description, StringComparison.Ordinal);
        Assert.Equal(4500000, Assert.Single(money.Properties["amount"].Examples!).GetValue<int>());
        Assert.Equal("COP", Assert.Single(money.Properties["currency"].Examples!).GetValue<string>());

        var item = schemas["StringItem"];

        Assert.StartsWith("A reference to a record of another service", item.Description, StringComparison.Ordinal);
        Assert.Equal("The identifier of the record.", item.Properties["id"].Description);
        Assert.Equal("Tower 1 - 101", Assert.Single(item.Properties["value"].Examples!).GetValue<string>());
    }

    [Fact]
    public async Task GetDocument_McpDocument_HasNoBooleanExclusiveBounds()
    {
        // The same application, as in the microservice: the MCP document cannot alter the main one.
        await using var app = await Start(withSdk: true);
        var client = app.GetTestClient();

        var mcpJson = await client.GetStringAsync("/openapi/mcp.json");
        var normalJson = await client.GetStringAsync("/openapi/v1.json");

        // JSON Schema 2020-12 (what the MCP clients validate) does not accept exclusiveMinimum: true.
        Assert.DoesNotContain("\"exclusiveMinimum\"", mcpJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"exclusiveMaximum\"", mcpJson, StringComparison.Ordinal);

        var mcpDto = JsonNode.Parse(mcpJson)!["components"]!["schemas"]![nameof(CreateSampleDto)]!["properties"]!;

        // Integer: the exclusive bound becomes the exact inclusive one.
        Assert.Equal(1, mcpDto["floors"]!["minimum"]!.GetValue<decimal>());
        Assert.Equal(99, mcpDto["floors"]!["maximum"]!.GetValue<decimal>());

        // Decimal: the inclusive bound and the strict condition in the description.
        Assert.Equal(0, mcpDto["rate"]!["minimum"]!.GetValue<decimal>());
        Assert.Contains("Must be greater than 0.", mcpDto["rate"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);

        // The inclusive bounds do not change.
        Assert.Equal(1, mcpDto["seats"]!["minimum"]!.GetValue<decimal>());
        Assert.Equal(500, mcpDto["seats"]!["maximum"]!.GetValue<decimal>());

        // The main document keeps the JSON Schema 2020-12 bounds.
        var normalDto = JsonNode.Parse(normalJson)!["components"]!["schemas"]![nameof(CreateSampleDto)]!["properties"]!;

        Assert.Equal(0, normalDto["floors"]!["exclusiveMinimum"]!.GetValue<decimal>());
        Assert.Equal(100, normalDto["floors"]!["exclusiveMaximum"]!.GetValue<decimal>());
        Assert.Equal(0, normalDto["rate"]!["exclusiveMinimum"]!.GetValue<decimal>());
    }

    [Fact]
    public async Task GetDocument_XmlComments_ReachTheOperations()
    {
        var create = (await Document()).Paths["/api/Sample"].Operations[HttpMethod.Post];

        // The summary is the title: without the final period.
        Assert.Equal("Creates a sample", create.Summary);
        Assert.Equal("The `code` is unique.", create.Description);
        Assert.Equal("The sample to create.", create.RequestBody.Description);
        Assert.Equal("The sample was created.", create.Responses["204"].Description);
    }

    private static bool HasMinor(IOpenApiSchema property) => property.Extensions?.ContainsKey(MinorUnitsSchemaTransformer.Extension) == true;

    private static void AssertMinor(IOpenApiSchema property)
    {
        var mark = Assert.IsType<JsonNodeExtension>(property.Extensions[MinorUnitsSchemaTransformer.Extension]);

        Assert.Equal("minor", mark.Node.GetValue<string>());
        Assert.Contains("minor unit", property.Description, StringComparison.Ordinal);
    }

    private static void AssertString(IOpenApiSchema schema, string format, string example)
    {
        Assert.True(schema.Has(JsonSchemaType.String));
        Assert.False(schema.Has(JsonSchemaType.Object));
        Assert.Equal(format, schema.Format);
        Assert.Equal(example, Assert.Single(schema.Examples!).GetValue<string>());
        Assert.True(schema.Properties is null || schema.Properties.Count == 0);
        Assert.IsNotType<OpenApiSchemaReference>(schema);
    }

    private static Task<OpenApiDocument> Document(string name = OpenApiDocuments.Main, params Type[] extraControllers) =>
        Build(withSdk: true, extraControllers).GetRequiredKeyedService<IOpenApiDocumentProvider>(name).GetOpenApiDocumentAsync();

    private static async Task<JsonNode> Json(string name, params Type[] extraControllers)
    {
        await using var app = await Start(withSdk: true, extraControllers);

        return JsonNode.Parse(await app.GetTestClient().GetStringAsync($"/openapi/{name}.json"));
    }

    /// <summary>
    /// A REST like the ones of the microservices, started on a test server with <c>UseCoreOpenApi</c>.
    /// </summary>
    private static async Task<WebApplication> Start(bool withSdk, params Type[] extraControllers)
    {
        var app = Create(withSdk, extraControllers);

        if (withSdk)
            app.UseCoreOpenApi();

        await app.StartAsync();

        return app;
    }

    /// <summary>
    /// The services of a REST like the ones of the microservices: controllers with Newtonsoft and NodaTime, and the
    /// OpenAPI documents of the SDK or the default one.
    /// </summary>
    private static readonly Dictionary<string, string> OAuthSettings = new()
    {
        ["ApiReference:OAuth:Enable"] = "true",
        ["ApiReference:OAuth:AuthorizationUrl"] = "https://login.example.com/authorize",
        ["ApiReference:OAuth:TokenUrl"] = "https://login.example.com/token",
        ["ApiReference:OAuth:ClientId"] = "sample-docs",
        ["ApiReference:OAuth:Scopes:0:Name"] = "api://sample/access_as_user",
        ["ApiReference:OAuth:Scopes:0:Description"] = "Access the API"
    };

    private static IServiceProvider Build(bool withSdk, params Type[] extraControllers) => Create(withSdk, extraControllers).Services;

    private static IServiceProvider Build(bool withSdk, Type[] extraControllers, IDictionary<string, string> settings) => Create(withSdk, extraControllers, settings).Services;

    private static WebApplication Create(bool withSdk, params Type[] extraControllers) => Create(withSdk, extraControllers, null);

    private static WebApplication Create(bool withSdk, Type[] extraControllers, IDictionary<string, string> settings, Action<IServiceCollection> configure = null)
    {
        var builder = WebApplication.CreateBuilder();

        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(Settings);

        if (settings is not null)
            builder.Configuration.AddInMemoryCollection(settings);

        builder.Services
            .AddControllers()
            .AddApplicationPart(typeof(SampleController).Assembly)
            .ConfigureApplicationPartManager(manager =>
            {
                // Only the sample controller: the project has others that are not part of this contract.
                foreach (var provider in manager.FeatureProviders.OfType<ControllerFeatureProvider>().ToList())
                    manager.FeatureProviders.Remove(provider);

                manager.FeatureProviders.Add(new SampleControllerFeatureProvider([typeof(SampleController), .. extraControllers]));
            })
            .AddNewtonsoftJson(options => options.SerializerSettings.ConfigureForNodaTime(DateTimeZoneProviders.Tzdb));

        builder.Services.AddFluentValidation<SampleController>();
        builder.Services.Configure<CodeDesignPlus.Net.Core.Abstractions.Options.CoreOptions>(builder.Configuration.GetSection("Core"));

        if (withSdk)
            builder.Services.AddCoreOpenApi<SampleController>(builder.Configuration);
        else
            builder.Services.AddOpenApi(OpenApiDocuments.Main);

        configure?.Invoke(builder.Services);

        var app = builder.Build();

        app.MapControllers();

        return app;
    }

    private sealed class SampleControllerFeatureProvider(Type[] controllers) : ControllerFeatureProvider
    {
        protected override bool IsController(TypeInfo typeInfo) => controllers.Contains(typeInfo.AsType());
    }
}

file static class SchemaTypeExtensions
{
    public static bool Has(this IOpenApiSchema schema, JsonSchemaType type) => schema?.Type is { } value && (value & type) == type;
}
