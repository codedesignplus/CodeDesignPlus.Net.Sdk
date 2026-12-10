using CodeDesignPlus.Net.Logger.Options;
using CodeDesignPlus.Net.xUnit.Extensions;

namespace CodeDesignPlus.Net.Logger.Test.Options;

public class LoggerOptionsTest
{
    [Fact]
    public void LoggerOptions_DefaultValues_Valid()
    {
        // Arrange
        var options = new LoggerOptions()
        {
        };

        // Act
        var results = options.Validate();

        // Assert
        Assert.Empty(results);
    }

    [Fact]
    public void LoggerOptions_InvalidValues_Invalid()
    {
        // Arrange
        var options = new LoggerOptions()
        {
            Enable = true,
            OTelEndpoint = "InvalidUrl"
        };

        // Act
        var results = options.Validate();

        // Assert
        Assert.NotEmpty(results);
    }

    [Fact]
    public void LoggerOptions_DefaultBatchSizeLimit_Is200()
    {
        // Arrange
        var options = new LoggerOptions();

        // Assert
        Assert.Equal(200, options.BatchSizeLimit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void LoggerOptions_BatchSizeLimitOutOfRange_Invalid(int batchSizeLimit)
    {
        // Arrange
        var options = new LoggerOptions()
        {
            Enable = true,
            OTelEndpoint = "https://localhost:4317",
            BatchSizeLimit = batchSizeLimit
        };

        // Act
        var results = options.Validate();

        // Assert
        Assert.Contains(results, result => result.MemberNames.Contains(nameof(LoggerOptions.BatchSizeLimit)));
    }

    [Fact]
    public void LoggerOptions_ValidValues_Valid()
    {
        // Arrange
        var options = new LoggerOptions()
        {
            Enable = true,
            OTelEndpoint = "https://localhost:4317"
        };

        // Act
        var results = options.Validate();

        // Assert
        Assert.Empty(results);
    }
}
