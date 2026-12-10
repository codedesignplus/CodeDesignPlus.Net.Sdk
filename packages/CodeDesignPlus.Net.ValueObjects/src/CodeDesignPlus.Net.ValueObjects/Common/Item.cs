namespace CodeDesignPlus.Net.ValueObjects.Common;

/// <summary>
/// A reference to a record of another service: its identifier and the value it is shown with.
/// </summary>
/// <remarks>
/// The value is a copy taken when the reference was made, so the record can be shown without asking the service that
/// owns it.
/// </remarks>
/// <typeparam name="TValue">The type of the value associated with the item.</typeparam>
/// <param name="Id">The identifier of the record. <example>3fa85f64-5717-4562-b3fc-2c963f66afa6</example></param>
/// <param name="Value">The value the record is shown with. <example>Tower 1 - 101</example></param>
public record Item<TValue>(Guid Id, TValue Value);