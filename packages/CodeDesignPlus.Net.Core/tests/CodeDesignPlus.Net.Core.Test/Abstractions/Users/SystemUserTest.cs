namespace CodeDesignPlus.Net.Core.Test.Abstractions.Users;

/// <summary>
/// Covers the system user identifier shared by every service.
/// </summary>
public class SystemUserTest
{
    [Fact]
    public void Id_Always_IsTheStoredSystemIdentifier()
    {
        // Arrange
        var expected = Guid.Parse("10000000-0000-0000-0000-000000000001");

        // Act
        var id = SystemUser.Id;

        // Assert
        Assert.Equal(expected, id);
    }

    [Fact]
    public void Is_SystemId_ReturnsTrue()
    {
        // Arrange
        var author = SystemUser.Id;

        // Act
        var result = SystemUser.Is(author);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void Is_EmptyGuid_ReturnsFalse()
    {
        // Arrange
        var author = Guid.Empty;

        // Act
        var result = SystemUser.Is(author);

        // Assert
        Assert.False(result);
    }
}
