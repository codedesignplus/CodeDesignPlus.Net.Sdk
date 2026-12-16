using CodeDesignPlus.Net.gRpc.Clients.Services.User;

namespace CodeDesignPlus.Net.gRpc.Clients.Abstractions;

/// <summary>
/// Service to manage user-related operations.
/// </summary>
public interface IUserGrpc
{
    /// <summary>
    /// Asociates a user with a tenant
    /// </summary>
    /// <param name="request">The request containing user and tenant information.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns a task representing the asynchronous operation.</returns>
    Task AddTenantToUser(AddTenantRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// Associates a user with a group
    /// </summary>
    /// <param name="request">The request containing user and group information.</param>
    /// <param name="cancellationToken"> Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns a task representing the asynchronous operation.</returns>
    Task AddGroupToUser(AddGroupRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// Removes a user from a group
    /// </summary>
    /// <param name="request">The request containing user and group information.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns a task representing the asynchronous operation.</returns>
    Task RemoveGroupFromUser(RemoveGroupRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// Deletes the account that was deactivated because nothing was left to it, if it is still that way.
    /// </summary>
    /// <remarks>
    /// An account is left deactivated instead of deleted when the last role is removed with
    /// <see cref="RemoveGroupRequest.KeepAccount"/>. If it got a role again in the meantime, or an administrator
    /// deactivated it by hand, it is not deleted.
    /// </remarks>
    /// <param name="request">The request containing the user identifier.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Whether the account was deleted.</returns>
    Task<DeleteReleasedUserResponse> DeleteReleasedUser(DeleteReleasedUserRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// Gets every role of a user, both the platform ones and those of each tenant.
    /// </summary>
    /// <remarks>
    /// Last resort for <c>IRoleDirectory</c>, used when the shared cache cannot serve the snapshot.
    /// It returns the whole map and not the roles of a single tenant so that a user switching tenant
    /// within a session does not cause one call per switch.
    /// </remarks>
    /// <param name="request">The request containing the user identifier.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>The roles of the user, or <c>null</c> when the user does not exist.</returns>
    Task<GetUserRolesResponse> GetUserRoles(GetUserRolesRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// Finds the account of a person by email or, if there is none, creates it and joins it to the tenant of the request.
    /// </summary>
    /// <remarks>
    /// An account that already had the email is reused without joining it to the tenant: it joins when it gets its role. A
    /// business rejection is not a failed call: it comes in <see cref="FindOrCreateUserResponse.ErrorCode"/> and
    /// <see cref="FindOrCreateUserResponse.ErrorMessages"/>, and retrying it gives the same answer. What can succeed on a
    /// retry fails the call (<c>Unavailable</c> when the tenant directory does not know the tenant yet). The tenant header
    /// is taken from the request, so it can be called from a worker without an HTTP context.
    /// </remarks>
    /// <param name="request">The person, the identifier for a new account and the tenant.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>The account that remains, or the rejection.</returns>
    Task<FindOrCreateUserResponse> FindOrCreateUser(FindOrCreateUserRequest request, CancellationToken cancellationToken);
}
