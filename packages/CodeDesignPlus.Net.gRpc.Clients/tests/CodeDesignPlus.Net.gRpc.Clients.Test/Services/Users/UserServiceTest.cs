using System;
using CodeDesignPlus.Net.gRpc.Clients.Services.User;
using CodeDesignPlus.Net.gRpc.Clients.Services.Users;
using CodeDesignPlus.Net.Security.Abstractions;
using CodeDesignPlus.Net.xUnit.Extensions;
using Moq;

namespace CodeDesignPlus.Net.gRpc.Clients.Test.Services.Users;

public class UserServiceTest
{
    [Fact]
    public async Task AddTenantToUser_ShouldAddTenant_WhenCalledWithValidRequest()
    {
        // Arrange
        var userContextMock = new Mock<IUserContext>();
        userContextMock.Setup(uc => uc.AccessToken).Returns("test-access-token");
        userContextMock.Setup(uc => uc.Tenant).Returns(Guid.NewGuid());

        var mockCall = GrpcUtil.CreateAsyncUnaryCall(new Google.Protobuf.WellKnownTypes.Empty());

        var mockClient = new Mock<gRpc.Clients.Services.User.Users.UsersClient>();
        mockClient
            .Setup(m => m.AddTenantToUserAsync(It.IsAny<AddTenantRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None))
            .Returns(mockCall);

        var userService = new UserService(mockClient.Object, userContextMock.Object);
        var request = new AddTenantRequest
        {
            Id = Guid.NewGuid().ToString(),
            Tenant = new Clients.Services.User.Tenant()
            {
                Id = Guid.NewGuid().ToString(),
                Name = "Test Tenant"
            }
        };

        // Act
        await userService.AddTenantToUser(request, CancellationToken.None);

        // Assert
        mockClient.Verify(m => m.AddTenantToUserAsync(It.IsAny<AddTenantRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task AddGroupToUser_ShouldAddGroup_WhenCalledWithValidRequest()
    {
        // Arrange
        var userContextMock = new Mock<IUserContext>();
        userContextMock.Setup(uc => uc.AccessToken).Returns("test-access-token");
        userContextMock.Setup(uc => uc.Tenant).Returns(Guid.NewGuid());

        var mockCall = GrpcUtil.CreateAsyncUnaryCall(new Google.Protobuf.WellKnownTypes.Empty());

        var mockClient = new Mock<gRpc.Clients.Services.User.Users.UsersClient>();
        mockClient
            .Setup(m => m.AddGroupToUserAsync(It.IsAny<AddGroupRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None))
            .Returns(mockCall);

        var userService = new UserService(mockClient.Object, userContextMock.Object);
        var request = new AddGroupRequest
        {
            Id = Guid.NewGuid().ToString(),
            Role = "administrator"
        };

        // Act
        await userService.AddGroupToUser(request, CancellationToken.None);

        // Assert
        mockClient.Verify(m => m.AddGroupToUserAsync(It.IsAny<AddGroupRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task RemoveGroupFromUser_ShouldRemoveGroup_WhenCalledWithValidRequest()
    {
        // Arrange
        var userContextMock = new Mock<IUserContext>();
        userContextMock.Setup(uc => uc.AccessToken).Returns("test-access-token");
        userContextMock.Setup(uc => uc.Tenant).Returns(Guid.NewGuid());

        var mockCall = GrpcUtil.CreateAsyncUnaryCall(new Google.Protobuf.WellKnownTypes.Empty());

        var mockClient = new Mock<gRpc.Clients.Services.User.Users.UsersClient>();
        mockClient
            .Setup(m => m.RemoveGroupFromUserAsync(It.IsAny<RemoveGroupRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None))
            .Returns(mockCall);

        var userService = new UserService(mockClient.Object, userContextMock.Object);
        var request = new RemoveGroupRequest
        {
            Id = Guid.NewGuid().ToString(),
            Role = "administrator"
        };

        // Act
        await userService.RemoveGroupFromUser(request, CancellationToken.None);

        // Assert
        mockClient.Verify(m => m.RemoveGroupFromUserAsync(It.IsAny<RemoveGroupRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None), Times.Once);
    }
    [Fact]
    public async Task DeleteReleasedUser_ValidRequest_ReturnsTheServerAnswer()
    {
        // Arrange
        var userContextMock = new Mock<IUserContext>();
        userContextMock.Setup(uc => uc.AccessToken).Returns("test-access-token");
        userContextMock.Setup(uc => uc.Tenant).Returns(Guid.NewGuid());

        var mockCall = GrpcUtil.CreateAsyncUnaryCall(new DeleteReleasedUserResponse { Deleted = true });

        var mockClient = new Mock<gRpc.Clients.Services.User.Users.UsersClient>();
        mockClient
            .Setup(m => m.DeleteReleasedUserAsync(It.IsAny<DeleteReleasedUserRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None))
            .Returns(mockCall);

        var userService = new UserService(mockClient.Object, userContextMock.Object);

        // Act
        var response = await userService.DeleteReleasedUser(new DeleteReleasedUserRequest { Id = Guid.NewGuid().ToString() }, CancellationToken.None);

        // Assert
        Assert.True(response.Deleted);
    }

    [Fact]
    public void RemoveGroupRequest_KeepAccountNotSet_DefaultsToDeletingTheAccount()
    {
        // Act
        var request = new RemoveGroupRequest { Id = Guid.NewGuid().ToString(), Role = Guid.NewGuid().ToString(), Tenant = Guid.NewGuid().ToString() };

        // Assert
        Assert.False(request.KeepAccount);
    }

    [Fact]
    public async Task FindOrCreateUser_FromAWorker_SendsTheTenantOfTheRequestWithoutToken()
    {
        // Arrange
        var tenant = Guid.NewGuid().ToString();
        Grpc.Core.Metadata? headers = null;
        var userContextMock = new Mock<IUserContext>(MockBehavior.Strict);
        var mockClient = new Mock<gRpc.Clients.Services.User.Users.UsersClient>();
        mockClient
            .Setup(m => m.FindOrCreateUserAsync(It.IsAny<FindOrCreateUserRequest>(), It.IsAny<Grpc.Core.Metadata>(), It.IsAny<DateTime?>(), CancellationToken.None))
            .Callback<FindOrCreateUserRequest, Grpc.Core.Metadata, DateTime?, CancellationToken>((_, metadata, _, _) => headers = metadata)
            .Returns(GrpcUtil.CreateAsyncUnaryCall(new FindOrCreateUserResponse { UserId = Guid.NewGuid().ToString(), Reused = true }));

        var userService = new UserService(mockClient.Object, userContextMock.Object);

        // Act
        var response = await userService.FindOrCreateUser(new FindOrCreateUserRequest { Id = Guid.NewGuid().ToString(), Tenant = tenant }, CancellationToken.None);

        // Assert
        Assert.Equal((true, tenant, null), (response.Reused, headers!.GetValue("x-tenant"), headers.Get("authorization")));
    }
}
