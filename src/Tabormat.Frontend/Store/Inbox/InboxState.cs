using Fluxor;

namespace Tabormat.Frontend.Store.Inbox;

/// <summary>
/// The number of unread e-mails of the organizer's mailbox (D-101): the badge of the menu item „Pošta“ and the list and the detail
/// of the mailbox read it, and the pages that change what is read (the detail, the list) ask for it again. It belongs to the
/// signed-in organizer, so logging out clears it. Until the first answer comes (or when it never does) there is no badge.
/// </summary>
[FeatureState]
public record InboxState
{
    public int UnreadCount { get; init; }

    /// <summary>The server has answered at least once: <see cref="UnreadCount"/> is its number, not a default.</summary>
    public bool IsLoaded { get; init; }

    public bool IsLoading { get; init; }

    /// <summary>When the last answer came (UTC); the menu does not ask again within <see cref="InboxEffects.MinRefreshInterval"/>.</summary>
    public DateTimeOffset? LoadedAt { get; init; }

    /// <summary>
    /// The address of the list as the organizer last had it (its filters, the page, base-relative, e.g. <c>/organizer/inbox?unread=true</c>):
    /// the detail's way back and where it goes after the e-mail is archived or deleted. Null before the list was opened.
    /// </summary>
    public string? ListUri { get; init; }
}
