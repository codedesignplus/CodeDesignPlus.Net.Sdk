using CodeDesignPlus.Net.gRpc.Clients.Services.User;
using CodeDesignPlus.Net.Security.Abstractions;
using Microsoft.AspNetCore.Http;

namespace CodeDesignPlus.Net.gRpc.Clients.Services.Users;

/// <summary>
/// Service to manage user-related operations.
/// </summary>
/// <param name="client">The gRPC client for user operations.</param>
/// <param name="userContext">The user context to access user-related information.</param>
public class UserService(User.Users.UsersClient client, IUserContext userContext) : IUserGrpc
{
    /// <summary>
    /// Asociates a user with a tenant.
    /// </summary>
    /// <param name="request">The request containing user and tenant information.</param>
    /// <param name="cancellationToken"> Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns a task representing the asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the authorization header is missing.</exception>
    public async Task AddTenantToUser(AddTenantRequest request, CancellationToken cancellationToken)
    {
        await client.AddTenantToUserAsync(request, new Grpc.Core.Metadata
        {
            { "Authorization", $"Bearer {userContext.AccessToken}" },
            { "X-Tenant", userContext.Tenant.ToString() }
        }, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Adds a group to a user.
    /// </summary>
    /// <param name="request">The request containing user and group information.</param>
    /// <param name="cancellationToken"> Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns a task representing the asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the authorization header is missing.</exception>
    public async Task AddGroupToUser(AddGroupRequest request, CancellationToken cancellationToken)
    {
        await client.AddGroupToUserAsync(request, new Grpc.Core.Metadata
        {
            { "Authorization", $"Bearer {userContext.AccessToken}" },
            { "X-Tenant", userContext.Tenant.ToString() }
        }, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Removes a group from a user.
    /// </summary>
    /// <param name="request">The request containing user and group information.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Returns a task representing the asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the authorization header is missing.</exception>
    public async Task RemoveGroupFromUser(RemoveGroupRequest request, CancellationToken cancellationToken)
    {
        await client.RemoveGroupFromUserAsync(request, new Grpc.Core.Metadata
        {
            { "Authorization", $"Bearer {userContext.AccessToken}" },
            { "X-Tenant", userContext.Tenant.ToString() }
        }, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Deletes the account that was deactivated because nothing was left to it, if it is still that way.
    /// </summary>
    /// <param name="request">The request containing the user identifier.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>Whether the account was deleted.</returns>
    public async Task<DeleteReleasedUserResponse> DeleteReleasedUser(DeleteReleasedUserRequest request, CancellationToken cancellationToken)
    {
        return await client.DeleteReleasedUserAsync(request, new Grpc.Core.Metadata
        {
            { "Authorization", $"Bearer {userContext.AccessToken}" },
            { "X-Tenant", userContext.Tenant.ToString() }
        }, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Gets every role of a user, both the platform ones and those of each tenant.
    /// </summary>
    /// <param name="request">The request containing the user identifier.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>The roles of the user.</returns>
    public async Task<GetUserRolesResponse> GetUserRoles(GetUserRolesRequest request, CancellationToken cancellationToken)
    {
        return await client.GetUserRolesAsync(request, new Grpc.Core.Metadata
        {
            { "Authorization", $"Bearer {userContext.AccessToken}" },
            { "X-Tenant", userContext.Tenant.ToString() }
        }, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Finds the account of a person by email or, if there is none, creates it and joins it to the tenant of the request.
    /// </summary>
    /// <remarks>
    /// Unlike the other calls, it does not read <see cref="IUserContext"/>: it is called from bus consumers and jobs, where
    /// there is no HTTP context and the token would go out empty. <c>X-Tenant</c> is taken from the request, and the server
    /// method does not ask for <c>Authorization</c>.
    /// </remarks>
    /// <param name="request">The person, the identifier for a new account and the tenant.</param>
    /// <param name="cancellationToken">Cancellation token to observe while waiting for the task to complete.</param>
    /// <returns>The account that remains, or the rejection.</returns>
    public async Task<FindOrCreateUserResponse> FindOrCreateUser(FindOrCreateUserRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var headers = new Grpc.Core.Metadata();

        if (!string.IsNullOrWhiteSpace(request.Tenant))
        {
            headers.Add("X-Tenant", request.Tenant);
        }

        return await client.FindOrCreateUserAsync(request, headers, cancellationToken: cancellationToken);
    }
}
