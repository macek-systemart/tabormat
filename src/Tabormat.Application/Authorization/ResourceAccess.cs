using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Authorization;

/// <summary>
/// The ownership rules of the services in one place (ARCHITECTURE §3.2, audit A5). Every check works on an entity the
/// service has already loaded and returns <see cref="AccessCheck.Allowed"/> or the refusal the service passes on as it is.
/// Ownership is checked before draft visibility, so a foreign caller gets 403 and only the owner side sees the 404 of a
/// draft. The messages stay with the call sites: each action words its refusal itself, except the admin's write.
/// <list type="bullet">
/// <item>organizer side (camp, organizer profile, an application seen by the organizer): the organizer who owns it; the admin only reads;</item>
/// <item>reading an application: its parent, the organizer of its camp or the admin;</item>
/// <item>writing an application: only its parent (no admin bypass);</item>
/// <item>creating one's own application, organizer profile or camp (and a bulk write checked item by item): anybody the role policy lets in except the admin;</item>
/// <item>a draft the parent has not submitted does not exist for the organizer (404, D-019, D-031); its parent and the admin see it;</item>
/// <item>the mailbox of an organizer: only its user, the admin neither reads nor writes it (<see cref="ForOrganizerMailbox"/>, D-098).</item>
/// <item>the transport and the handover of a child (the adults who may collect it): the parent of the application and the organizer of its event, the admin neither reads nor writes it (<see cref="ForApplicationHandover"/>, D-145).</item>
/// </list>
/// The admin reads and manages through the admin endpoints, but never writes in the name of a parent or an organizer
/// (D-050): every write check refuses him with <see cref="AdminCannotAct"/>, even on a resource his account owns.
/// </summary>
public static class ResourceAccess
{
    public const string AccessDenied = "Přístup odepřen.";
    public const string DraftChanged = "Koncept se mezitím změnil. Otevřete jej znovu a zkontrolujte dítě.";
    public const string ApplicationNotFound = "Přihláška nenalezena.";
    public const string AdminCannotAct = "Administrátor nemůže jednat za rodiče ani pořadatele.";
    public const string MailboxAdminDenied = "Administrátor nemá přístup k obsahu schránek pořadatelů.";
    public const string HandoverAdminDenied = "Administrátor nemá přístup k údajům o dopravě a předání dítěte.";

    /// <summary>A camp and what hangs on it (participants, exports, templates, fields, invoices): its organizer; the admin reads.</summary>
    public static AccessCheck ForCamp(Camp? camp, Caller caller, AccessIntent intent, string forbiddenError = AccessDenied) =>
        caller.IsAdmin ? AdminAccess(intent)
        : IsOrganizerOf(camp, caller) ? AccessCheck.Allowed
        : AccessCheck.Forbidden(forbiddenError);

    public static AccessCheck ForCampList(Organizer organizer, Caller caller) =>
        caller.CanListCampsOf(organizer.Id) ? AccessCheck.Allowed : ForOrganizer(organizer, caller, AccessIntent.Read);

    /// <summary>Only operations on the event and its participants opt in. Invoices, exports and settings use ForCamp.</summary>
    public static AccessCheck ForCampWork(Camp? camp, Caller caller, AccessIntent intent, string forbiddenError = AccessDenied) =>
        !caller.IsAdmin && Leads(camp, caller) ? AccessCheck.Allowed : ForCamp(camp, caller, intent, forbiddenError);

    private static bool Leads(Camp? camp, Caller caller) =>
        camp?.Organizer is { } organizer && organizer.Id == camp.OrganizerId && caller.IsLeaderOf(organizer.Id);

    private static bool Manages(Camp? camp, Caller caller) => IsOrganizerOf(camp, caller) || Leads(camp, caller);

    /// <summary>An organizer profile and its settings (billing, logo, privacy policy, dashboard): its user; the admin reads.</summary>
    public static AccessCheck ForOrganizer(Organizer organizer, Caller caller, AccessIntent intent, string forbiddenError = AccessDenied) =>
        caller.IsAdmin ? AdminAccess(intent)
        : organizer.UserId == caller.UserId ? AccessCheck.Allowed
        : AccessCheck.Forbidden(forbiddenError);

    /// <summary>
    /// The mailbox of an organizer (its e-mails, attachments, replies): only its user. <b>The admin gets nothing, not even to read</b>
    /// (D-098, an exception to D-050): an admin never reads the mail of an organizer.
    /// The refusal has its own message, so it cannot be taken for the refusal of a write.
    /// </summary>
    public static AccessCheck ForOrganizerMailbox(Organizer organizer, Caller caller, string forbiddenError = AccessDenied) =>
        caller.IsAdmin ? AccessCheck.Forbidden(MailboxAdminDenied)
        : organizer.UserId == caller.UserId ? AccessCheck.Allowed
        : AccessCheck.Forbidden(forbiddenError);

    /// <summary>
    /// An application handled by the organizer side (status, document review, invoices, print form, e-mail history): the
    /// organizer of its camp (the admin reads), and a draft the parent has not submitted is not found for the organizer.
    /// </summary>
    public static AccessCheck ForApplicationAsOrganizer(
        CampApplication application, Caller caller, AccessIntent intent, string forbiddenError, string draftNotFoundError = ApplicationNotFound)
    {
        var camp = ForCampWork(application.Camp, caller, intent, forbiddenError);
        if (camp.IsDenied)
            return camp;

        return application.SubmittedAt is null && !caller.IsAdmin ? AccessCheck.NotFound(draftNotFoundError) : AccessCheck.Allowed;
    }

    /// <summary>
    /// Reading an application or its sub-resource (child, guardians, consents, custom fields, documents, detail): its parent,
    /// the organizer of its camp or the admin; a draft is not found for anybody but its parent and the admin.
    /// </summary>
    /// <param name="actingRole">
    /// The role the caller reads with, where the caller only counts as the owner on the side of that role (application
    /// documents: a Parent account as the parent, an Organizer account as the organizer, any other role as neither);
    /// null = whichever side the caller owns. The draft rule always uses the parent of the application.
    /// </param>
    public static AccessCheck ForApplicationRead(
        CampApplication application, Caller caller, string forbiddenError, string draftNotFoundError = ApplicationNotFound,
        string? actingRole = null)
    {
        var isParent = application.ParentId == caller.UserId;
        var readsAsParent = actingRole is null || string.Equals(actingRole, nameof(UserRole.Parent), StringComparison.OrdinalIgnoreCase);
        var readsAsOrganizer = actingRole is null || string.Equals(actingRole, nameof(UserRole.Organizer), StringComparison.OrdinalIgnoreCase);

        if (!caller.IsAdmin && !(readsAsParent && isParent) && !(readsAsOrganizer && Manages(application.Camp, caller)))
            return AccessCheck.Forbidden(forbiddenError);

        return application.SubmittedAt is null && !caller.IsAdmin && !isParent
            ? AccessCheck.NotFound(draftNotFoundError)
            : AccessCheck.Allowed;
    }

    /// <summary>
    /// Writing an application as the parent (child, guardians, consents, custom fields, documents, submit, cancel): only the
    /// parent who owns it. The admin passes the <c>RequireParent</c> policy but is refused here (D-050), also on a draft his
    /// account started before that rule.
    /// </summary>
    public static AccessCheck ForApplicationWrite(CampApplication application, Caller caller, string forbiddenError) =>
        caller.IsAdmin ? AccessCheck.Forbidden(AdminCannotAct)
        : application.ParentId == caller.UserId ? AccessCheck.Allowed
        : AccessCheck.Forbidden(forbiddenError);

    /// <summary>
    /// The transport and the handover of the child (the adults who may collect it, the request to collect it earlier, D-145, D-146), read or written by the one who owns a side of it: the
    /// parent of the application, or the organizer of its event (a draft is not found for him). <b>The admin gets nothing, not even to read</b>: the adults are personal data of people who
    /// are not users of the platform, and the platform's admin has no task that needs them (an exception to D-050, as the mailbox of an organizer, D-098). The refusal has its own message.
    /// </summary>
    public static AccessCheck ForApplicationHandover(CampApplication application, Caller caller, string forbiddenError)
    {
        if (caller.IsAdmin)
            return AccessCheck.Forbidden(HandoverAdminDenied);

        if (application.ParentId == caller.UserId)
            return AccessCheck.Allowed;

        if (!Manages(application.Camp, caller))
            return AccessCheck.Forbidden(forbiddenError);

        return application.SubmittedAt is null ? AccessCheck.NotFound(ApplicationNotFound) : AccessCheck.Allowed;
    }

    /// <summary>Private to the family and the team working on their submitted application. Never available on a draft, even to its parent.</summary>
    public static AccessCheck ForApplicationConversation(CampApplication application, Caller caller)
    {
        if (caller.IsAdmin || caller.Team?.Role == TeamRole.Viewer || application.ParentId != caller.UserId && !Manages(application.Camp, caller))
            return AccessCheck.Forbidden(AccessDenied);

        return application.SubmittedAt is null ? AccessCheck.NotFound(ApplicationNotFound) : AccessCheck.Allowed;
    }

    /// <summary>
    /// A write as a parent or an organizer where there is no single resource to own yet: creating one's own application,
    /// organizer profile or camp, or a bulk request whose items are checked one by one. Anybody the role policy lets in,
    /// except the admin (D-050).
    /// </summary>
    public static AccessCheck ForOwnWrite(Caller caller) =>
        caller.IsAdmin ? AccessCheck.Forbidden(AdminCannotAct) : AccessCheck.Allowed;

    /// <summary>
    /// Reading an invoice (detail, PDF, QR code): the parent of its application, the organizer of the camp or the admin. No
    /// draft rule: an invoice exists only for an approved, hence submitted, application.
    /// </summary>
    public static AccessCheck ForInvoiceRead(Invoice invoice, Caller caller, string forbiddenError) =>
        caller.IsAdmin || IsOrganizerOf(invoice.Application.Camp, caller) || invoice.Application.ParentId == caller.UserId
            ? AccessCheck.Allowed
            : AccessCheck.Forbidden(forbiddenError);

    /// <summary>
    /// Who may read what a camp asks of a parent (the definitions of its custom fields and required documents, A11): its organizer, the admin, anybody while the registration of
    /// the camp is open (a parent fills them in), and a parent who has an application for the camp, a draft included (the registration may have been closed since). The camp
    /// must be one that is not deleted and has its organizer loaded. For anybody else the camp does not exist: the service answers 404 as for a camp that is not there, so
    /// a closed or unfinished camp of another organizer is not even confirmed.
    /// </summary>
    public static async Task<bool> CanReadCampDefinitionsAsync(Camp camp, Caller caller, IApplicationRepository applications, CancellationToken cancellationToken) =>
        caller.IsAdmin || Manages(camp, caller) || camp.IsRegistrationOpen
        || await applications.ExistsForParentAsync(camp.Id, caller.UserId, cancellationToken);

    private static bool IsOrganizerOf(Camp? camp, Caller caller) => camp?.Organizer?.UserId == caller.UserId;

    // The one place of the admin on the organizer side: he reads, his writes are refused (D-050).
    private static AccessCheck AdminAccess(AccessIntent intent) =>
        intent == AccessIntent.Read ? AccessCheck.Allowed : AccessCheck.Forbidden(AdminCannotAct);
}
