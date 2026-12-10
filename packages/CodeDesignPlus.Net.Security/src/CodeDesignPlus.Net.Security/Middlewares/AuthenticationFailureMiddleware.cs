using CodeDesignPlus.Net.Security.Extensions;

namespace CodeDesignPlus.Net.Security.Middlewares;

/// <summary>
/// Stops the request when it carries a bearer token that failed authentication, on any endpoint, anonymous ones included.
/// </summary>
/// <remarks>
/// <para>
/// <c>UseAuthentication</c> never stops a request: with a broken token it leaves the user anonymous and goes on. Before
/// Kappali pendings/796 the SDK wrote the 401 inside <c>OnAuthenticationFailed</c> and the pipeline kept going, so an
/// <c>[AllowAnonymous]</c> endpoint appended its own body to the error and an <c>[Authorize]</c> one failed with
/// "the response has already started" while challenging.
/// </para>
/// <para>
/// The strict choice: a client that sends a token that is expired, for another audience or issuer, badly signed or not
/// a JWT gets 401 everywhere, so it learns that its credential is wrong instead of being served as anonymous. A request
/// without token is not a failure and goes through.
/// </para>
/// </remarks>
/// <param name="next">The delegate representing the remaining middleware in the request pipeline.</param>
public class AuthenticationFailureMiddleware(RequestDelegate next)
{
    /// <summary>
    /// Answers 401 when the token failed authentication; otherwise calls the next middleware.
    /// </summary>
    /// <param name="context">The HTTP context of the request.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        // The handler caches its result per request, so this does not validate the token a second time.
        var result = await context.AuthenticateAsync();

        if (result.Failure is null)
        {
            await next(context);

            return;
        }

        await context.WriteTokenExceptionAsync(result.Failure);
    }
}
