using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>A way to get to an event or home from it (D-145): a line, a meeting point, a pick-up at the gate.</summary>
public class TransportOptionResponse
{
    public Guid Id { get; set; }

    public Guid CampId { get; set; }

    public TransportDirection Direction { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Place { get; set; }

    /// <summary>The time of the day of the departure or the meeting.</summary>
    public TimeOnly Time { get; set; }

    /// <summary>How many applications chose it (the organizer sees why an option cannot be deleted); null for a reader who is not the organizer of the event.</summary>
    public int? Chosen { get; set; }
}

public class CreateTransportOptionRequest
{
    public TransportDirection Direction { get; set; } = TransportDirection.Outbound;

    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [StringLength(200)]
    public string? Place { get; set; }

    public TimeOnly Time { get; set; }
}

public class UpdateTransportOptionRequest
{
    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [StringLength(200)]
    public string? Place { get; set; }

    public TimeOnly Time { get; set; }
}

/// <summary>An adult the parent allows to collect the child (D-145). Personal data of an adult: only the organizer of the event and the owner parent read it.</summary>
public class AuthorizedPersonDto
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The relationship in the parent's own words (grandmother, aunt, neighbour).</summary>
    public string Relationship { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;
}

/// <summary>The transport and the handover of the child of an application (D-145, D-146).</summary>
public class ApplicationLogisticsResponse
{
    public Guid ApplicationId { get; set; }

    /// <summary>The event offers options of transport, so the choice is asked for (and a missing one is a gap of the readiness).</summary>
    public bool CampOffersTransport { get; set; }

    public Guid? OutboundOptionId { get; set; }

    public bool OutboundOwnTransport { get; set; }

    public Guid? ReturnOptionId { get; set; }

    public bool ReturnOwnTransport { get; set; }

    [SensitiveData]
    public string? Note { get; set; }

    public EarlyPickupStatus EarlyPickupStatus { get; set; }

    /// <summary>The calendar day of the earlier collection (the day at 00:00 UTC).</summary>
    public DateTime? EarlyPickupDate { get; set; }

    public TimeOnly? EarlyPickupTime { get; set; }

    [SensitiveData]
    public string? EarlyPickupReason { get; set; }

    public DateTime? EarlyPickupRequestedAt { get; set; }

    public List<AuthorizedPersonDto> AuthorizedPersons { get; set; } = [];

    public bool SelfDepartureConsent { get; set; }

    public DateTime? SelfDepartureConsentAt { get; set; }

    /// <summary>The version of the organizer's text the parent agreed to (0 = no consent); <see cref="SelfDepartureCurrentVersion"/> is the present one.</summary>
    public int SelfDepartureConsentVersion { get; set; }

    /// <summary>The wording the parent agreed to (null without a consent and for a consent from before the texts of the organizer).</summary>
    public string? SelfDepartureConsentGivenText { get; set; }

    /// <summary>The organizer's present text of the consent, shown whole where the parent agrees; null while the organizer has written none (no consent can be given then).</summary>
    public string? SelfDepartureText { get; set; }

    /// <summary>The version of <see cref="SelfDepartureText"/>; a new consent names it.</summary>
    public int SelfDepartureCurrentVersion { get; set; }

    /// <summary>The child is a minor at the end of the event (only then the consent can be given); also true while the child is not filled in. Null when the application has no date of birth.</summary>
    public bool? ChildIsMinor { get; set; }

    /// <summary>The parent may change it now (a draft, a completion, or a sent application before the deadline of the event).</summary>
    public bool CanEdit { get; set; }

    /// <summary>The parent may ask for an earlier collection now (a sent application of a running event, until the end of the event).</summary>
    public bool CanRequestEarlyPickup { get; set; }
}

/// <summary>
/// What the parent saves of the transport and the handover. The organizer (D-145) sends only the choice of the options and the own transport: the note, the adults and the consent are the
/// parent's own words and act, so a request of the organizer that carries them is refused.
/// </summary>
public class UpdateApplicationLogisticsRequest
{
    public Guid? DraftProfileId { get; set; }

    public Guid? OutboundOptionId { get; set; }

    public bool OutboundOwnTransport { get; set; }

    public Guid? ReturnOptionId { get; set; }

    public bool ReturnOwnTransport { get; set; }

    [StringLength(500)]
    public string? Note { get; set; }

    public List<AuthorizedPersonDto> AuthorizedPersons { get; set; } = [];

    /// <summary>The parent agrees that the child leaves without an adult (a minor only); the version below says which text he read.</summary>
    public bool SelfDepartureConsent { get; set; }

    public int SelfDepartureConsentVersion { get; set; }
}

public class RequestEarlyPickupRequest
{
    /// <summary>The calendar day of the collection, within the days of the event.</summary>
    public DateTime Date { get; set; }

    public TimeOnly Time { get; set; }

    [StringLength(300)]
    public string? Reason { get; set; }
}
