using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>An offer of a place to a waiting application (D-129): the state, when it was made and until when the place is reserved.</summary>
public class WaitlistOfferResponse
{
    public Guid OfferId { get; set; }
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public WaitlistOfferStatus Status { get; set; }
    public DateTime OfferedAt { get; set; }

    /// <summary>The last moment the parent can accept; the place is reserved until then.</summary>
    public DateTime ExpiresAt { get; set; }
}

/// <summary>What happened to the application and to the offer after the parent answered it (D-129).</summary>
public class WaitlistOfferAnswerResponse
{
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }

    /// <summary>The application after the answer: <see cref="ApplicationStatus.New"/> when the place was accepted, still <see cref="ApplicationStatus.Waitlisted"/> when it was declined.</summary>
    public ApplicationStatus Status { get; set; }
    public WaitlistOfferStatus OfferStatus { get; set; }
}

/// <summary>One waiting application in the organizer's list of the event (D-128, D-129).</summary>
public class WaitlistEntryResponse
{
    public Guid ApplicationId { get; set; }

    /// <summary>The place in the line (1 is first): computed from the time of the submission, never stored, so it moves forward when someone ahead leaves.</summary>
    public int Position { get; set; }
    public string? ChildFirstName { get; set; }
    public string? ChildLastName { get; set; }
    public int? Age { get; set; }

    /// <summary>The primary guardian as the organizer reads it in the participants; null while it is not stored.</summary>
    public string? GuardianName { get; set; }
    public string? ParentEmail { get; set; }
    public string? ParentPhone { get; set; }
    public DateTime SubmittedAt { get; set; }

    /// <summary>The latest offer of a place to this application (any state), null when none was made.</summary>
    public WaitlistOfferResponse? Offer { get; set; }
}

/// <summary>The waitlist of an event for the organizer: where the event stands and one page of the waiting applications in the order of the line.</summary>
public class WaitlistResponse
{
    public Guid CampId { get; set; }
    public int Capacity { get; set; }

    /// <summary>Places taken by the applications that hold one and by the offers that are open (an open offer holds its place, D-129).</summary>
    public int OccupiedPlaces { get; set; }

    /// <summary>Places that can be offered now: capacity minus <see cref="OccupiedPlaces"/>, at least 0.</summary>
    public int FreePlaces { get; set; }
    public bool AllowWaitlist { get; set; }
    public int WaitlistOfferDays { get; set; }
    public List<WaitlistEntryResponse> Items { get; set; } = [];
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
}
