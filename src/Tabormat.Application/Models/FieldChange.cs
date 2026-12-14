using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

/// <summary>
/// One change of one field of a sent application, as a service that makes it reports it to the history (D-144). <paramref name="HideValues"/> is true for a field whose values the history
/// never keeps (the birth number, the health insurance company, a health field, a question marked sensitive, a free text): the row says only that the field changed, and the values are
/// dropped here, before they could reach a row, a log or an e-mail.
/// </summary>
public sealed record FieldChange(string Key, string Label, string? OldValue, string? NewValue, bool HideValues = false)
{
    /// <summary>A value as the history compares it: trimmed, and an empty text is no value.</summary>
    public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Whether the field really changed (a save that sends the same value leaves no row).</summary>
    public bool IsChange => !string.Equals(Normalize(OldValue), Normalize(NewValue), StringComparison.Ordinal);
}

/// <summary>The rows one save added to the history, and how the organizer wants to be told about them (the caller tells him after its own save, when the rows exist).</summary>
public sealed record ChangeBatch(IReadOnlyList<ApplicationChangeLog> Rows, ChangeNotificationMode Mode)
{
    public static ChangeBatch Empty { get; } = new([], ChangeNotificationMode.Off);

    public bool HasChanges => Rows.Count > 0;
}
