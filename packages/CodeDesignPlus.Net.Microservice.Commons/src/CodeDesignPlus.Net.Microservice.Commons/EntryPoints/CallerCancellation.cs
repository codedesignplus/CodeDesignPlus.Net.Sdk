using System.Threading;
using Grpc.Core;

namespace CodeDesignPlus.Net.Microservice.Commons.EntryPoints;

/// <summary>
/// Tells apart a request that the caller abandoned from a request that failed.
/// </summary>
/// <remarks>
/// When the browser leaves a page or another service cancels its gRPC call, the work in flight ends with an
/// <see cref="OperationCanceledException"/> or with an <see cref="RpcException"/> whose status is
/// <see cref="StatusCode.Cancelled"/>, sometimes wrapped by a driver. Nothing failed on this side, so logging it as an
/// error only fires alerts nobody can act on. The token of the request is what proves the caller left: a cancellation
/// with the token still alive (an internal timeout, a dependency that cancelled on its own) is a real failure and keeps
/// being reported as one.
/// </remarks>
internal static class CallerCancellation
{
    /// <summary>
    /// Whether the exception means the caller cancelled the request.
    /// </summary>
    /// <param name="exception">The exception that ended the request.</param>
    /// <param name="requestToken">The cancellation token of the request: <c>HttpContext.RequestAborted</c> or <c>ServerCallContext.CancellationToken</c>.</param>
    /// <returns><c>true</c> when the request token is cancelled and the exception, or one it wraps, is a cancellation.</returns>
    public static bool IsCancelledByCaller(Exception exception, CancellationToken requestToken)
    {
        if (!requestToken.IsCancellationRequested)
        {
            return false;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException or RpcException { StatusCode: StatusCode.Cancelled })
            {
                return true;
            }
        }

        return false;
    }
}
