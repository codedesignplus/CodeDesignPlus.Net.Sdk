namespace CodeDesignPlus.Net.Mongo.Abstractions.Options;

/// <summary>
/// Represents the <c>Mongo:Diagnostic</c> options: whether the MongoDB driver traces the operations of the client and
/// whether the spans carry the command that was sent.
/// </summary>
/// <remarks>
/// The driver (3.x) emits the spans with the source <c>MongoDB.Driver</c>; <c>CodeDesignPlus.Net.Observability</c>
/// exports them when <c>Observability:Trace:CodeDesignPlusSdk</c> is on and drops the ones of background polling that
/// hang from no trace (Kappali pendings/748).
/// </remarks>
public class MongoDiagnosticOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether the client traces its operations. Defaults to <see langword="false"/>.
    /// </summary>
    public bool Enable { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether each command span carries the command text (<c>db.query.text</c>).
    /// Defaults to <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// The text includes the filter values, so it can carry personal data (names, document numbers, emails) to the
    /// telemetry backend, and it makes every span heavier.
    /// </remarks>
    public bool EnableCommandText { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of characters of the command text kept on a span when
    /// <see cref="EnableCommandText"/> is on. Defaults to 1024.
    /// </summary>
    [Range(1, 65_536)]
    public int CommandTextMaxLength { get; set; } = 1024;

    /// <summary>
    /// Builds the tracing options of the driver from these options.
    /// </summary>
    /// <returns>The <see cref="MongoDB.Driver.Core.Configuration.TracingOptions"/> to set on <see cref="MongoClientSettings.TracingOptions"/>.</returns>
    public MongoDB.Driver.Core.Configuration.TracingOptions ToTracingOptions() => new()
    {
        Disabled = !this.Enable,
        QueryTextMaxLength = this.Enable && this.EnableCommandText ? this.CommandTextMaxLength : 0
    };
}
