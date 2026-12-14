using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>The state of an offer of a place to a waitlisted application (D-129).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WaitlistOfferStatus>))]
public enum WaitlistOfferStatus
{
    /// <summary>The offer is open: it holds a place until it is answered, withdrawn or until <c>ExpiresAt</c>.</summary>
    Pending,

    /// <summary>The parent accepted the place; the application became <see cref="ApplicationStatus.New"/>.</summary>
    Accepted,

    /// <summary>The parent declined the place; the application stays on the waitlist.</summary>
    Declined,

    /// <summary>The parent did not answer in time (set by the background service; a late answer sets it too).</summary>
    Expired,

    /// <summary>Nobody answered: the application left the waitlist (the parent or the organizer cancelled it, the organizer rejected it).</summary>
    Cancelled
}
