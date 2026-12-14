using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// The result of the check of one document: the state, and the last day the document is valid when it can be counted (D-138).
/// </summary>
public readonly record struct DocumentValidity(DocumentValidityState State, DateTime? ValidUntil)
{
    /// <summary>The validity of the type ends before the last day of the event.</summary>
    public bool IsExpired => State == DocumentValidityState.Expired;
}

/// <summary>
/// The one rule of the validity of an uploaded document (D-138, W1): the document is valid when <b>issue date + validity of the type</b> is not before the <b>last day of the event</b>.
/// All dates are calendar days of Europe/Prague: the issue date is a day entered by a person (stored as the Prague day at 00:00 UTC), the last day of the event is the Prague day of the stored
/// end of the event, and months are added as calendar months (29. 2. 2024 plus 24 months is 28. 2. 2026, the way a person counts "two years"). The boundary day is valid: a certificate issued on
/// 13. 7. 2024 with a validity of 24 months is valid on an event that ends on 13. 7. 2026, and not on one that ends a day later.
/// The state is computed whenever it is read, never stored, so a change of the dates of the event or of the validity of the type applies at once to every uploaded document.
/// </summary>
public static class DocumentValidityRules
{
    /// <summary>The oldest issue date accepted: a typing error such as 1.1.0024 would give a nonsense validity.</summary>
    public static readonly DateTime OldestIssueDate = new(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The validity of <paramref name="issuedOn"/> for an event ending on <paramref name="eventEnd"/> (the stored end of the event, any instant of its last day) under the type <paramref name="required"/>.</summary>
    public static DocumentValidity Evaluate(CampRequiredDocument required, DateTime? issuedOn, DateTime eventEnd)
    {
        if (required.ValidityMonths is not { } months)
        {
            return new DocumentValidity(DocumentValidityState.NotApplicable, null);
        }

        if (issuedOn is null)
        {
            return new DocumentValidity(DocumentValidityState.DateMissing, null);
        }

        var validUntil = ValidUntil(issuedOn.Value, months);
        var lastDay = PragueTime.ToPragueDate(eventEnd);
        return new DocumentValidity(validUntil >= lastDay ? DocumentValidityState.Valid : DocumentValidityState.Expired, validUntil);
    }

    /// <summary>The last day the document is valid: the issue date (as a Prague calendar day) plus the months.</summary>
    public static DateTime ValidUntil(DateTime issuedOn, int validityMonths) => PragueTime.ToPragueDate(issuedOn).AddMonths(validityMonths);

    /// <summary>The refusal of an issue date a person cannot have (in the future, or older than <see cref="OldestIssueDate"/>), or null; <paramref name="today"/> is today in Prague.</summary>
    public static string? IssueDateError(DateTime issuedOn, DateTime today)
    {
        var day = PragueTime.ToPragueDate(issuedOn);
        if (day > today)
        {
            return "Datum vystavení nemůže být v budoucnu.";
        }

        return day < OldestIssueDate.Date ? "Datum vystavení je příliš staré." : null;
    }

    /// <summary>
    /// The sentence the parent and the organizer read about an expired document: where its validity ends and when the event does. It carries the words "platnost končí před koncem akce" the
    /// card of the parent and the e-mails of a reminder repeat.
    /// </summary>
    public static string ExpiredDetail(DocumentValidity validity, DateTime eventEnd) =>
        $"Platnost končí {FormatDay(validity.ValidUntil!.Value)}, před koncem akce ({FormatDay(PragueTime.ToPragueDate(eventEnd))}).";

    private static string FormatDay(DateTime day) => day.ToString("d. M. yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
