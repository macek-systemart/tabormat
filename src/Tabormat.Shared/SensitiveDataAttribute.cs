namespace Tabormat.Shared;

/// <summary>
/// The property of an answer is sensitive data of a child or a parent: a birth number, the health and the insurer, an answer the organizer marked as sensitive, a note of the parent, an address of a
/// representative. A key of the REST API without the sensitive data gets the answer without it, and the answer says which properties are missing (<c>hiddenFields</c>). A person in the application always gets it.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SensitiveDataAttribute : Attribute
{
    /// <summary>The name of the boolean property of the same object that says whether this value is sensitive (an answer to a question is only when the question is); null = always.</summary>
    public string? When { get; init; }
}
