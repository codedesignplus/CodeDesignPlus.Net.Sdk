namespace CodeDesignPlus.Net.Security.Extensions;

/// <summary>
/// Provides extension methods for answering a bearer token that failed authentication.
/// </summary>
/// <remarks>
/// Every failure is answered with 401, a <c>WWW-Authenticate: Bearer</c> challenge, a header naming the kind of failure
/// (<c>Token-Expired</c>, <c>Token-InvalidAudience</c>, <c>Token-InvalidIssuer</c>, <c>Token-Validation</c>,
/// <c>Token-Malformed</c>, <c>Token-Exception</c> or <c>Token-Error</c>) and a JSON body with the message.
/// Before Kappali pendings/796 the fallback header was named <c>Internal Error</c>; a header name with a space is
/// invalid, so Kestrel threw and a request with a bearer that was not a JWT got a 500.
/// </remarks>
public static class AuthenticationFailedContextExtensions
{
    /// <summary>
    /// The challenge sent with every token failure, as RFC 6750 section 3.1 defines it.
    /// </summary>
    internal const string Challenge = "Bearer error=\"invalid_token\"";

    /// <summary>
    /// Handles different types of security token exceptions and writes appropriate responses.
    /// </summary>
    /// <param name="context">The authentication failed context.</param>
    /// <param name="exception">The exception that occurred.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public static Task HandleTokenException(this AuthenticationFailedContext context, Exception exception)
    {
        return context.HttpContext.WriteTokenExceptionAsync(exception);
    }

    /// <summary>
    /// Writes the 401 response for a bearer token that failed authentication.
    /// </summary>
    /// <param name="context">The HTTP context of the request.</param>
    /// <param name="exception">The exception the token validation produced.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public static async Task WriteTokenExceptionAsync(this HttpContext context, Exception exception)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        var (header, message) = Describe(exception);

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.Append(Microsoft.Net.Http.Headers.HeaderNames.WWWAuthenticate, Challenge);

        var isGrpcRequest = context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) == true;

        if (isGrpcRequest)
        {
            return;
        }

        context.Response.Headers.Append(header, "true");
        context.Response.ContentType = "application/json";

        await context.Response.WriteAsync(JsonSerializer.Serialize(new { Message = message }));
    }

    /// <summary>
    /// Names the kind of token failure and the message the client reads.
    /// </summary>
    /// <remarks>
    /// The malformed token gets a fixed message: the validator's one repeats the token, because the SDK turns on
    /// <c>ShowPII</c>. A token handler may report several failures at once in an <see cref="AggregateException"/>;
    /// the first one names the response.
    /// </remarks>
    internal static (string Header, string Message) Describe(Exception exception)
    {
        return exception switch
        {
            AggregateException { InnerExceptions.Count: > 0 } aggregate => Describe(aggregate.InnerExceptions[0]),
            SecurityTokenExpiredException { Message: var message } => ("Token-Expired", message),
            SecurityTokenInvalidAudienceException { Message: var message } => ("Token-InvalidAudience", message),
            SecurityTokenInvalidIssuerException { Message: var message } => ("Token-InvalidIssuer", message),
            SecurityTokenValidationException { Message: var message } => ("Token-Validation", message),
            SecurityTokenMalformedException => ("Token-Malformed", "The token is malformed."),
            SecurityTokenException { Message: var message } => ("Token-Exception", message),
            _ => ("Token-Error", "The token could not be validated.")
        };
    }
}
