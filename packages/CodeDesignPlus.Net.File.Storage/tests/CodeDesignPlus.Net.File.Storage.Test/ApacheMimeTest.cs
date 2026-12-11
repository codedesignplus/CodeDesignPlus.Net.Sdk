namespace CodeDesignPlus.Net.File.Storage.Test;

public class ApacheMimeTest
{

    [Fact]
    public void ApacheMimes_Loaded_IsNotEmpty()
    {
        // Act
        var result = ApacheMime.ApacheMimes.Count;

        // Assert
        Assert.True(result > 0);
    }

    /// <summary>
    /// An extension belongs to a single MIME type, as in the Apache <c>mime.types</c> the catalog comes from: the content
    /// type of a file is the first entry that lists its extension, so an extension listed twice resolves to whichever comes
    /// first. <c>.xml</c> was listed by Atom and RSS before <c>application/xml</c>, and every electronic invoice was stored
    /// and attached as <c>application/atom+xml</c> (Kappali pendings/661).
    /// </summary>
    [Fact]
    public void ApacheMimes_EachExtension_IsListedByASingleMimeType()
    {
        // Act
        var repeated = ApacheMime.ApacheMimes
            .SelectMany(mime => mime.Extension
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(extension => (Extension: extension.ToLowerInvariant(), mime.MimeType)))
            .GroupBy(entry => entry.Extension)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(entry => entry.MimeType))}")
            .ToList();

        // Assert
        Assert.Empty(repeated);
    }
}
