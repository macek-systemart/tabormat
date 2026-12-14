using Tabormat.Shared.Enums;

namespace Tabormat.Shared;

/// <summary>
/// Status changes an organizer (or admin) may make to a submitted application (docs/FEATURES.md §5.1). The server
/// enforces them (<c>ApplicationLifecycleService</c>); the organizer UI offers exactly these targets, so a listed action
/// never ends in „nelze změnit“. A parent cancels through a separate path and is not covered here.
/// </summary>
public static class ApplicationStatusTransitions
{
    /// <summary>The answer to a status an organizer cannot ask for (a value outside the enum, or <c>New</c>); one text for the validation of the request and for the service.</summary>
    public const string InvalidTargetMessage =
        "Neplatná hodnota stavu. Povolené hodnoty: Approved, Rejected, PendingCompletion, Cancelled a Waitlisted (jen návrat zamítnutého náhradníka na čekací listinu).";

    private static readonly ApplicationStatus[] None = [];

    private static readonly ApplicationStatus[] Decision =
        [ApplicationStatus.Approved, ApplicationStatus.Rejected, ApplicationStatus.PendingCompletion, ApplicationStatus.Cancelled];

    private static readonly ApplicationStatus[] Reopen =
        [ApplicationStatus.Approved, ApplicationStatus.PendingCompletion];

    private static readonly ApplicationStatus[] CancelOnly = [ApplicationStatus.Cancelled];

    private static readonly ApplicationStatus[] RejectOrCancel = [ApplicationStatus.Rejected, ApplicationStatus.Cancelled];

    private static readonly ApplicationStatus[] BackToWaitlist = [ApplicationStatus.Waitlisted];

    /// <summary>
    /// Targets the organizer may move an application from <paramref name="from"/> to: a new or completed application is
    /// decided or cancelled, a rejected one is reopened (approved or returned to completion), an approved one can only be
    /// cancelled (a child withdraws) and a cancelled one is final. A waitlisted one (D-128) is only rejected or cancelled: it never
    /// goes to a decision about the child before the parent accepts an offered place (<see cref="ParentAcceptsOffer"/>). A rejected one
    /// that was <b>rejected while it waited</b> (<paramref name="rejectedFromWaitlist"/>, D-133) never held a place, so it is not reopened to a decision about the child
    /// either: it can only go back on the waitlist, to the place in the line it had.
    /// </summary>
    public static IReadOnlyList<ApplicationStatus> OrganizerTargets(ApplicationStatus from, bool rejectedFromWaitlist = false) => from switch
    {
        ApplicationStatus.New or ApplicationStatus.PendingCompletion => Decision,
        ApplicationStatus.Rejected => rejectedFromWaitlist ? BackToWaitlist : Reopen,
        ApplicationStatus.Approved => CancelOnly,
        ApplicationStatus.Waitlisted => RejectOrCancel,
        _ => None
    };

    public static bool CanOrganizerTransition(ApplicationStatus from, ApplicationStatus to, bool rejectedFromWaitlist = false) =>
        OrganizerTargets(from, rejectedFromWaitlist).Contains(to);

    /// <summary>
    /// The one way out of the waitlist towards a place (D-128): the parent accepts the place the organizer offered, and the application
    /// becomes <see cref="ApplicationStatus.New"/> (the ordinary flow continues from there). Neither the organizer nor an offer can approve a
    /// waitlisted application directly.
    /// </summary>
    public static bool ParentAcceptsOffer(ApplicationStatus from, ApplicationStatus to) =>
        from == ApplicationStatus.Waitlisted && to == ApplicationStatus.New;
}
