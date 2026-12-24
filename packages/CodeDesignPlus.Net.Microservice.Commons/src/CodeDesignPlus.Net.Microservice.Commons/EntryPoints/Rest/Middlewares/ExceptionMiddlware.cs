#nullable enable

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using CodeDesignPlus.Net.Core.Abstractions.Options;
using CodeDesignPlus.Net.Exceptions;
using CodeDesignPlus.Net.Exceptions.Models;
using CodeDesignPlus.Net.Serializers;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints.Rest.Middlewares;

/// <summary>
/// Middleware for handling exceptions in HTTP requests.
/// </summary>
/// <remarks>
/// This middleware catches exceptions thrown during the processing of HTTP requests and formats them into a standardized problem details response based on RFC 7807 and RFC 9457
/// </remarks>
/// <param name="next">The next middleware in the pipeline.</param>
/// <param name="logger">Logger for logging exceptions.</param>
/// <param name="env">The hosting environment to determine if the application is in production.</param>
/// <param name="options">Options for configuring the middleware.</param>
public class ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger, IHostEnvironment env, IOptions<CoreOptions> options)
{
    /// <summary>
    /// Serializer settings shared by every error response, built once and never mutated afterwards.
    /// </summary>
    /// <remarks> <see cref="Newtonsoft.Json.JsonSerializerSettings.Converters"/> is a
    /// plain list: mutating it while other requests serialize corrupts it and every later error response in this
    /// process throws a <see cref="NullReferenceException"/> inside Newtonsoft.
    /// </remarks>
    private static readonly Newtonsoft.Json.JsonSerializerSettings serializerSettings = JsonSerializer.CreateSettings(settings =>
    {
        settings.ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver();
        settings.Formatting = Newtonsoft.Json.Formatting.None;
    });

    /// <summary>
    /// Status recorded when the caller closed the request before the answer: 499, the convention nginx set and the
    /// gateways and access logs read. It is not in <see cref="HttpStatusCode"/> because no RFC defines it.
    /// </summary>
    private const int ClientClosedRequest = 499;

    /// <summary>
    /// Invokes the middleware to handle the HTTP context.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (CallerCancellation.IsCancelledByCaller(ex, context.RequestAborted))
        {
            // Quien llama se fue (el navegador abandono la pagina, otro micro cancelo): aqui no fallo nada. Se deja
            // constancia sin stack para que no dispare alertas, y no se escribe cuerpo porque ya nadie lo lee.
            logger.LogInformation("The request {Method} {Path} was canceled by the caller ({ExceptionType}).", context.Request.Method, context.Request.Path.Value, ex.GetType().Name);

            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = ClientClosedRequest;
            }
        }
        catch (ValidationException ex)
        {
            logger.LogWarning(ex, "Validation error occurred: {ValidationErrors}", string.Join(", ", ex.Errors.Select(e => $"{e.PropertyName}: {e.ErrorMessage}")));

            await HandleExceptionsAsync(context, ex);
        }
        catch (CodeDesignPlusException ex)
        {
            logger.LogWarning(ex, "CodeDesignPlusException occurred. Layer: {Layer}, Code: {Code}, Message: {CustomMessage}", ex.Layer, ex.Code, ex.Message);

            await HandleExceptionsAsync(context, ex);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An unhandled exception has occurred.");

            await HandleExceptionsAsync(context, ex);
        }
    }

    /// <summary>
    /// Handles validation exceptions.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="exception">The validation exception.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private Task HandleExceptionsAsync(HttpContext context, ValidationException exception)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;

        context.Response.ContentType = "application/problem+json";
        context.Response.StatusCode = (int)HttpStatusCode.BadRequest;

        var traceId = GetTraceId(context);

        var language = ErrorLanguage.Current;

        var problemDetails = new ProblemDetails
        {
            Type = $"{options.Value.ApiDocumentationBaseUrl}validation-error",
            Title = ValidationErrors.ValidationTitle.GetMessage(language),
            Status = context.Response.StatusCode,
            Detail = ValidationErrors.ValidationSummary.GetMessage(language),
            Instance = traceId
        };

        var invalidParams = exception.Errors
            .Select(e => Translate(e, language))
            .ToList();

        problemDetails.Extensions["invalid_params"] = invalidParams;

        return WriteProblemDetailsAsync(context, problemDetails);
    }

    /// <summary>
    /// Pasa un fallo de FluentValidation al catalogo, para que salga en el idioma de la peticion.
    /// </summary>
    /// <remarks>
    /// El detalle no se pierde: <c>FormattedMessagePlaceholderValues</c> trae los valores con los que
    /// FluentValidation compuso su mensaje —<c>MaxLength</c>, <c>ComparisonValue</c>, <c>From</c>…— y la
    /// plantilla traducida los coloca por nombre. Sin eso, un «no puede superar los 50 caracteres» se
    /// quedaria en un «es demasiado largo» que no dice cuanto.
    /// <para>
    /// Un validador que no este en la tabla conserva su mensaje original en ingles y su codigo de
    /// FluentValidation: es preferible un texto sin traducir a uno que diga otra cosa.
    /// </para>
    /// </remarks>
    private static InvalidParamDetail Translate(ValidationFailure failure, string? language)
    {
        var name = ToCamelCase(failure.PropertyName);
        var error = Resolve(failure.ErrorCode);

        if (error is not { } known)
            return new InvalidParamDetail(name, failure.ErrorMessage, failure.ErrorCode);

        var template = known.GetMessage(language);

        return new InvalidParamDetail(name, Fill(template, failure), known.Code);
    }

    /// <summary>
    /// Que entrada del catalogo le corresponde a un fallo de validacion.
    /// </summary>
    /// <remarks>
    /// Primero se mira si la regla trae un codigo propio puesto con <c>WithErrorCode</c>. Eso es lo que
    /// permite que una regla diga algo que la plantilla generica no sabe decir —el formato exacto de un
    /// telefono, o que hay que indicar la torre <b>o</b> el bloque— <b>y ademas</b> se traduzca: con un
    /// <c>WithMessage</c> el texto queda cableado en el validador y no hay idioma que valga.
    /// <para>
    /// Si el codigo no esta en ningun catalogo cargado no se inventa nada: se sigue con la tabla de
    /// FluentValidation, y si tampoco, con el mensaje original.
    /// </para>
    /// </remarks>
    private static Error? Resolve(string? errorCode)
    {
        var propio = !string.IsNullOrWhiteSpace(errorCode)
            && errorCode.All(char.IsDigit)
            && ErrorCatalog.Find(errorCode, ErrorCatalog.English) is not null;

        return propio ? new Error(errorCode!) : ValidationErrors.FromFluentValidation(errorCode);
    }

    /// <summary>
    /// Sustituye los <c>{Nombre}</c> de la plantilla por los valores del fallo.
    /// </summary>
    /// <remarks>
    /// Se hace a mano y no con <c>string.Format</c> porque los marcadores van por nombre y no por posicion:
    /// una plantilla traducida puede necesitarlos en otro orden, y con posiciones bastaria con que alguien
    /// los cambiara de sitio para que el mensaje dijera una cosa por otra.
    /// </remarks>
    private static string Fill(string template, ValidationFailure failure)
    {
        var values = failure.FormattedMessagePlaceholderValues;

        if (values is null || values.Count == 0)
            return template;

        return PlaceholderPattern.Replace(template, match =>
            values.TryGetValue(match.Groups[1].Value, out var value)
                ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
                : match.Value);
    }

    private static readonly Regex PlaceholderPattern = new(@"\{(\w+)\}", RegexOptions.Compiled);

    /// <summary>
    /// Handles CodeDesignPlus exceptions.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="exception">The CodeDesignPlus exception.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private Task HandleExceptionsAsync(HttpContext context, CodeDesignPlusException exception)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;

        context.Response.ContentType = "application/problem+json";
        context.Response.StatusCode = (int)HttpStatusCode.BadRequest;

        var traceId = GetTraceId(context);

        var messageTemplate = GetMessageTemplate(exception, ErrorLanguage.Current);

        var detailMessage = GetDetailMessage(exception, ErrorLanguage.Current);

        var layerName = exception.Layer.ToString().ToLowerInvariant();

        var problemDetails = new ProblemDetails
        {
            Type = $"{options.Value.ApiDocumentationBaseUrl}{options.Value.AppName}/{layerName}-{exception.Code}",
            Title = messageTemplate,
            Status = context.Response.StatusCode,
            Detail = detailMessage,
            Instance = traceId
        };

        problemDetails.Extensions["layer"] = exception.Layer.ToString();
        problemDetails.Extensions["error_code"] = exception.Code;

        return WriteProblemDetailsAsync(context, problemDetails);
    }


    /// <summary>
    /// Handles general exceptions.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="exception">The general exception.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private Task HandleExceptionsAsync(HttpContext context, Exception exception)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;

        context.Response.ContentType = "application/problem+json";
        context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;

        var traceId = GetTraceId(context);

        var problemDetails = new ProblemDetails
        {
            Type = $"{options.Value.ApiDocumentationBaseUrl}internal-error",
            Title = ValidationErrors.InternalServerErrorTitle.GetMessage(ErrorLanguage.Current),
            Status = context.Response.StatusCode,
            Detail = ValidationErrors.InternalServerErrorDetail.GetMessage(ErrorLanguage.Current),
            Instance = traceId
        };

        if (!env.IsProduction())
            problemDetails.Extensions["exception_message"] = exception.Message;

        return WriteProblemDetailsAsync(context, problemDetails);
    }

    /// <summary>
    /// Writes the problem details to the response, falling back to a minimal payload if serialization fails.
    /// </summary>
    /// <remarks>
    /// A serialization defect must never turn a handled error into an empty 500: the exception would escape the
    /// middleware and the caller would get no body at all.
    /// </remarks>
    /// <param name="context">The HTTP context.</param>
    /// <param name="problemDetails">The problem details to write.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private Task WriteProblemDetailsAsync(HttpContext context, ProblemDetails problemDetails)
    {
        string payload;

        try
        {
            payload = JsonSerializer.Serialize(problemDetails, serializerSettings);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to serialize the problem details response for {Instance}. Falling back to a minimal payload.", problemDetails.Instance);

            payload = BuildFallbackPayload(problemDetails);
        }

        return context.Response.WriteAsync(payload);
    }

    /// <summary>
    /// Builds a minimal problem details payload without contract resolution or converters.
    /// </summary>
    /// <param name="problemDetails">The problem details to write.</param>
    /// <returns>A JSON string with the essential fields of the problem details.</returns>
    private static string BuildFallbackPayload(ProblemDetails problemDetails)
    {
        var buffer = new StringWriter(CultureInfo.InvariantCulture);

        using (var writer = new Newtonsoft.Json.JsonTextWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("type");
            writer.WriteValue(problemDetails.Type);
            writer.WritePropertyName("title");
            writer.WriteValue(problemDetails.Title);
            writer.WritePropertyName("status");
            writer.WriteValue(problemDetails.Status);
            writer.WritePropertyName("detail");
            writer.WriteValue(problemDetails.Detail);
            writer.WritePropertyName("instance");
            writer.WriteValue(problemDetails.Instance);
            writer.WriteEndObject();
        }

        return buffer.ToString();
    }

    /// <summary>
    /// Converts a string to camel case.
    /// </summary>
    /// <param name="str">The string to convert.</param>
    /// <returns>A camel-cased string.</returns>
    private static string ToCamelCase(string str)
    {
        if (string.IsNullOrEmpty(str) || !char.IsUpper(str[0]))
            return str;

        var chars = str.ToCharArray();
        chars[0] = char.ToLowerInvariant(chars[0]);
        return new string(chars);
    }

    /// <summary>
    /// Gets a detailed message for the exception based on its layer.
    /// This method provides a user-friendly message that indicates where the error occurred in the application architecture
    /// </summary>
    /// <param name="exception">The CodeDesignPlusException to get the detail message for.</param>
    /// <returns>A string containing the detail message.</returns>
    /// <param name="language">The language asked for by the client, from <c>Accept-Language</c>.</param>
    private static string GetDetailMessage(CodeDesignPlusException exception, string? language)
    {
        // Con un error del catalogo, el detalle es el mensaje y nada mas. La capa y el codigo ya viajan en
        // `extensions` y en `type`: repetirlos aqui es lo que hacia que el contador leyera en su pantalla
        // «An error occurred in the application layer - 239 (…)». Ver el pendiente 114.
        // `Error` es un tipo por valor, asi que la propiedad es `Error?` y hay que sacar el valor: con
        // `is not null` a secas el compilador no lo desenvuelve.
        if (exception.Error is { } error)
            return error.GetMessage(language);

        return exception.Layer switch
        {
            Layer.Domain => $"An error occurred in the domain layer - {exception.Code} ({exception.Message})",
            Layer.Infrastructure => $"An error occurred in the infrastructure layer - {exception.Code} ({exception.Message})",
            Layer.Application => $"An error occurred in the application layer - {exception.Code} ({exception.Message})",
            _ => $"An internal error occurred in the SDK CodeDesignPlus - {exception.Code} ({exception.Message})"
        };
    }

    /// <summary>
    /// Gets a message template based on the exception's layer.
    /// This method provides a standardized message template that can be used in the problem details response.
    /// </summary>
    /// <param name="exception">The CodeDesignPlusException to get the message template for.</param>
    /// <param name="language">The language resolved from Accept-Language; null falls back to English.</param>
    /// <returns>A string containing the message template.</returns>
    /// <remarks>
    /// The title is read by a person, so it is translated like the detail. The layer still travels, untranslated, in
    /// the <c>layer</c> extension.
    /// </remarks>
    private static string GetMessageTemplate(CodeDesignPlusException exception, string? language)
    {
        var title = exception.Layer switch
        {
            Layer.Domain or Layer.Application => ValidationErrors.BusinessErrorTitle,
            _ => ValidationErrors.InternalProblemTitle
        };

        return title.GetMessage(language);
    }
    
    /// <summary>
    /// Gets the trace identifier for the current HTTP context.
    /// This identifier is used to track the request across different services and logs.
    /// </summary>
    /// <param name="context">HTTP context containing the trace identifier</param>
    /// <returns>The trace identifier</returns>
    private static string GetTraceId(HttpContext context)
    {
        return Activity.Current?.Id ?? context.TraceIdentifier;
    }

}