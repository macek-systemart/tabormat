namespace Tabormat.Frontend.Store.Inbox;

/// <summary>
/// The number of unread e-mails should be read from the server. <paramref name="Force"/> is for a change the organizer has just made
/// (read, archived, deleted): it asks at once, the plain request (a page was opened) is skipped while the last answer is fresh.
/// </summary>
public record InboxUnreadCountRequestedAction(bool Force = false);

public record InboxUnreadCountLoadingAction;

public record InboxUnreadCountLoadedAction(int UnreadCount, DateTimeOffset LoadedAt);

/// <summary>The number did not come: the badge keeps what it showed (no toast; it is a convenience).</summary>
public record InboxUnreadCountFailedAction;

/// <summary>The list of the mailbox is shown at this address (base-relative, with its filters): the detail comes back to it.</summary>
public record InboxListOpenedAction(string ListUri);
