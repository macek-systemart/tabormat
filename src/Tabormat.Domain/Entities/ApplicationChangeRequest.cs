using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// A request of a parent to correct the core of a sent application (D-144): the name of the child, the date of birth, the birth number and the health insurance company. The parent cannot
/// write these after sending, so he asks; the organizer approves (the values go to the application) or rejects (nothing changes). A value is set only for the fields the parent wants to change.
/// <para>
/// The birth number is held here and nowhere else (not in the history, not in an e-mail, not in a log): once the request is decided the number is cleared from the row
/// (<see cref="BirthNumber"/> becomes null and <see cref="BirthNumberRequested"/> stays), so a rejected number is not kept and an approved one lives only in the application.
/// </para>
/// </summary>
public class ApplicationChangeRequest
{
    public const int NoteMaxLength = 500;

    public const int DecisionNoteMaxLength = 500;

    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public Guid RequestedByUserId { get; set; }

    public ChangeRequestStatus Status { get; set; } = ChangeRequestStatus.Pending;

    /// <summary>The words of the parent: what is wrong and why.</summary>
    public string? Note { get; set; }

    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public DateTime? DateOfBirth { get; set; }

    /// <summary>The new birth number while the request waits; cleared by the decision (see the class).</summary>
    public string? BirthNumber { get; set; }

    /// <summary>The request asks for a new birth number (kept after <see cref="BirthNumber"/> is cleared, so the history can say "rodné číslo: změněno").</summary>
    public bool BirthNumberRequested { get; set; }

    public Guid? HealthInsuranceCompanyId { get; set; }

    public string? HealthInsuranceCompanyOther { get; set; }

    /// <summary>The request asks for another health insurance company (an id from the list, or a name in <see cref="HealthInsuranceCompanyOther"/>).</summary>
    public bool HealthInsuranceRequested { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? DecidedAt { get; set; }

    public Guid? DecidedByUserId { get; set; }

    /// <summary>The words of the organizer with a rejection (the parent reads them in the e-mail and in the application).</summary>
    public string? DecisionNote { get; set; }

    public Application Application { get; set; } = null!;
}
