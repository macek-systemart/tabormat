using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// When a document of the parent from an earlier application may be used again for a required document of another event (D-140, W1). Three questions and one deliberate limit:
/// <list type="bullet">
/// <item>the <b>same child</b>: first name, last name (not case sensitive, spaces around and inside collapsed) and the date of birth; the parent account is checked by the service (a document of
/// another account is never a candidate), the name and the date only keep a sibling's certificate from being offered;</item>
/// <item>the <b>same type</b>: the types of events are separate rows, so there is nothing to link; the kind of the document (<see cref="DocumentType.ZdravotniPosudek"/>) decides, and a document of
/// the generic kind <see cref="DocumentType.Jine"/> only goes with a type of the same name;</item>
/// <item>it has to be <b>valid for the new event</b> by the rules of the new type (<see cref="DocumentValidityRules"/>), and have a date when the new type asks for one;</item>
/// <item>the limit: whether the paper is right for the child is decided by the organizer at the review of the copy, as of every new document.</item>
/// </list>
/// </summary>
public static class DocumentReuseRules
{
    /// <summary>The same child by the data the parent gave: the names compare without regard to case and to spaces, the date of birth as a Prague calendar day. Without a date of birth on either side nobody knows, so it is not the same child.</summary>
    public static bool SameChild(string firstName, string lastName, DateTime? dateOfBirth, ChildInfo other) =>
        dateOfBirth is { } born
        && other.DateOfBirth is { } otherBorn
        && SameName(firstName, other.FirstName)
        && SameName(lastName, other.LastName)
        && PragueTime.ToPragueDate(born) == PragueTime.ToPragueDate(otherBorn);

    /// <summary>The same type of document: the same kind, and for the generic kind also the same name.</summary>
    public static bool SameType(CampRequiredDocument source, CampRequiredDocument target) =>
        source.DocumentType == target.DocumentType
        && (target.DocumentType != DocumentType.Jine || SameName(source.Name, target.Name));

    /// <summary>
    /// Why <paramref name="source"/> cannot be used for <paramref name="target"/> at an event that ends on <paramref name="eventEnd"/>, or null when it can. The sentence is shown to the parent.
    /// </summary>
    public static string? Refusal(ApplicationDocument source, CampRequiredDocument target, DateTime eventEnd)
    {
        if (source.Status == ApplicationDocumentStatus.Rejected)
        {
            return "Pořadatel tento dokument zamítl, nelze ho použít znovu.";
        }

        if (!SameType(source.RequiredDocument, target))
        {
            return "Dokument je jiného druhu než požadovaný.";
        }

        var extension = DocumentFileTypes.Normalize(Path.GetExtension(source.FileName));
        if (!target.AllowedFileTypes.Select(DocumentFileTypes.Normalize).Contains(extension))
        {
            return $"Typ souboru '{extension}' není u tohoto dokumentu povolen.";
        }

        if (source.IssuedOn is null && (target.RequiresIssueDate || target.ValidityMonths is not null))
        {
            return "Dokument nemá datum vystavení, které tento dokument vyžaduje.";
        }

        var validity = DocumentValidityRules.Evaluate(target, source.IssuedOn, eventEnd);
        return validity.IsExpired ? DocumentValidityRules.ExpiredDetail(validity, eventEnd) : null;
    }

    private static bool SameName(string a, string b) => string.Equals(Collapse(a), Collapse(b), StringComparison.OrdinalIgnoreCase);

    private static string Collapse(string value) => string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
