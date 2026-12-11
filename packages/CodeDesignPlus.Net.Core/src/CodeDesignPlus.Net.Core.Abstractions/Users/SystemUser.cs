namespace CodeDesignPlus.Net.Core.Abstractions.Users;

/// <summary>
/// The system user: the author of everything a service writes on its own, without a person asking for it.
/// </summary>
/// <remarks>
/// <para>
/// Event consumers, recurring jobs, seeds and automatic notices sign with this identifier (<c>CreatedBy</c>,
/// <c>UpdatedBy</c>, the sender of a notice). <see cref="Guid.Empty"/> is never an author: it cannot tell "the system
/// did it" apart from "who did it was lost".
/// </para>
/// <para>
/// The value is fixed in every environment and must not change: records already stored carry it, and consumers tell
/// an automatic record from a manual one by comparing its author with it. Products built on the SDK that show the
/// user by name keep the display name on their side and take the identifier from here.
/// </para>
/// <para>
/// It lives in its own namespace on purpose, so that importing <c>CodeDesignPlus.Net.Core.Abstractions</c> does not
/// clash with a product type of the same name.
/// </para>
/// </remarks>
public static class SystemUser
{
    /// <summary>
    /// The identifier of the system user, the same across the platform and in every environment.
    /// </summary>
    public static readonly Guid Id = Guid.Parse("10000000-0000-0000-0000-000000000001");

    /// <summary>
    /// Indicates whether an author is the system user.
    /// </summary>
    /// <param name="userId">The author to check.</param>
    /// <returns><c>true</c> when the system wrote it; <c>false</c> when a person did.</returns>
    public static bool Is(Guid userId) => userId == Id;
}
