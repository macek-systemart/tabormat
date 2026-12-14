using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// The transport and the handover of the child of an application (D-145): the option for the way there and for the way back (or the own transport), a note, a request to collect the child
/// earlier, the adults who may collect the child, and the consent of the parent to leave without an accompanying adult (a legal act of the parent, D-146). One row per application, made when
/// the parent saves something of it. The parent changes it until the deadline of the event (D-143); the organizer at any time.
/// </summary>
public class ApplicationLogistics
{
    public const int NoteMaxLength = 500;

    public const int EarlyPickupReasonMaxLength = 300;

    /// <summary>How many adults a parent may name for the collection.</summary>
    public const int MaxAuthorizedPersons = Tabormat.Shared.ApplicationLogisticsLimits.MaxPersons;

    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public Guid? OutboundOptionId { get; set; }

    /// <summary>The child travels there on its own account (the parent drives it); mutually exclusive with <see cref="OutboundOptionId"/>.</summary>
    public bool OutboundOwnTransport { get; set; }

    public Guid? ReturnOptionId { get; set; }

    public bool ReturnOwnTransport { get; set; }

    public string? Note { get; set; }

    public EarlyPickupStatus EarlyPickupStatus { get; set; } = EarlyPickupStatus.None;

    /// <summary>The calendar day of the earlier collection (stored as the day at 00:00 UTC, as every calendar date).</summary>
    public DateTime? EarlyPickupDate { get; set; }

    public TimeOnly? EarlyPickupTime { get; set; }

    public string? EarlyPickupReason { get; set; }

    public DateTime? EarlyPickupRequestedAt { get; set; }

    public DateTime? EarlyPickupDecidedAt { get; set; }

    public Guid? EarlyPickupDecidedByUserId { get; set; }

    /// <summary>The parent agrees that the child leaves without an adult (D-146). Only a minor has it; it is given by the parent in the app only: no tool of an AI assistant gives, changes or withdraws it (D-147, B-517).</summary>
    public bool SelfDepartureConsent { get; set; }

    public DateTime? SelfDepartureConsentAt { get; set; }

    /// <summary>The version of the organizer's text of the consent the parent saw (<see cref="OrganizerConsentTexts.SelfDepartureVersion"/>); 0 where there is none.</summary>
    public int SelfDepartureConsentVersion { get; set; }

    /// <summary>The wording the parent agreed to, kept with the consent: the organizer may change its text later. Null without a consent and for a consent from before the texts of the organizer.</summary>
    public string? SelfDepartureConsentText { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Application Application { get; set; } = null!;

    public CampTransportOption? OutboundOption { get; set; }

    public CampTransportOption? ReturnOption { get; set; }

    public ICollection<AuthorizedPickupPerson> AuthorizedPersons { get; set; } = new List<AuthorizedPickupPerson>();
}
