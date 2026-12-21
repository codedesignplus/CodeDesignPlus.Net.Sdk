using CodeDesignPlus.Net.gRpc.Clients.Services.Payment;

namespace CodeDesignPlus.Net.gRpc.Clients.Abstractions;

/// <summary>
/// Service to manage payment-related operations.
/// </summary>
/// <remarks>
/// Every call forwards the caller's access token when there is one. Without it —a worker, a bus consumer or a
/// recurring job— the call goes out with no <c>Authorization</c> header at all, as a service-to-service call inside
/// the cluster. The payout and merchant account operations carry the tenant in the request for that reason.
/// </remarks>
public interface IPaymentGrpc
{
    /// <summary>
    /// Initiates a payment process.
    /// </summary>
    /// <param name="request">The request containing payment information.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns a task representing the asynchronous operation.</returns>
    Task<InitiatePaymentResponse> InitiatePaymentAsync(InitiatePaymentRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the current payment status by payment ID.
    /// </summary>
    /// <param name="paymentId">The unique identifier of the payment.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns the payment status response.</returns>
    Task<GetPaymentStatusResponse> GetPaymentStatusAsync(Guid paymentId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the collection account of a tenant, without its secrets.
    /// </summary>
    /// <param name="request">The request with the tenant whose account is queried.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns the merchant account of the tenant.</returns>
    Task<GetMerchantAccountResponse> GetMerchantAccountAsync(GetMerchantAccountRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Requests a payment to a third party from the tenant's collection account.
    /// </summary>
    /// <param name="request">The request with the payout, its tenant and who asked for it.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns the payout id and its initial status.</returns>
    Task<RequestPayoutResponse> RequestPayoutAsync(RequestPayoutRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Gets a payout by its id.
    /// </summary>
    /// <param name="request">The request with the payout id and its tenant.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns the payout and its current status.</returns>
    Task<GetPayoutResponse> GetPayoutAsync(GetPayoutRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Quotes a payout: the gateway's estimated tariff and taxes, the total that leaves the source account and whether the
    /// gateway can pay it now. It never creates a payout.
    /// </summary>
    /// <remarks>
    /// A payout the gateway cannot pay now is not a failed call: it comes in <see cref="QuotePayoutResponse.Rejection"/>,
    /// <see cref="QuotePayoutResponse.ErrorCode"/> and <see cref="QuotePayoutResponse.ErrorMessages"/>. The tenant header is
    /// taken from the request, so it can be called from a worker without an HTTP context.
    /// </remarks>
    /// <param name="request">The tenant, the amount that reaches the beneficiary and, optionally, the beneficiary.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>The quote, or the rejection.</returns>
    Task<QuotePayoutResponse> QuotePayoutAsync(QuotePayoutRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Splits what a payer paid on behalf of a third party: keeps the commission of the tenant's rule and leaves the rest pending to be paid to the beneficiary.
    /// </summary>
    /// <remarks>
    /// The reference is also the id of the disbursement, so repeating the request answers the one already created. A
    /// business rejection is not a failed call: it comes in <see cref="RequestDisbursementResponse.Rejection"/>,
    /// <see cref="RequestDisbursementResponse.ErrorCode"/> and <see cref="RequestDisbursementResponse.ErrorMessages"/>.
    /// What can succeed on a retry fails the call. The tenant header is taken from the request, so it can be called from a
    /// worker without an HTTP context.
    /// </remarks>
    /// <param name="request">The reference, the beneficiary user, the amount paid and the tenant.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>The disbursement with its commission, or the rejection.</returns>
    Task<RequestDisbursementResponse> RequestDisbursementAsync(RequestDisbursementRequest request, CancellationToken cancellationToken);
}
