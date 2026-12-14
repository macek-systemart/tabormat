using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// What a parent may change in an application, and until when (D-143), in one place that the services of the child, the guardians, the answers, the consents, the transport and the
/// handover all ask. The deadline is a Prague calendar day, inclusive: a parent changes the application through the whole day of the deadline, whatever the time zone of his browser.
/// </summary>
public static class ParentEditWindow
{
    /// <summary>How many days before the start of the event the default deadline falls.</summary>
    public const int DefaultDaysBeforeStart = 3;

    public const string DeadlinePassedError = "Uzávěrka změn pro rodiče už uplynula. Změnu napište pořadateli.";

    public const string ClosedStatusError = "V tomto stavu přihlášky už rodič údaje nemění. Změnu napište pořadateli.";

    /// <summary>The last Prague calendar day on which a parent changes a sent application of the event: the day the organizer set, else three days before the start.</summary>
    public static DateTime DeadlineDay(Camp camp) =>
        camp.ParentEditDeadline is { } set
            ? PragueTime.ToPragueDate(set)
            : PragueTime.ToPragueDate(camp.StartDate).AddDays(-DefaultDaysBeforeStart);

    /// <summary>Whether the deadline of the event has not passed at <paramref name="nowUtc"/> (the Prague day of the instant is not after the deadline day).</summary>
    public static bool IsOpen(Camp camp, DateTime nowUtc) => PragueTime.ToPragueDate(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)) <= DeadlineDay(camp);

    /// <summary>
    /// What the parent may change now. A draft and an application the organizer returned for completion are the parent's whole (<see cref="ApplicationEditMode.Full"/>; the deadline does not bind the
    /// completion the organizer asked for). A sent application that waits (<c>New</c>) or is approved is open to the changes of <see cref="ApplicationEditMode.AfterSubmit"/> until the deadline.
    /// Every other status, a status the server learns later (a waiting list) included, is <see cref="ApplicationEditMode.Closed"/>: it is a decision made on purpose when a status is added.
    /// </summary>
    public static ApplicationEditMode ModeOf(CampApplication application, Camp camp, DateTime nowUtc)
    {
        if (application.Status == ApplicationStatus.PendingCompletion)
        {
            return ApplicationEditMode.Full;
        }

        if (application.Status == ApplicationStatus.New && application.SubmittedAt is null)
        {
            return ApplicationEditMode.Full;
        }

        if (application.SubmittedAt is not null && application.Status is ApplicationStatus.New or ApplicationStatus.Approved)
        {
            return IsOpen(camp, nowUtc) ? ApplicationEditMode.AfterSubmit : ApplicationEditMode.Closed;
        }

        return ApplicationEditMode.Closed;
    }

    /// <summary>The sentence that says why a parent cannot change the application, for a mode that is <see cref="ApplicationEditMode.Closed"/>.</summary>
    public static string ClosedReason(CampApplication application, Camp camp, DateTime nowUtc) =>
        application.SubmittedAt is not null && application.Status is ApplicationStatus.New or ApplicationStatus.Approved && !IsOpen(camp, nowUtc)
            ? DeadlinePassedError
            : ClosedStatusError;
}
