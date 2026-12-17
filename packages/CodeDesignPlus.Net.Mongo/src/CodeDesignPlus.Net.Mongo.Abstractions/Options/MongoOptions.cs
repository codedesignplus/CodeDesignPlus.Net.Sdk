using System.Security.Authentication;

namespace CodeDesignPlus.Net.Mongo.Abstractions.Options;

/// <summary>
/// Represents the options for configuring MongoDB.
/// </summary>
public class MongoOptions : IValidatableObject
{
    /// <summary>
    /// The name of the section used in the configuration.
    /// </summary>
    public static readonly string Section = "Mongo";

    /// <summary>
    /// Gets or sets a value indicating whether MongoDB is enabled.
    /// </summary>
    public bool Enable { get; set; }
    /// <summary>
    /// Gets or sets a value indicating whether to register the health check.
    /// </summary>
    public bool RegisterHealthCheck { get; set; } = true;

    /// <summary>
    /// Gets or sets the connection string for MongoDB.
    /// </summary>
    [Required]
    public string ConnectionString { get; set; }

    /// <summary>
    /// Gets or sets the name of the MongoDB database.
    /// </summary>
    [Required]
    public string Database { get; set; }
    /// <summary>
    /// Gets or sets the SSL protocols to use when connecting to MongoDB.
    /// </summary>
    public SslProtocols SslProtocols { get; set; } = SslProtocols.Tls12 | SslProtocols.Tls13;

    /// <summary>
    /// Gets or sets a value indicating whether to register automatic repositories.
    /// </summary>
    public bool RegisterAutomaticRepositories { get; set; } = true;

    /// <summary>
    /// Gets or sets how many times <c>UpdateWithRetryAsync</c> reads, reapplies and saves a versioned aggregate before
    /// giving up with a concurrency conflict, when the caller does not pass its own limit.
    /// </summary>
    /// <remarks>
    /// Sized for the concurrency of one subscription across replicas (a handful of writers on the same document). When
    /// it runs out the conflict escapes and the message bus retries the whole message, so a low value is not data loss.
    /// </remarks>
    [Range(1, 100)]
    public int ConcurrencyMaxAttempts { get; set; } = 10;

    /// <summary>
    /// Gets or sets the upper bound, in milliseconds, of the random wait before the first retry of a conflicting write.
    /// It grows linearly with each attempt; 0 retries immediately.
    /// </summary>
    [Range(0, 10_000)]
    public int ConcurrencyRetryDelayMilliseconds { get; set; } = 25;

    /// <summary>
    /// Gets or sets the server that answers the connection string (<c>Mongo:Engine</c>). Defaults to <see cref="MongoEngine.MongoDb"/>.
    /// </summary>
    /// <remarks>
    /// Azure DocumentDB returns, on an unsorted find without limit that needs a <c>getMore</c> and filters an index on the
    /// fly, the last documents of the first batch again (Kappali pendings/621: 157 rows for 154 ids). With
    /// <see cref="MongoEngine.AzureDocumentDb"/> every find without its own order is sorted by <c>_id</c> and the sorted
    /// ones get <c>_id</c> as the last tie-breaker; with <see cref="MongoEngine.MongoDb"/> nothing changes. Aggregations
    /// are left as the caller wrote them.
    /// </remarks>
    public MongoEngine Engine { get; set; } = MongoEngine.MongoDb;

    /// <summary>
    /// Gets or sets whether the driver traces the operations of the client (<c>Mongo:Diagnostic</c>). Off by default.
    /// </summary>
    public MongoDiagnosticOptions Diagnostic { get; set; } = new();

    /// <summary>
    /// Validates the properties of the MongoOptions.
    /// </summary>
    /// <param name="validationContext">The context information about the validation operation.</param>
    /// <returns>A collection of validation results.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var results = new List<ValidationResult>();

        if (this.Enable)
        {
            Validator.TryValidateProperty(
                this.Database,
                new ValidationContext(this, null, null) { MemberName = nameof(this.Database) },
                results
            );

            Validator.TryValidateProperty(
                this.ConnectionString,
                new ValidationContext(this, null, null) { MemberName = nameof(this.ConnectionString) },
                results
            );
        }

        Validator.TryValidateProperty(
            this.ConcurrencyMaxAttempts,
            new ValidationContext(this, null, null) { MemberName = nameof(this.ConcurrencyMaxAttempts) },
            results
        );

        Validator.TryValidateProperty(
            this.ConcurrencyRetryDelayMilliseconds,
            new ValidationContext(this, null, null) { MemberName = nameof(this.ConcurrencyRetryDelayMilliseconds) },
            results
        );

        if (this.Diagnostic is not null)
        {
            Validator.TryValidateObject(this.Diagnostic, new ValidationContext(this.Diagnostic, null, null), results, validateAllProperties: true);
        }

        if (!Enum.IsDefined(this.Engine))
        {
            results.Add(new ValidationResult($"The {nameof(this.Engine)} field is not a known engine.", [nameof(this.Engine)]));
        }

        return results;
    }
}
