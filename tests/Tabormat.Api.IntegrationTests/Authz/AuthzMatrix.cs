using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.ApiKeys;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Api.IntegrationTests.Authz.Actor;
using Body = System.Func<Tabormat.Api.IntegrationTests.Authz.AuthzContext, System.Threading.Tasks.Task<System.Net.Http.HttpContent>>;

namespace Tabormat.Api.IntegrationTests.Authz;

/// <summary>
/// The authorization matrix: one row per protected controller action (verb, route, minimal valid body, gate, who may
/// use it). <see cref="AuthorizationMatrixTests"/> sends every row as every actor and checks the answer, and
/// its sweep fails when an endpoint has neither a row here nor an entry in <see cref="CoveredElsewhere"/> or
/// <see cref="AnonymousByDesign"/>. A new endpoint therefore needs a row here.
///
/// Conventions of the rows:
/// - The body is valid enough to pass model validation, otherwise the 400 would arrive before the ownership check
///   of the service and a foreign caller would not be exercised. Rows without a tenant (admin only, own account) use a
///   body that is invalid on purpose, so the allowed actor gets a 400 and nothing is changed in the shared database.
/// - A request that changes state or deletes uses a throwaway token (<c>{camp!}</c>) so the owner's call and the
///   admin's call each work on their own resource; shared tokens are only read or rewritten with the same values.
/// - Denial is 403 from the ownership check of the service unless the row says otherwise: a row says
///   <see cref="Denial.NotFound"/> only where the service hides the resource on purpose.
/// - The admin passes the RequireOrganizer and RequireParent policies but only reads (D-050): where a row does not allow
///   him, he must get 403 with the admin's own message whatever the row's denial (<see cref="AuthzRow.ExpectationFor"/>).
///   Writes are <c>Org</c> / <c>Par</c> rows, reads the admin may see are <c>OrgRead</c> / <c>Any</c> rows listing him.
/// </summary>
internal static partial class AuthzMatrix
{
    private static readonly Actor[] Everyone = [OrganizerA, OrganizerB, ParentA, ParentB, Admin];

    [GeneratedRegex(@"\{(?<name>[A-Za-z]+!?)\}")]
    public static partial Regex TokenPattern();

    // 1x1 transparent PNG; passes the content check of image uploads (photo, logo).
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    // Intentionally anonymous endpoints (the sweep requires every [AllowAnonymous] endpoint to be listed with its reason).
    // Their behaviour is covered by AnonymousAccessTests and the tests of the feature behind them.
    public static readonly IReadOnlyDictionary<string, string> AnonymousByDesign = Index(
        ("POST api/auth/register", "registration; rate limited, the same 202 for new and existing e-mails (D-059)"),
        ("POST api/auth/verify-email", "the e-mailed registration code signs in; rate limited, 5 attempts and 30 minutes per code (D-059)"),
        ("POST api/auth/resend-code", "a new registration code; rate limited, the same 202 for every e-mail, 5 codes an hour (D-059)"),
        ("POST api/auth/login", "login; rate limited and locked out after failures"),
        ("POST api/auth/forgot-password", "password reset request; answers the same for known and unknown e-mails"),
        ("POST api/team/invitations/validate", "rate-limited check of an invitation received by e-mail, token in the body only"),
        ("POST api/team/invitations/accept", "rate-limited single-use invitation; returning members also prove their password"),
        ("POST api/auth/reset-password", "password reset with the e-mailed token"),
        ("POST api/auth/reset-password/validate", "check of the e-mailed reset link when the page opens, the token in the body (B-155); rate limited, valid/invalid only (B-030)"),
        ("POST api/auth/refresh", "token refresh with a refresh token instead of a bearer token"),
        ("POST api/auth/google/start", "the start of a sign-in of a parent with Google: the address of Google's page and the binding of the tab; rate limited, 409 while the organizer has not set the client up"),
        ("GET api/auth/google/callback", "the browser back from Google: the one-time state is the credential, the answer is a redirect to the SPA with a ticket or the code of a refusal in the fragment; rate limited"),
        ("POST api/auth/google/complete", "the end of a sign-in with Google: the one-time ticket of the callback with the binding of the tab that started it is the credential; rate limited"),
        ("POST api/auth/passkey/options", "the start of a sign-in with a passkey: the options of the ceremony (a random challenge, no account named), stored for 5 minutes; rate limited, refused on the demo"),
        ("POST api/auth/passkey/complete", "the end of a sign-in with a passkey: the signature of the passkey over the one-time challenge is the credential; rate limited, one answer for every refusal"),
        ("GET api/camps", "public catalogue of open camps"),
        ("GET api/camps/{}", "public camp detail"),
        ("GET api/camps/{}/photo", "public camp photo"),
        ("GET api/camps/{}/photos/{}", "public gallery photo"),
        ("GET api/camps/{}/custom-poster", "public custom poster"),
        ("GET api/camps/{}/privacy-policy", "public privacy information a parent reads before applying"),
        ("GET api/legal/privacy-policy", "the privacy policy the organization of the instance (the controller of the personal data) saved, a public legal text; 404 while it has saved none (Tabormat ships no wording)"),
        ("GET api/organizers/{}/logo", "public organizer logo shown on the camp page"),
        ("GET api/setup/status", "whether the first-run setup is open, always 200 and nothing else; the login and the home page ask it before sign-in"),
        ("POST api/setup/smtp-test", "first-run setup, sends the owner a code through the new SMTP server; exists only while the instance has no organizer (404 after), needs the setup token (403), rate limited"),
        ("POST api/setup/complete", "first-run setup, creates the organization, the owner and the own SMTP once the code comes back; exists only while the instance has no organizer (404 after), needs the setup token (403), rate limited, one transaction under a lock"),
        ("GET api/system/version", "deployment version"),
        ("GET api/system/instance", "the name, the logo, the colour, the version and the link to the support of the project for the titles, the footer and the brand of the pages; all of it public"),
        ("GET api/system/branding.css", "the colours of the brand of the instance (CSS variables of the one organization, empty without it), loaded by every page before sign-in; all of it public"),
        ("GET api/system/manifest.webmanifest", "the manifest of the installed application with the name of the organization of the instance; all of it public"),
        ("GET api/system/catalog", "the types of the events the public catalog offers, which the frontend names it after before sign-in"),
        ("GET api/openapi.json", "the description of the REST API for its programs (the operations a key may call), the same file the documentation web publishes; nothing of the instance"),
        ("GET api/system/features", "what the instance offers before sign-in: whether an AI application can be connected and, on a demo, the public demo accounts"),
        ("POST api/demo/organizers", "only on the public demo (404 elsewhere, before the body is read): a visitor without an account makes his own trial organization, which the nightly reset deletes; no e-mail or personal data asked, rate limited by network and capped by the instance"),
        ("GET .well-known/oauth-protected-resource/mcp", "RFC 9728 metadata of the MCP server: where an AI client signs in (D-108)"),
        ("GET .well-known/oauth-protected-resource", "RFC 9728 metadata of the MCP server, the same document for clients that ask without the path (D-108)"),
        ("GET .well-known/oauth-authorization-server", "RFC 8414 metadata of the authorization server of the MCP server (D-108)"),
        ("GET oauth/authorize", "authorization endpoint: a browser sent by an AI client, no credentials yet; stores a request the user then decides in the SPA (D-108)"),
        ("POST oauth/token", "token endpoint: the code or refresh token with PKCE is the credential; IP rate limited (D-108)"),
        ("POST oauth/revoke", "RFC 7009 revocation: the token is the credential, a well-formed request is always answered 200 (D-108)"),
        ("POST oauth/register", "RFC 7591 dynamic client registration of a public client; allowlisted redirect addresses, IP rate limited, capped (D-108)"),
        ("GET api/backups/download/{}", "one-time link to a backup of the instance, opened by the owner's browser (a navigation carries no bearer token): the token (256 random bits, 5 minutes, one use, one user, kept as a hash in memory) is the credential, every failure is the same 404, IP rate limited, refused on the demo"),
        ("GET api/mcp/links/{}", "signed link to a document Tabormat generated, opened by the user's browser and not by the AI client: the token (256 random bits, 10 minutes, one document, one user, one grant, stored as a hash) is the credential, every failure is the same 404, IP rate limited (D-113)"),
        ("ANY health", "liveness/readiness probe of the orchestrator"),
        ("ANY alive", "liveness probe of the orchestrator"));

    // Protected endpoints without a row: /mcp is the MCP server, which is not signed in with the JWT of the SPA (a JWT there is a 401 for every actor, so a row
    // would prove nothing). Its own credential, the opaque token of a grant, and its policies are covered by the tests in the Mcp folder.
    public static readonly IReadOnlyDictionary<string, string> CoveredElsewhere = Index(
        ("POST mcp", "MCP server (D-108): the McpBearer scheme and the McpRead policy, covered by McpServerTests"),
        ("GET mcp", "MCP server (D-108): the same policy, then 405 (the server is stateless); covered by McpServerTests"),
        ("DELETE mcp", "MCP server (D-108): the same policy, then 405 (the server is stateless); covered by McpServerTests"));

    public static readonly IReadOnlyList<AuthzRow> Rows =
    [
        // ---- AI assistant (MCP, D-108) ------------------------------------------------------------------------
        // Any signed-in user connects an application to their own account; the id of the request is the secret that ties the decision to the authorization
        // (every actor gets a throwaway request of their own). A grant is the user's own: only its owner disconnects it, everybody else gets 404, which the
        // attack rows of NestedIdRows pin (the allowed 404 here only keeps a missing throwaway from failing the row).
        Any("GET api/oauth/requests/{oauthRequest!}", Everyone),
        Any("POST api/oauth/requests/{oauthRequest!}/approve", Everyone, Json(new { access = "read" })),
        Any("POST api/oauth/requests/{oauthRequest!}/deny", Everyone),
        Any("GET api/mcp/grants", Everyone),
        Any("GET api/mcp/audit", Everyone) with
        {
            Note = "the signed-in user's own audit of what AI applications did for them (D-120); an entry belongs to one user, so there is nothing of another tenant to ask for",
        },
        Any("DELETE api/mcp/grants/{mcpGrant!}", Everyone) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "the throwaway grant is organizer A's; everybody else gets 404, pinned by the attack rows of NestedIdRows",
        },

        // ---- The AI assistant of the instance: MCP on or off, the automatic use of proposals, the switches of the tools ----------------------------
        // The settings are the instance's: both organizers of the test instance own them, the admin is refused by the service. The PUT rows send the
        // defaults and switch no tool, so the shared database keeps what it had (the changes themselves are McpAvailabilityTests, McpToolSwitchTests, McpAutoApplyTests).
        OrgInstance("GET api/mcp/settings"),
        OrgInstance("PUT api/mcp/settings", Json(new UpdateMcpSettingsRequest { Enabled = true, AutoApplyProposals = false })),
        OrgInstance("PUT api/mcp/settings/tools", Json(new UpdateMcpToolsRequest { Tools = [] })),

        // ---- How parents sign in: the Google client of the instance ------------------------------------------------------------------------------
        // The instance's like the settings of the AI assistant: both organizers own it, the admin is refused by the service. The PUT sends no client ID, so
        // it ends in the 400 of the service after the organizer check and stores nothing; the DELETE clears what is already empty (the saving itself and
        // the secret that never comes back: SignInSettingsTests).
        OrgInstance("GET api/instance/sign-in") with { AdminRefusal = Tabormat.Infrastructure.GoogleSignIn.SignInSettingsService.NoOrganizerText },
        OrgInstance("PUT api/instance/sign-in", Json(new UpdateSignInSettingsRequest())) with
        {
            AdminRefusal = Tabormat.Infrastructure.GoogleSignIn.SignInSettingsService.NoOrganizerText,
        },
        OrgInstance("DELETE api/instance/sign-in") with { AdminRefusal = Tabormat.Infrastructure.GoogleSignIn.SignInSettingsService.NoOrganizerText },

        // Team management is always scoped to the caller's own organization. Even an admin cannot grant access.
        OrgInstance("GET api/team") with { AdminRefusal = Tabormat.Infrastructure.Services.TeamService.OwnerOnly },
        OrgInstance("POST api/team/invitations", Json(new InviteTeamMemberRequest { Email = "matrix@example.invalid", Role = TeamRole.Viewer })) with
        {
            AdminRefusal = Tabormat.Infrastructure.Services.TeamService.OwnerOnly,
        },
        Org("DELETE api/team/invitations/{teamInvitation!}") with { Denial = Denial.NotFound, AdminRefusal = Tabormat.Infrastructure.Services.TeamService.OwnerOnly },
        Org("PUT api/team/members/{teamMember!}", Json(new ChangeTeamRoleRequest { Role = TeamRole.Leader })) with
        {
            Denial = Denial.NotFound, AdminRefusal = Tabormat.Infrastructure.Services.TeamService.OwnerOnly,
        },
        Org("DELETE api/team/members/{teamMember!}") with { Denial = Denial.NotFound, AdminRefusal = Tabormat.Infrastructure.Services.TeamService.OwnerOnly },

        // ---- The keys of the REST API -------------------------------------------------------------------------------
        // A key is its organizer's own: the list shows only the own ones and the revocation of somebody else's is a 404 (the attack rows of NestedIdRows). The admin passes the policy and the
        // service refuses him. The row of the new key sends no password, so it makes none (ApiKeyTests do).
        OrgInstance("GET api/api-keys") with { AdminRefusal = ApiKeyService.NoOrganizerError },
        OrgInstance("POST api/api-keys", Json(new CreateApiKeyRequest { Name = "Matice", Password = "spatne-heslo" })) with { AdminRefusal = ApiKeyService.NoOrganizerError },
        Org("DELETE api/api-keys/{apiKey!}") with
        {
            Denial = Denial.NotFound,
            AdminRefusal = ApiKeyService.NoOrganizerError,
            Note = "the throwaway key is organizer A's; another organizer gets the same 404 as for a missing key",
        },

        // ---- Proposals of AI assistants (D-123) ---------------------------------------------------------------------
        // A proposal is its user's own: the list shows only the own ones, and a proposal of another user is a 404 for everybody else, the attack rows of NestedIdRows pin it.
        // The throwaway proposal is organizer A's; the apply row confirms a change because the seeded proposal has no fingerprint (the app sends the same for "Použít přesto").
        Any("GET api/mcp/proposals", Everyone) with { Note = "the signed-in user's own proposals; a proposal belongs to one user, so there is nothing of another tenant to ask for" },
        Any("GET api/mcp/proposals/{mcpProposal!}", Everyone) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "the throwaway proposal is organizer A's; everybody else gets 404, pinned by the attack rows of NestedIdRows",
        },
        Any("POST api/mcp/proposals/{mcpProposal!}/apply", Everyone, Json(new ApplyMcpProposalRequest { ConfirmChanged = true })) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "the same: only the owner applies, with a JWT (an MCP token never reaches /api, McpTokenOnApiTests)",
        },
        Any("DELETE api/mcp/proposals/{mcpProposal!}", Everyone) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "the same: only the owner discards",
        },

        // ---- Invoices -----------------------------------------------------------------------------------------
        Any("GET api/invoices/{invoice}", [OrganizerA, ParentA, Admin]),
        Any("GET api/invoices/{invoice}/file", [OrganizerA, ParentA, Admin]),
        Any("GET api/invoices/{invoice}/qr", [OrganizerA, ParentA, Admin]),
        Org("POST api/invoices/send-bulk", JsonWith(async c => new BulkSendInvoiceRequest { InvoiceIds = [await c.IdAsync("invoice!")] }))
            with { Denial = Denial.BulkItemsRejected, Note = "items are authorized one by one; a foreign invoice is reported as failed, not as 403" },
        Org("POST api/invoices/{invoice!}/send"),
        Org("POST api/invoices/{invoice!}/payments", Json(new RecordPaymentRequest { Amount = 1m })),
        Org("POST api/invoices/{invoice!}/send-reminder"),
        Org("POST api/invoices/{invoice!}/cancel", Json(new CancelInvoiceRequest { CancelReason = "matice" })),
        Org("POST api/invoices/{invoice!}/refund", Json(new RefundPaymentRequest { RefundReason = "matice" })),

        Par("GET api/camps/mine?reserved=true") with
        {
            Allowed = [ParentA, ParentB, Admin],
            Note = "The private catalog uses only the authenticated caller's applications.",
        },

        // ---- Applications -------------------------------------------------------------------------------------
        Par("POST api/applications/{draft!}/submit"),
        Par("DELETE api/applications/{draft!}") with { Note = "B-023: only the parent deletes an unsent draft (Začít znovu)" },
        Org("PATCH api/applications/{application!}/status", Json(new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved })),
        Par("POST api/applications/{application!}/cancel"),
        Org("POST api/applications/{waitlistedApplication!}/waitlist-offer") with
        {
            Note = "D-129: the organizer offers a free place to a waiting application of his event; a throwaway waiting application of parent A, the admin does not offer (D-050)",
        },
        Par("POST api/applications/{offeredApplication!}/waitlist-offer/accept") with
        {
            Note = "D-129: the parent accepts the place offered to his own waiting application; a throwaway application with an open offer, the admin is refused (D-050)",
        },
        Par("POST api/applications/{offeredApplication!}/waitlist-offer/decline") with
        {
            Note = "D-129: the parent declines the place offered to his own waiting application; a throwaway application with an open offer, the admin is refused (D-050)",
        },
        Any("GET api/applications/{application}/documents", [OrganizerA, ParentA, Admin]),
        Par("POST api/applications/{application!}/documents",
            Multipart("potvrzeni.pdf", "application/pdf", AuthzScenario.Pdf, ("requiredDocumentId", "{requiredDocument}"))),
        Par("DELETE api/applications/{draft!}/documents/{draftDocument!}") with
        {
            Note = "B-066: only the parent of an unsent draft removes its document; the draft's own document is a throwaway per actor",
        },
        Org("PATCH api/applications/{application!}/documents/{document!}/review",
            Json(new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved })),
        Org("PUT api/applications/{application!}/documents/{document!}/issued-on", Json(new SetDocumentIssuedOnRequest { IssuedOn = new DateTime(2026, 1, 15) })) with
        {
            Note = "D-138: the organizer fills in or corrects the issue date of an uploaded document; the same day on every call, so the shared document is only rewritten with the same value",
        },
        Org("PUT api/applications/{application!}/documents/{document!}/original", Json(new SetDocumentOriginalRequest { State = DocumentOriginalState.None })) with
        {
            Note = "D-141: the organizer records where the paper original is; the shared document does not ask for the original, so an allowed organizer gets the 400 business answer, the writes are in CampCheckInApiTests",
        },
        Par("GET api/applications/{application}/documents/reusable") with
        {
            Note = "D-140: the documents of earlier applications of the parent that fit this application; the parent of the application only, the admin does not act for a parent (D-050)",
        },
        Par("POST api/applications/{application!}/documents/{requiredDocument}/reuse", Json(new ReuseDocumentRequest { SourceDocumentId = Guid.NewGuid() })) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "D-140: the copy of a document of an earlier application; a source that is not the parent's own (here one that does not exist) is a 404 like a missing one, the ownership against a real foreign document is in DocumentReuseApiTests",
        },
        Par("POST api/applications/reusable-documents", JsonWith(async c => new FindReusableDocumentsRequest
        {
            CampId = await c.IdAsync("camp"),
            ChildFirstName = "Tomáš",
            ChildLastName = "Testovací",
            ChildDateOfBirth = new DateTime(2015, 1, 1),
        })) with
        {
            Allowed = [ParentA, ParentB],
            Note = "D-140: reads only the caller's own documents, so any parent may ask about any readable camp; it is a POST because a child's name and date of birth do not belong into an address; RequireParent admits the admin, the service refuses him (D-050)",
        },
        Any("GET api/applications/{application}/documents/{document}/file", [OrganizerA, ParentA, Admin]),
        Org("DELETE api/applications/{application!}/documents/{onBehalfDocument!}/uploaded-by-organizer") with
        {
            Note = "D-098: the organizer removes a document he saved in the name of the parent; a throwaway saved by organizer A, the admin does not delete (D-050)",
        },
        Any("GET api/applications/{application}/files", [OrganizerA, ParentA, Admin]) with { Note = "D-098: the 'Další soubory' of an application; read like its documents" },
        Any("GET api/applications/{application}/files/{applicationFile}/file", [OrganizerA, ParentA, Admin]),
        Org("DELETE api/applications/{application}/files/{applicationFile!}") with
        {
            Note = "D-098: a throwaway file per request; only the organizer of the camp deletes, the parent reads only and the admin is refused (D-050)",
        },
        Org("POST api/applications/{application!}/files", Multipart("smlouva.pdf", "application/pdf", AuthzScenario.Pdf, ("note", "matice"))) with
        {
            Note = "B-291, D-103: the organizer adds a file by hand to an application of his camp; a throwaway application per request, the admin is refused (D-050)",
        },
        Par("POST api/applications/{application!}/files/by-parent", Multipart("potvrzeni.pdf", "application/pdf", AuthzScenario.Pdf)) with
        {
            Note = "B-290, D-103: the parent adds a file to his own submitted application; a throwaway application per request, the admin is refused (D-050)",
        },
        Par("DELETE api/applications/{application!}/files/{parentFile!}/by-parent") with
        {
            Note = "B-290, D-103: the parent removes a file he added; a throwaway file of parent A on a throwaway application, the admin is refused (D-050)",
        },
        Org("POST api/applications/{approvedApplication!}/invoices/upload",
            Multipart("faktura.pdf", "application/pdf", AuthzScenario.Pdf, ("amount", "100"), ("dueDate", FutureDate(14)), ("replace", "false"))),
        Any("GET api/applications/{application}/readiness", [OrganizerA, ParentA, Admin]) with { Note = "D-124: what the application still lacks; the parent sees his own, the organizer those of his events" },
        Any("GET api/applications/{application}/edit-state", [OrganizerA, ParentA, Admin]) with { Note = "D-143: what the parent may change now and until when; the parent sees his own, the organizer those of his events" },
        Any("GET api/applications/{application}/change-log", [OrganizerA, ParentA, Admin]) with { Note = "D-144: the history of the changes of a sent application: who, when and which field, values only of a field that is not sensitive" },
        Par("POST api/applications/{application!}/change-requests", Json(new CreateChangeRequestRequest { FirstName = "Opravené", Note = "překlep" })) with
        {
            Note = "D-144: a request to correct the core of a sent application; only the parent who owns it (the admin is refused before the state is looked at)",
        },
        Any("GET api/applications/{application}/change-requests", [OrganizerA, ParentA, Admin]) with { Note = "D-144: the requests of an application; the birth number is shown only to the organizer of the event while a request waits" },
        OrgRead("GET api/camps/{camp}/change-requests") with { Note = "D-144: the requests of one event" },
        OrgRead("GET api/organizers/{organizer}/change-requests") with { Note = "D-144: the waiting requests across events (the dashboard tile)" },
        Org("POST api/changerequests/{changeRequest!}/approve") with { Note = "D-144: the values go to the application and the history; the parent gets an e-mail" },
        Org("POST api/changerequests/{changeRequest!}/reject", Json(new RejectChangeRequestRequest { Note = "Nesedí s dokladem." })),
        Par("POST api/changerequests/{changeRequest!}/withdraw") with { Note = "D-144: the parent takes back a request nobody has decided" },
        Any("GET api/applications/{application}/conversation", [OrganizerA, ParentA]) with { AdminRefusal = ResourceAccess.AccessDenied },
        Org("GET api/organizers/{organizer}/conversations") with { AdminRefusal = ResourceAccess.AccessDenied },
        Par("GET api/applications/conversations/unread") with { Allowed = [ParentA, ParentB], AdminRefusal = ResourceAccess.AccessDenied },
        Any("POST api/applications/{application!}/conversation/messages", [OrganizerA, ParentA],
            Multipart("dotaz.pdf", "application/pdf", AuthzScenario.Pdf, ("ClientMessageId", Guid.NewGuid().ToString()), ("Body", "Dotaz"))) with { AdminRefusal = ResourceAccess.AccessDenied },
        Any("GET api/applications/{application}/conversation/messages/{conversationMessage}/attachments/{conversationAttachment}", [OrganizerA, ParentA]) with { AdminRefusal = ResourceAccess.AccessDenied },
        Any("POST api/applications/{application}/conversation/read", [OrganizerA, ParentA], Json(new ConversationPositionRequest { Sequence = 1 })) with { AdminRefusal = ResourceAccess.AccessDenied },
        Org("POST api/applications/{application}/conversation/resolve", Json(new ConversationPositionRequest { Sequence = 1 })) with { AdminRefusal = ResourceAccess.AccessDenied },
        Any("GET api/applications/{application}/logistics", [OrganizerA, ParentA]) with
        {
            AdminRefusal = ResourceAccess.HandoverAdminDenied,
            Note = "D-145: the transport and the adults who may collect the child are personal data of people who are not users: the parent and the organizer of the event, never the admin, not even to read",
        },
        Any("PUT api/applications/{application!}/logistics", [OrganizerA, ParentA], Json(new UpdateApplicationLogisticsRequest())) with
        {
            AdminRefusal = ResourceAccess.HandoverAdminDenied,
            Note = "D-145: the parent writes all of it, the organizer only the chosen options (an empty body is both); the admin never",
        },
        Par("POST api/applications/{application!}/early-pickup", Json(new RequestEarlyPickupRequest { Date = DateTime.UtcNow.Date.AddDays(30), Time = new TimeOnly(14, 0), Reason = "rodinná oslava" })) with
        {
            AdminRefusal = ResourceAccess.HandoverAdminDenied,
            Note = "D-146: only the parent who owns the application asks to collect the child earlier",
        },
        Par("DELETE api/applications/{application!}/early-pickup") with { AdminRefusal = ResourceAccess.HandoverAdminDenied, Note = "D-146: the parent takes the request back" },
        Org("POST api/applications/{application!}/early-pickup/confirm") with
        {
            AdminRefusal = ResourceAccess.HandoverAdminDenied,
            Note = "D-146: the organizer of the event confirms with one click; the parent gets a fixed e-mail",
        },
        Any("GET api/applications/{application}/child", [OrganizerA, ParentA, Admin]),
        Par("PUT api/applications/{application}/child", Json(new UpsertChildInfoRequest
        {
            FirstName = AuthzScenario.ChildFirstName,
            LastName = "Testovací",
            Nationality = "CZ",
            BirthNumber = CampFlow.ValidBirthNumber,
            Gender = Gender.Male,
            HealthInsuranceCompanyOther = "VZP",
        })),
        Any("GET api/applications/{application}/guardians", [OrganizerA, ParentA, Admin]),
        Par("PUT api/applications/{application}/guardians", Json(new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = "Jana",
                LastName = "Testovací",
                Relationship = Relationship.Mother,
                Email = "rodic-a@tabormat.test",
                Phone = "777123456",
                Address = "Testovací 1, Praha",
            },
        })),
        Any("GET api/applications/{application}/consents", [OrganizerA, ParentA, Admin]),
        Par("PUT api/applications/{application}/consents", JsonWith(async c => await c.Scenario.Anonymous.ConsentRequestAsync(await c.IdAsync("camp")))),
        Org("POST api/applications/{approvedApplication!}/invoices/generate", Json(new GenerateInvoiceRequest())),
        Par("POST api/applications/{application!}/custom-fields/{fileField}/file",
            Multipart("posudek.pdf", "application/pdf", AuthzScenario.Pdf)),
        Any("GET api/applications/{application}/custom-fields", [OrganizerA, ParentA, Admin]),
        Any("GET api/applications/{application}/custom-fields/{fileField}/file", [OrganizerA, ParentA, Admin]),
        Par("PUT api/applications/{application}/custom-fields", JsonWith(async c => new UpdateCustomFieldValuesRequest
        {
            Values = [new CustomFieldValueItemRequest { CustomFieldId = await c.IdAsync("customField"), Value = "bez alergií" }],
        })),
        OrgRead("GET api/applications/{application}/emails"),
        Mbx("GET api/applications/{application}/mail-threads"),
        Mbx("GET api/applications/{application}/mail-threads/{applicationThread}") with
        {
            Note = "with the mail of the parent, which is the organizer's alone (D-098): the admin reads the history of the sent e-mails, not the conversations",
        },
        Par("GET api/applications/{application}/parent-form"),
        Par("GET api/applications/{application}/parent-form/pdf"),
        OrgRead("GET api/applications/{application}/print-form"),
        Any("GET api/applications/{application}", [OrganizerA, ParentA, Admin]),

        // ---- Camps --------------------------------------------------------------------------------------------
        Org("POST api/camps", JsonLazy(NewCamp)) with
        {
            Allowed = [OrganizerA, OrganizerB],
            Note = "any organizer creates its own camp (no tenant resource); the admin does not create camps (D-050)",
        },
        Org("PUT api/camps/{camp!}", JsonLazy(() => new UpdateCampRequest
        {
            Name = "Upravený tábor",
            StartDate = DateTime.UtcNow.Date.AddMonths(3),
            EndDate = DateTime.UtcNow.Date.AddMonths(3).AddDays(7),
            Capacity = 25,
            Price = 2000m,
        })),
        Org("PATCH api/camps/{camp!}/registration", Json(new ToggleRegistrationRequest { IsOpen = false })),
        OrgRead("GET api/camps/{camp}/check-in") with { Note = "D-141: the entry check, the children of the approved applications with payment, documents and originals" },
        OrgRead("GET api/camps/{camp}/check-in/pdf") with { Note = "D-141: the printed entry check; no birth number, health datum or insurance company" },
        OrgRead("GET api/camps/{camp}/readiness") with { Note = "D-124: the table Připravenost, the applications of the event that are not ready" },
        OrgRead("GET api/camps/{camp}/registration-readiness") with { Note = "reads the opening conditions (B-027)" },
        Org("POST api/camps/{camp!}/photo", Multipart("foto.png", "image/png", Png)),
        OrgRead("GET api/camps/{camp}/poster"),
        Org("POST api/camps/{camp!}/photos", Multipart("foto.png", "image/png", Png)),
        Org("PUT api/camps/{camp!}/photos/{photo!}", Multipart("foto.png", "image/png", Png)),
        Org("PUT api/camps/{camp!}/photos/{photo!}/cover"),
        Org("DELETE api/camps/{camp!}/photos/{photo!}"),
        Org("PUT api/camps/{camp!}/custom-poster", Multipart("plakat.pdf", "application/pdf", AuthzScenario.Pdf)),
        Org("DELETE api/camps/{campWithPoster!}/custom-poster"),
        Org("DELETE api/camps/{camp!}"),
        OrgRead("GET api/camps/{camp}/participants"),
        OrgRead("GET api/camps/{camp}/waitlist") with { Note = "D-128: the waiting applications of the event in the order of the line; the admin reads like the participants" },
        OrgRead("GET api/camps/{camp}/participants/export"),
        OrgRead("GET api/camps/{camp}/participants/export-excel"),
        OrgRead("POST api/camps/{camp}/participants/export-selected", JsonWith(SelectedApplication)),
        OrgRead("POST api/camps/{camp}/participants/export-selected-excel", JsonWith(SelectedApplication)),
        OrgRead("POST api/camps/{camp}/participants/export-print-forms", JsonWith(SelectedApplication)),
        Org("POST api/camps/{camp}/participants/bulk-status", JsonWith(async c => new BulkStatusChangeRequest
        {
            ApplicationIds = [await c.IdAsync("application!")],
            NewStatus = ApplicationStatus.Approved,
        })),
        Org("POST api/camps/{camp}/participants/bulk-email",
            Multipart("priloha.pdf", "application/pdf", AuthzScenario.Pdf, ("Subject", "Matice"), ("Body", "Zpráva"), ("ApplicationIds", "{application}"))),
        OrgRead("POST api/camps/{camp}/participants/bulk-email/preview", JsonWith(async c => new BulkEmailPreviewRequest
        {
            ApplicationId = await c.IdAsync("application"),
            Subject = "Matice {{childName}}",
            Body = "Zpráva {{campName}}",
        })) with { Note = "D-125: what one application would get of a text with variables; sends nothing" },
        OrgRead("POST api/camps/{camp}/participants/bulk-email/recipients", JsonWith(async c => new BulkEmailRecipientsRequest
        {
            ApplicationIds = [await c.IdAsync("application")],
        })) with { Note = "D-126: who a selection of a bulk e-mail reaches (the applications of the event and the number of e-mails); sends nothing" },
        OrgRead("GET api/camps/{camp}/participants/missing-documents-reminder") with { Note = "D-142: who the urge of a missing document would reach and what the first parent would read; sends nothing" },
        Org("POST api/camps/{camp}/participants/missing-documents-reminder", Json(new MissingDocumentsReminderRequest())) with
        {
            Note = "D-142: the urge of a missing document; the recipients are chosen by the server, so an allowed organizer of an event without a gap gets the 400 business answer, the send itself is in MissingDocumentsReminderApiTests",
        },
        Par("POST api/camps/{camp}/applications") with
        {
            Allowed = [ParentA, ParentB],
            Note = "any parent may apply to any camp; RequireParent admits the admin, the service refuses him (D-050)",
        },
        Org("POST api/camps/{camp}/required-documents", Json(new CreateRequiredDocumentRequest { Name = "Doklad matice", SubmissionRequired = false })),
        Any("GET api/camps/{camp}/required-documents", Everyone) with { Note = "readable while the registration is open, by the organizer, the admin and a parent with an application (A11)" },
        Org("PUT api/camps/{camp!}/required-documents/{requiredDocument!}", Json(new UpdateRequiredDocumentRequest { Name = "Upravený doklad", SubmissionRequired = false })),
        Org("DELETE api/camps/{camp!}/required-documents/{requiredDocument!}"),
        Any("GET api/camps/{camp}/parent-info", [OrganizerA, ParentA, Admin]) with
        {
            Denial = Denial.NotFound,
            Note = "the information for parents (D-123): its organizer, the admin and a parent with a live submitted application of the event; everybody else gets the 404 of an event that does not exist",
        },
        Org("PUT api/camps/{camp}/parent-info", Json(new UpdateCampParentInfoRequest { Html = "<p>Co s sebou: pláštěnku.</p>" })),
        Any("GET api/camps/{camp}/parent-info/attachments/{parentInfoAttachment}", [OrganizerA, ParentA, Admin]) with { Denial = Denial.NotFound },
        Org("POST api/camps/{camp!}/parent-info/attachments", Multipart("pokyny.pdf", "application/pdf", AuthzScenario.Pdf)),
        Org("DELETE api/camps/{camp}/parent-info/attachments/{parentInfoAttachment!}"),
        OrgRead("GET api/camps/{camp}/parent-edit-deadline") with { Note = "D-143: the day until which parents change sent applications" },
        Org("PUT api/camps/{camp}/parent-edit-deadline", Json(new UpdateParentEditDeadlineRequest { Deadline = null })) with
        {
            Note = "D-143: a null day restores the default (three days before the start); nothing the other rows depend on changes",
        },
        Any("GET api/camps/{camp}/transport-options", Everyone) with { Note = "D-145: readable like the other definitions of an event the parent fills in; how many chose an option only the organizer and the admin see" },
        Org("POST api/camps/{camp!}/transport-options", Json(new CreateTransportOptionRequest { Direction = TransportDirection.Outbound, Name = "Autobus z Prahy", Place = "Hlavní nádraží", Time = new TimeOnly(7, 30) })) with
        {
            Note = "D-145: a throwaway event, so the readiness of the shared one is not changed by a transport it offers",
        },
        Org("PUT api/camps/{camp!}/transport-options/{transportOption!}", Json(new UpdateTransportOptionRequest { Name = "Upravený autobus", Place = "Nádraží", Time = new TimeOnly(8, 0) })),
        Org("DELETE api/camps/{camp!}/transport-options/{transportOption!}"),
        OrgRead("GET api/camps/{camp}/transport-overview") with { Note = "D-145: who comes how (names and ages of the children, the phone of the guardian); no note and no adults who may collect a child (D-146)" },
        OrgRead("GET api/camps/{camp}/transport-overview/pdf") with { Note = "D-145: the same data as a sheet for the leaders" },
        OrgRead("GET api/camps/{camp}/email-templates"),
        OrgRead("GET api/camps/{camp}/email-templates/{templateCode}"),
        Org("PUT api/camps/{camp}/email-templates/{templateCode}", Json(new UpsertCampEmailTemplateRequest { Subject = "Přihláška přijata", Body = "Děkujeme za přihlášku." })),
        Org("DELETE api/camps/{camp!}/email-templates/{templateCode!}"),
        OrgRead("GET api/camps/{camp}/email-templates/{templateCode}/preview"),
        Org("POST api/camps/{camp}/custom-fields", Json(new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Pole matice" })),
        Any("GET api/camps/{camp}/custom-fields", Everyone) with { Note = "readable while the registration is open, by the organizer, the admin and a parent with an application (A11)" },
        Any("GET api/camps/{camp}/custom-fields/{customField}", Everyone) with { Note = "readable while the registration is open, by the organizer, the admin and a parent with an application (A11)" },
        Org("PUT api/camps/{camp!}/custom-fields/{customField!}", Json(new UpdateCustomFieldRequest { Label = "Upravené pole" })),
        Org("DELETE api/camps/{camp!}/custom-fields/{customField!}"),
        OrgRead("GET api/camps/{camp}/invoices"),
        Org("POST api/camps/{camp}/invoices/generate-bulk", JsonWith(async c => new BulkGenerateInvoiceRequest
        {
            ApplicationIds = [await c.IdAsync("approvedApplication!")],
        })),
        OrgRead("GET api/camps/{camp}/document-settings") with { Note = "D-139: whether the parent is told by e-mail that a document of his arrived" },
        Org("PUT api/camps/{camp!}/document-settings", Json(new UpdateCampDocumentSettingsRequest { SendDocumentReceivedEmail = true })),
        OrgRead("GET api/camps/{camp}/invoice-numbering") with { Note = "own series, event code and the next number of the camp (D-054)" },
        Org("PUT api/camps/{camp}/invoice-numbering", Json(new UpdateCampInvoiceNumberingRequest())) with
        {
            Note = "rewritten with the defaults (no own series, no event code): nothing the other rows depend on changes (D-054)",
        },

        // ---- Update of the instance ---------------------------------------------------------------------------
        // No tenant: the one organizer of an instance is its owner. The admin reads the state (versions, the hosting); only the owner starts the hook, and the
        // hosts of the matrix have none, so the allowed start is the 409 of a missing hook before the limit of one start in 10 minutes and before any request.
        Org("GET api/system/update") with
        {
            Allowed = [OrganizerA, OrganizerB, Admin],
            Note = "the state of the update of the instance, no data of a tenant",
        },
        Org("POST api/system/update/deploy-hook") with
        {
            Allowed = [OrganizerA, OrganizerB],
            Note = "without a hook 409; the one organizer of an instance is its owner",
        },

        // ---- Organizers ---------------------------------------------------------------------------------------
        Any("GET api/organizers/{organizer}", [OrganizerA, Admin]),
        OrgRead("GET api/organizers/{organizer}/reply-snippets") with { Note = "D-125: the quick replies of the organizer and the suggested ones; the admin reads" },
        Org("POST api/organizers/{organizer}/reply-snippets", Json(new SaveReplySnippetRequest { Name = "Matice", Body = "Dobrý den." })),
        Org("PUT api/organizers/{organizer}/reply-snippets/{snippet}", Json(new SaveReplySnippetRequest { Name = "Matice 2", Body = "Dobrý den 2." })),
        Org("DELETE api/organizers/{organizer}/reply-snippets/{snippet!}"),
        Org("PUT api/organizers/{organizer}/reply-snippets/order", Json(new ReorderReplySnippetsRequest())) with { Note = "an order that does not name all the replies is a 400 for the owner; the others are refused before" },
        OrgRead("POST api/organizers/{organizer}/reply-snippets/{snippet}/render", Json(new RenderReplySnippetRequest())) with { Note = "without an application the text is returned as it is" },
        Any("GET api/organizers/{organizer}/readiness-soon", [OrganizerA, Admin]) with { Note = "D-124: the tile of the dashboard, the applications of the events of the next days that are not ready" },
        Any("GET api/organizers/{organizer}/dashboard", [OrganizerA, Admin]),
        Any("GET api/organizers/{organizer}/camps", [OrganizerA, Admin]),
        Any("PUT api/organizers/{organizer}", [OrganizerA], Json(new UpdateOrganizerRequest
        {
            OrganizationName = AuthzScenario.OrganizationName,
            ContactEmail = "poradatel-a@tabormat.test",
        })),
        Org("PUT api/organizers/{organizer}/billing", Json(new UpdateBillingInfoRequest
        {
            BillingName = AuthzScenario.OrganizationName,
            ICO = "12345678",
            Street = "Testovací 1",
            City = "Praha",
            PostalCode = "110 00",
            BankAccount = "19-2000145399/0800",
            BankAccountIBAN = InvoiceSeed.Iban,
        })),
        Org("POST api/organizers/{organizer}/logo", Multipart("logo.png", "image/png", Png)),
        Any("GET api/organizers/{organizer}/privacy-policy", [OrganizerA, Admin]),
        Org("PUT api/organizers/{organizer}/registration-notice", Json(new UpdateRegistrationNoticeRequest())),
        Org("PUT api/organizers/{organizer}/privacy-policy", Json(new UpdateOrganizerPrivacyPolicyRequest { Content = new string('Z', 150) })),
        Org("GET api/organizers/{organizer}/consent-library"),
        Org("POST api/organizers/{organizer}/consent-library", Json(new CreateConsentRevisionRequest
        {
            Name = "Storno", Description = "Souhlasím s podmínkami.", Text = "Ukázkové storno podmínky (matice).",
        })),
        Any("GET api/organizers/{organizer}/consent-texts", [OrganizerA, Admin]),
        Org("PUT api/organizers/{organizer}/consent-texts", Json(new UpdateOrganizerConsentTextsRequest
        {
            DataProcessingText = "Ukázkový text souhlasu se zpracováním (matice).",
            PrivacyPolicyConsentText = "Ukázkový text potvrzení zásad (matice).",
            SelfDepartureText = "Ukázkový text souhlasu s odjezdem (matice).",
        })) with
        {
            Note = "the same invented texts every time, so the allowed call rewrites what is there; the admin does not act for the organizer (D-050)",
        },
        OrgRead("GET api/organizers/{organizer}/mail-status") with
        {
            Note = "the organizer's own summary of its mail: counts and states, no content (D-098); the admin reads the same summary",
        },
        Org("POST api/organizers/{organizer}/parent-erasure", Json(new EraseParentAccountRequest { ParentEmail = "nobody@tabormat.test" })) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "the ownership of the organizer is checked before the parent is looked up, so a foreign caller and the admin get 403 and no shared actor is erased; the rightful organizer gets 404 for an e-mail that is no parent of its own (the erasure itself: OrganizerParentErasureTests)",
        },
        OrgRead("GET api/organizers/{organizer}/registration-readiness") with { Note = "the opening conditions of a camp being created (B-027)" },
        OrgRead("GET api/organizers/{organizer}/invoice-numbering") with { Note = "template and next number of the organizer's invoice series (D-054)" },
        Org("PUT api/organizers/{organizer}/invoice-numbering", Json(new UpdateInvoiceNumberingRequest { Template = InvoiceNumberTemplate.Default })) with
        {
            Note = "rewritten with the default template and no next number: the series continues as it was (D-054)",
        },
        OrgRead("GET api/organizers/{organizer}/applications") with { Note = "the organizer's applications across camps (B-032)" },
        OrgRead("GET api/organizers/{organizer}/pending-documents") with { Note = "documents waiting for review across camps (B-032)" },
        OrgRead("GET api/organizers/{organizer}/unpaid-invoices") with { Note = "unpaid invoices across camps (B-032)" },
        OrgRead("GET api/organizers/{organizer}/mail-settings") with { Note = "how the e-mails are sent and where the replies go; the admin reads, the password is never in the answer (D-097)" },
        Org("PUT api/organizers/{organizer}/mail-settings", Json(new UpdateMailSettingsRequest { ReplyMode = MailReplyMode.ContactEmail })) with
        {
            Note = "the defaults every organizer already has (no own server, replies to the contact e-mail): nothing the other rows depend on changes (D-097)",
        },
        OrgRead("GET api/organizers/{organizer}/mail-settings/signature") with { Note = "the signature of the e-mails to parents, the saved one or the default from the profile (D-107); the admin reads" },
        Org("PUT api/organizers/{organizer}/mail-settings/signature", Json(new EmailSignatureRequest { Html = "<p>Authz matrix</p>", IncludeEventBlock = true })) with
        {
            Note = "saves a signature of the owner only (D-107); nothing the other rows depend on reads it",
        },
        OrgRead("GET api/organizers/{organizer}/home-page") with { Note = "the single event mode and the text of the public home page for the time there is no event; the admin reads" },
        Org("PUT api/organizers/{organizer}/home-page", Json(new HomePageSettingsRequest { SingleEventMode = false, NoEventText = null })) with
        {
            Note = "saves the defaults every organizer already has (the mode off, no text of his own): nothing the other rows depend on changes; a presentation only, the public list is untouched",
        },
        OrgRead("GET api/organizers/{organizer}/mail-settings/signature/default") with { Note = "the default signature built from the profile (D-107); the admin reads" },
        OrgRead("POST api/organizers/{organizer}/mail-settings/signature/preview", Json(new EmailSignatureRequest { Html = "<p>Authz matrix</p>", IncludeEventBlock = true })) with
        {
            Note = "a POST that only reads: the sanitized signature with a sample block of the event, nothing is saved (D-107); the admin may ask for it",
        },
        Org("POST api/organizers/{organizer}/mail-settings/smtp-test") with
        {
            Note = "the owner without a saved server gets a 409 before any connection is made; the admin does not test a server for the organizer (D-097)",
        },
        Org("GET api/organizers/{organizer}/mail-settings/mailbox") with
        {
            Note = "the organizer's own mailbox the platform downloads mail from (E5, D-100): owner only, the admin gets 403 for the read as well (the login of the mailbox is not his to see); the password is never in the answer",
        },
        Org("POST api/organizers/{organizer}/mail-settings/mailbox/test") with
        {
            Note = "the owner without a saved mailbox gets a 409 before any connection is made (with one, the tester of this suite refuses without connecting); the admin does not test it for the organizer (E5, D-100)",
        },
        Org("POST api/organizers/{organizer}/mail-settings/mailbox/poll-now") with
        {
            Note = "the owner without an enabled and tested mailbox gets a 409; nothing is downloaded in this suite (the background service does not run) (E5, D-100)",
        },
        Org("PUT api/organizers/{organizer}/mail-settings/mailbox", Json(new UpdateMailboxRequest
        {
            Protocol = MailboxProtocol.Imap,
            Host = "127.0.0.1",
            Port = 993,
            Security = OwnSmtpSecurity.SslOnConnect,
            Username = "authz-matrix",
            Password = "authz-matrix-password",
            Enabled = false,
        })) with
        {
            Note = "saved switched off on a loopback address (the suite allows private hosts), so nothing is ever connected to; the next row deletes it again (E5, D-100)",
        },
        Org("DELETE api/organizers/{organizer}/mail-settings/mailbox") with
        {
            Note = "deletes the mailbox of the row before; 204 also when there is none, so the order of the rows does not matter (E5, D-100)",
        },

        // ---- Mailbox of the organizer (D-098): the owner only, the admin gets 403 even on a read -----------------
        Mbx("GET api/organizers/{organizer}/inbox"),
        Mbx("GET api/organizers/{organizer}/inbox/threads"),
        Mbx("GET api/organizers/{organizer}/inbox/threads/{inboxThread}"),
        Mbx("GET api/organizers/{organizer}/inbox/unread-count"),
        Mbx("GET api/organizers/{organizer}/inbox/unread-count?campId={camp}"),
        Mbx("POST api/organizers/{organizer}/inbox/bulk",
            JsonWith(async c => new InboxBulkRequest { Ids = [await c.IdAsync("inboxEmail!")], Action = InboxBulkAction.Delete })) with
        {
            Note = "deletes a throwaway e-mail, never the shared one (B-283, D-103)",
        },
        Mbx("POST api/organizers/{organizer}/inbox/mark-all-read", Json(new InboxMarkAllReadRequest())) with
        {
            Note = "marks the whole mailbox read, which the other rows do not depend on (B-283, D-103)",
        },
        Mbx("GET api/organizers/{organizer}/inbox/{inboxEmail}"),
        Mbx("PATCH api/organizers/{organizer}/inbox/{inboxEmail}", Json(new UpdateInboxMessageRequest { IsRead = true })),
        Mbx("PUT api/organizers/{organizer}/inbox/{inboxEmail}/assignment", Json(new AssignInboxMessageRequest())) with
        {
            Note = "assigned to nothing: the shared e-mail stays unassigned for the other rows",
        },
        Mbx("GET api/organizers/{organizer}/inbox/{inboxEmail}/application-candidates"),
        Mbx("GET api/organizers/{organizer}/inbox/{inboxEmail}/attachments/{inboxAttachment}"),
        Mbx("POST api/organizers/{organizer}/inbox/{inboxEmail}/attachments/{inboxAttachment}/save-as-document",
            JsonWith(async c => new SaveInboxAttachmentAsDocumentRequest
            {
                ApplicationId = await c.IdAsync("application!"),
                RequiredDocumentId = await c.IdAsync("requiredDocument"),
            })) with
        {
            Note = "saved to a throwaway application without a document, not approved: nothing the other rows depend on changes (D-098)",
        },
        Mbx("POST api/organizers/{organizer}/inbox/{inboxEmail}/attachments/{inboxAttachment}/save-as-file",
            JsonWith(async c => new SaveInboxAttachmentAsFileRequest { ApplicationId = await c.IdAsync("application!") })) with
        {
            Note = "a copy in the files of a throwaway application (D-098)",
        },
        Mbx("POST api/organizers/{organizer}/inbox/{inboxEmail}/reply", ReplyForm()) with
        {
            Note = "queues an answer to the sender of the shared e-mail; the e-mail stays unassigned, so no history line of any application changes (D-098)",
        },
        Mbx("GET api/organizers/{organizer}/inbox/{inboxEmail}/source"),
        Mbx("DELETE api/organizers/{organizer}/inbox/{inboxEmail!}"),
        Mbx("DELETE api/organizers/{organizer}/inbox/{draftedInboxEmail!}/reply-draft") with
        {
            Note = "discards the draft an AI assistant left for a throwaway e-mail of A (D-120); nothing else changes",
        },

        // ---- Backups of the instance: its owner only, the admin gets 403 even on the read ----------------------------
        // A backup is of the whole instance, not of a tenant: the one organizer of a real instance is its owner (more organizers exist only on the test
        // switch Instance:AllowMultipleOrganizers), so both organizers pass. The download itself is anonymous by design (above).
        Org("GET api/backups") with { Allowed = [OrganizerA, OrganizerB], Note = "the overview of the backups of the instance; the admin never (D-050)" },
        Org("POST api/backups/download-link", Json(new { })) with
        {
            Allowed = [OrganizerA, OrganizerB],
            Note = "the empty password is a 400 of the service before any password check, so the row does not spend the lock of the sign-in of the shared actors",
        },

        // ---- Parent, health insurance, own account, authentication --------------------------------------------
        Par("GET api/parents/me/children") with { Allowed = [ParentA, ParentB], Note = "Each parent sees only their own private address book." },
        Par("POST api/parents/me/children", Json(new ChildProfileDto { FirstName = "Jana", LastName = "Testová" })) with { Allowed = [ParentA, ParentB], Note = "Creates a profile only for the caller." },
        Par("PUT api/parents/me/children/{childProfile!}", Json(new ChildProfileDto { FirstName = "Jana", LastName = "Testová" })),
        Par("DELETE api/parents/me/children/{childProfile!}"),
        Par("POST api/parents/me/children/from-application/{application!}", Json(new LinkChildApplicationRequest())),
        Par("POST api/parents/me/children/{childProfile!}/prefill", JsonWith(async c => new ChildPrefillRequest { CampId = await c.IdAsync("camp") })),
        Par("GET api/parents/me/applications") with { Allowed = [ParentA, ParentB, Admin], Note = "a list of the caller's own applications, no tenant parameter" },
        Any("GET api/health-insurance-companies", Everyone),
        Any("DELETE api/account", Everyone, Json(new { })) with
        {
            Note = "acts on the caller's own account; the empty body is rejected with 400 before any password check, so the shared actors stay alive (the erasure itself: AccountErasureTests)",
        },
        Any("GET api/auth/me", Everyone),
        Any("POST api/auth/change-password", Everyone, Json(new { })) with
        {
            Note = "acts on the caller's own credentials; the empty body is rejected with 400 before any password check",
        },
        Any("POST api/auth/revoke", Everyone, Json(new { })) with { Note = "acts on a token the caller sends; the empty body is rejected with 400" },
        OwnProfile("GET api/account/profile"),
        OwnProfile("PUT api/account/profile", Json(new ParentProfileRequest())),
        OwnProfile("POST api/account/contact-email/code", Json(new ParentContactCodeRequest { Email = "invalid" })),
        OwnProfile("PUT api/account/contact-email", Json(new ParentContactRequest { Email = "kontakt@tabormat.test" })),
        OwnProfile("DELETE api/account/contact-email"),
        Any("GET api/account/sign-in-methods", Everyone) with { Note = "how the caller signs in: his own password, Google link and passkeys" },
        Any("POST api/account/password", Everyone, Json(new { })) with
        {
            Note = "the first password of the caller's own account made by Google; the empty body is rejected with 400 before anything is read",
        },
        Any("POST api/account/external-logins/google", [ParentA, ParentB]) with
        {
            Note = "the start of the linking of the caller's own account with Google; organizers and the admin are refused 403, the parents get 409 here (no client set up in the shared database)",
            // Only parents sign in with Google: the admin hears the same sentence as an organizer, not D-050 (he acts on no one else's resource here).
            AdminRefusal = Tabormat.Infrastructure.GoogleSignIn.GoogleSignInService.OnlyParentText,
        },
        Any("POST api/account/external-logins/google/complete", Everyone, Json(new { })) with
        {
            Note = "links the caller's own account with the ticket of his own linking; the empty body is rejected with 400 (GoogleSignInTests)",
        },
        Any("DELETE api/account/external-logins/google", Everyone) with
        {
            Note = "unlinks the caller's own Google account; the shared actors have none and a password, so nothing changes",
        },
        Any("POST api/account/passkeys/options", [ParentA, ParentB]) with
        {
            Note = "the start of adding a passkey to the caller's own account (the parents signed in minutes ago, PasskeyTests covers an older sign-in); organizers and the admin are refused 403",
            AdminRefusal = Tabormat.Infrastructure.Passkeys.PasskeyService.OnlyParentText,
        },
        Any("POST api/account/passkeys", Everyone, Json(new { })) with
        {
            Note = "adds a passkey to the caller's own account with the answer to his own ceremony; the empty body is rejected with 400 (PasskeyTests)",
        },
        Any("DELETE api/account/passkeys/{passkey!}", Everyone) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "the throwaway passkey is parent A's; everybody else gets 404, pinned by the attack rows of NestedIdRows",
        },

        // ---- Public demo: the mail the demo kept instead of sending it --------------------------------------------------------
        Any("GET api/demo/emails", Everyone) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "outside a demo every caller gets 404; on the demo the organizer reads every e-mail and anybody else the e-mails to his own address (DemoMailTests)",
        },
        Any("GET api/demo/emails/{demoEmail!}", Everyone) with
        {
            NotFoundIsBusinessAnswer = true,
            Note = "the same: outside a demo every caller gets 404, an e-mail of another address is a 404 on the demo too (DemoMailTests)",
        },
    ];

    // Mixed-id requests: organizer B / parent B use the camp, application or organizer of their OWN tenant (campB,
    // applicationB, organizerB) in the route and put the id of a child or an item of tenant A into the route or the body.
    // The service has to refuse it (404 not found under that parent, 400 does not belong to it) or, for a bulk request,
    // report the item as failed and process nothing. A 400 is pinned by the reason the service gives, so a body that
    // fails validation cannot pass for a refusal. The bulk and export rows come with a control: the same request of
    // the rightful owner (organizer A on its own camp) must be processed, otherwise "nothing happened" would prove nothing.
    // The single-item rows need no control row: the owner's call of the same endpoint with the same body is in Rows.
    public static readonly IReadOnlyList<AuthzNestedRow> NestedIdRows =
    [
        Attack(Leader, "GET organizers/{organizerB}/consent-library", Expectation.Refusal(403)),
        Attack(Leader, "GET organizers/{organizerB}/camps", Expectation.Refusal(403)),
        Attack(Viewer, "GET organizers/{organizerB}/camps", Expectation.Refusal(403)),
        Attack(Leader, "GET camps/{campB}/participants", Expectation.Refusal(403)),
        Attack(Leader, "GET applications/{applicationB}/child", Expectation.Refusal(403)),
        Attack(Leader, "GET applications/{applicationB}/conversation", Expectation.Refusal(403)),
        Attack(Leader, "GET organizers/{organizer}/conversations?campId={campB}", Expectation.Refusal(404)),
        Attack(ParentA, "GET applications/{draft!}/conversation", Expectation.Refusal(404)),
        Attack(ParentB, "GET applications/{applicationB}/conversation/messages/{conversationMessage}/attachments/{conversationAttachment}", Expectation.Refusal(404)),
        Attack(OrganizerA, "GET applications/{application}/conversation/messages/{inboxEmail}/attachments/{conversationAttachment}", Expectation.Refusal(404)),
        Attack(ParentA, "GET applications/{application}/conversation/messages/{conversationMessage}/attachments/{applicationFile}", Expectation.Refusal(404)),
        Attack(Leader, "GET applications/{draft!}", Expectation.Refusal(404)),
        Attack(Leader, "GET camps/{camp}/participants?isPaid=false", Expectation.Refusal(403)),
        Attack(Leader, "GET applications/{applicationB}/documents/{document}/file", Expectation.Refusal(404)),
        Attack(Leader, "POST camps/{camp}/participants/bulk-email/preview", Expectation.Refusal(403), JsonWith(async c => new BulkEmailPreviewRequest
        {
            ApplicationId = await c.IdAsync("application"), Subject = "Připomenutí", Body = "{{missingItems}}"
        })),
        Attack(ParentB, "POST parents/me/children/from-application/{applicationB}", Expectation.Refusal(403),
            JsonWith(async c => new LinkChildApplicationRequest { ChildProfileId = await c.IdAsync("childProfile!") })),
        Attack(ParentA, "POST parents/me/children/{childProfile!}/prefill", Expectation.Refusal(403),
            JsonWith(async c => new ChildPrefillRequest { CampId = await c.IdAsync("camp"), IncludeSensitiveFromApplicationId = await c.IdAsync("applicationB") })),
        // Bulk endpoints: the camp is B's, the applications and invoices are A's.
        Attack(OrganizerB, "POST camps/{campB}/participants/bulk-status", Expectation.For(Denial.BulkItemsRejected), JsonWith(BulkReject)),
        Control(OrganizerA, "POST camps/{camp}/participants/bulk-status", Expectation.BulkProcessed(), JsonWith(BulkReject)),
        Attack(OrganizerB, "POST camps/{campB}/invoices/generate-bulk", Expectation.For(Denial.BulkItemsRejected), JsonWith(BulkGenerate)),
        Control(OrganizerA, "POST camps/{camp}/invoices/generate-bulk", Expectation.BulkProcessed(), JsonWith(BulkGenerate)),
        Control(OrganizerA, "POST invoices/send-bulk", Expectation.BulkProcessed(), JsonWith(async c => new BulkSendInvoiceRequest { InvoiceIds = [await c.IdAsync("invoice!")] })),
        Attack(OrganizerB, "POST camps/{campB}/participants/bulk-email", Expectation.Refusal(400, "příjemci"), BulkEmail()),
        Control(OrganizerA, "POST camps/{camp}/participants/bulk-email", Expectation.Exactly(202), BulkEmail()),
        Attack(OrganizerB, "POST camps/{campB}/participants/export-selected", Expectation.WithoutForeignData(AuthzScenario.ChildFirstName), JsonWith(SelectedApplication)),
        Control(OrganizerA, "POST camps/{camp}/participants/export-selected", Expectation.Containing(AuthzScenario.ChildFirstName), JsonWith(SelectedApplication)),
        Attack(OrganizerB, "POST camps/{campB}/participants/export-selected-excel", Expectation.WithoutForeignData(AuthzScenario.ChildFirstName), JsonWith(SelectedApplication)),
        Control(OrganizerA, "POST camps/{camp}/participants/export-selected-excel", Expectation.Containing(AuthzScenario.ChildFirstName), JsonWith(SelectedApplication)),
        Attack(OrganizerB, "POST camps/{campB}/participants/export-print-forms", Expectation.Refusal(404), JsonWith(SelectedApplication)),
        Control(OrganizerA, "POST camps/{camp}/participants/export-print-forms", Expectation.Exactly(200), JsonWith(SelectedApplication)),

        // Items of A's camp and applications under B's camp and application.
        Attack(OrganizerB, "GET camps/{campB}/photos/{photo}", Expectation.Refusal(404)),
        Attack(OrganizerB, "PUT camps/{campB}/photos/{photo}", Expectation.Refusal(404), Multipart("foto.png", "image/png", Png)),
        Attack(OrganizerB, "PUT camps/{campB}/photos/{photo}/cover", Expectation.Refusal(404)),
        Attack(OrganizerB, "DELETE camps/{campB}/photos/{photo}", Expectation.Refusal(404)),
        Attack(OrganizerB, "GET camps/{campB}/custom-fields/{customField}", Expectation.Refusal(404)),
        Attack(OrganizerB, "PUT camps/{campB}/custom-fields/{customField}", Expectation.Refusal(404), Json(new UpdateCustomFieldRequest { Label = "cizí pole" })),
        Attack(OrganizerB, "DELETE camps/{campB}/custom-fields/{customField}", Expectation.Refusal(404)),
        Attack(OrganizerB, "PUT camps/{campB}/required-documents/{requiredDocument}", Expectation.Refusal(404),
            Json(new UpdateRequiredDocumentRequest { Name = "cizí doklad", SubmissionRequired = false })),
        Attack(OrganizerB, "DELETE camps/{campB}/required-documents/{requiredDocument}", Expectation.Refusal(404)),
        Attack(OrganizerB, "GET camps/{campB}/email-templates/{templateCode}/preview?applicationId={application}", Expectation.Refusal(404, "nenalezena")),
        Attack(OrganizerB, "PATCH applications/{applicationB}/documents/{document}/review", Expectation.Refusal(404),
            Json(new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved })),
        Attack(OrganizerB, "PUT applications/{applicationB}/documents/{document}/issued-on", Expectation.Refusal(404),
            Json(new SetDocumentIssuedOnRequest { IssuedOn = new DateTime(2026, 1, 15) })),
        Attack(OrganizerB, "PUT applications/{applicationB}/documents/{document}/original", Expectation.Refusal(404),
            Json(new SetDocumentOriginalRequest { State = DocumentOriginalState.Presented })),
        Attack(ParentB, "GET applications/{applicationB}/documents/{document}/file", Expectation.Refusal(404)),
        Attack(ParentB, "DELETE applications/{applicationB}/documents/{document}", Expectation.Refusal(404, "nepatří")),
        Attack(ParentB, "POST applications/{applicationB}/documents", Expectation.Refusal(400, "nepatří"),
            Multipart("potvrzeni.pdf", "application/pdf", AuthzScenario.Pdf, ("requiredDocumentId", "{requiredDocument}"))),
        Attack(ParentB, "POST applications/{applicationB}/custom-fields/{fileField}/file", Expectation.Refusal(400, "nepatří"),
            Multipart("posudek.pdf", "application/pdf", AuthzScenario.Pdf)),
        Attack(ParentB, "GET applications/{applicationB}/custom-fields/{fileField}/file", Expectation.Refusal(404)),
        Attack(ParentB, "PUT applications/{applicationB}/custom-fields", Expectation.Refusal(400, "nepatří"), JsonWith(async c => new UpdateCustomFieldValuesRequest
        {
            Values = [new CustomFieldValueItemRequest { CustomFieldId = await c.IdAsync("customField"), Value = "cizí" }],
        })),

        // The lists across camps (B-032): B asks under its own organizer id for A's camp; the camp filter only narrows B's
        // own camps, so nothing of A comes back. The control is A's own call with the same filter, one page of 100: the
        // throwaway invoices of other rows share the due date of the scenario's invoice, so a page of 20 may not reach it.
        Attack(OrganizerB, "GET organizers/{organizerB}/applications?campId={camp}&pageSize=100", Expectation.WithoutForeignData(AuthzScenario.ChildFirstName)),
        Control(OrganizerA, "GET organizers/{organizer}/applications?campId={camp}&pageSize=100", Expectation.Containing(AuthzScenario.ChildFirstName)),
        Attack(OrganizerB, "GET organizers/{organizerB}/pending-documents?campId={camp}&pageSize=100", Expectation.WithoutForeignData(AuthzScenario.ChildFirstName)),
        Control(OrganizerA, "GET organizers/{organizer}/pending-documents?campId={camp}&pageSize=100", Expectation.Containing(AuthzScenario.ChildFirstName)),
        Attack(OrganizerB, "GET organizers/{organizerB}/unpaid-invoices?campId={camp}&pageSize=100", Expectation.WithoutForeignData(AuthzScenario.ChildFirstName)),
        Control(OrganizerA, "GET organizers/{organizer}/unpaid-invoices?campId={camp}&pageSize=100", Expectation.Containing(AuthzScenario.ChildFirstName)),

        // The mailbox and the "Další soubory" (D-098): B asks under its own organizer id for the e-mail of A, A saves into an application of B,
        // and B reaches for a file or a document of A's application through its own application. The controls are A's own saves, which must succeed.
        Attack(OrganizerB, "GET organizers/{organizerB}/inbox/{inboxEmail}", Expectation.Refusal(404)),
        Attack(OrganizerB, "GET organizers/{organizerB}/inbox/{inboxEmail}/attachments/{inboxAttachment}", Expectation.Refusal(404)),
        Attack(OrganizerB, "GET organizers/{organizerB}/inbox/{inboxEmail}/source", Expectation.Refusal(404)),
        Attack(OrganizerB, "GET organizers/{organizerB}/inbox/threads/{inboxThread}", Expectation.Refusal(404, MailThreadService.ThreadNotFound)),
        Attack(OrganizerB, "GET organizers/{organizerB}/inbox/threads/{applicationThread}", Expectation.Refusal(404, MailThreadService.ThreadNotFound)),
        Attack(OrganizerB, "GET applications/{applicationB}/mail-threads/{applicationThread}", Expectation.Refusal(404, MailThreadService.ThreadNotFound)),
        Control(OrganizerA, "GET organizers/{organizer}/inbox/threads/{applicationThread}", Expectation.Exactly(200)),
        Attack(OrganizerB, "DELETE organizers/{organizerB}/inbox/{inboxEmail}", Expectation.Refusal(404)),
        Attack(OrganizerB, "POST organizers/{organizerB}/inbox/{inboxEmail}/reply", Expectation.Refusal(404), ReplyForm()),
        Attack(OrganizerB, "DELETE organizers/{organizerB}/inbox/{draftedInboxEmail!}/reply-draft", Expectation.Refusal(404)),
        Control(OrganizerA, "DELETE organizers/{organizer}/inbox/{draftedInboxEmail!}/reply-draft", Expectation.Exactly(204)),
        Control(OrganizerA, "POST organizers/{organizer}/inbox/{inboxEmail}/reply", Expectation.Exactly(202), ReplyForm()),
        Attack(OrganizerB, "POST organizers/{organizerB}/inbox/{inboxEmail}/attachments/{inboxAttachment}/save-as-file", Expectation.Refusal(404),
            JsonWith(async c => new SaveInboxAttachmentAsFileRequest { ApplicationId = await c.IdAsync("applicationB") })),
        Attack(OrganizerA, "POST organizers/{organizer}/inbox/{inboxEmail}/attachments/{inboxAttachment}/save-as-file",
            Expectation.Refusal(404, ResourceAccess.ApplicationNotFound),
            JsonWith(async c => new SaveInboxAttachmentAsFileRequest { ApplicationId = await c.IdAsync("applicationB") })),
        Control(OrganizerA, "POST organizers/{organizer}/inbox/{inboxEmail}/attachments/{inboxAttachment}/save-as-file", Expectation.Exactly(201),
            JsonWith(async c => new SaveInboxAttachmentAsFileRequest { ApplicationId = await c.IdAsync("application!") })),
        Attack(OrganizerA, "POST organizers/{organizer}/inbox/{inboxEmail}/attachments/{inboxAttachment}/save-as-document",
            Expectation.Refusal(404, ResourceAccess.ApplicationNotFound),
            JsonWith(async c => new SaveInboxAttachmentAsDocumentRequest
            {
                ApplicationId = await c.IdAsync("applicationB"), RequiredDocumentId = await c.IdAsync("requiredDocument"),
            })),
        Control(OrganizerA, "POST organizers/{organizer}/inbox/{inboxEmail}/attachments/{inboxAttachment}/save-as-document", Expectation.Exactly(201),
            JsonWith(async c => new SaveInboxAttachmentAsDocumentRequest
            {
                ApplicationId = await c.IdAsync("application!"), RequiredDocumentId = await c.IdAsync("requiredDocument"),
            })),
        Attack(ParentB, "GET camps/{campB}/parent-info/attachments/{parentInfoAttachment}", Expectation.Refusal(404)),
        Attack(OrganizerB, "DELETE camps/{campB}/parent-info/attachments/{parentInfoAttachment}", Expectation.Refusal(404)),
        Attack(ParentB, "GET applications/{applicationB}/files/{applicationFile}/file", Expectation.Refusal(404)),
        Attack(OrganizerB, "DELETE applications/{applicationB}/files/{applicationFile}", Expectation.Refusal(404)),

        // What a parent and an organizer add to the "Další soubory" (B-290, B-291, D-103): the parent never deletes what the organizer saved, B cannot add to or
        // delete from the application of A through its own, a draft is no place for a file of the parent and does not exist for the organizer. The controls are
        // the rightful adds, which must succeed.
        Attack(ParentA, "DELETE applications/{application}/files/{applicationFile}/by-parent", Expectation.Refusal(403, ApplicationFileService.ParentCannotDeleteError)),
        Attack(ParentB, "DELETE applications/{applicationB}/files/{applicationFile}/by-parent", Expectation.Refusal(404, ApplicationFileService.FileNotFound)),
        Attack(ParentB, "POST applications/{application!}/files/by-parent", Expectation.Refusal(403),
            Multipart("potvrzeni.pdf", "application/pdf", AuthzScenario.Pdf)),
        Attack(ParentA, "POST applications/{draft!}/files/by-parent", Expectation.Refusal(400, ApplicationFileService.ParentDraftError),
            Multipart("potvrzeni.pdf", "application/pdf", AuthzScenario.Pdf)),
        Attack(OrganizerA, "POST applications/{draft!}/files", Expectation.Refusal(404, ResourceAccess.ApplicationNotFound),
            Multipart("smlouva.pdf", "application/pdf", AuthzScenario.Pdf)),
        Attack(OrganizerB, "POST applications/{application!}/files", Expectation.Refusal(403),
            Multipart("smlouva.pdf", "application/pdf", AuthzScenario.Pdf)),
        Control(ParentA, "POST applications/{application!}/files/by-parent", Expectation.Exactly(201),
            Multipart("potvrzeni.pdf", "application/pdf", AuthzScenario.Pdf)),
        Control(OrganizerA, "POST applications/{application!}/files", Expectation.Exactly(201),
            Multipart("smlouva.pdf", "application/pdf", AuthzScenario.Pdf, ("note", "matice"))),
        Attack(OrganizerB, "DELETE applications/{applicationB}/documents/{document}/uploaded-by-organizer", Expectation.Refusal(404, "nepatří")),

        // The grants of AI applications (D-108): the grant is organizer A's, nobody else sees or disconnects it. The control is A's own disconnect.
        Attack(OrganizerB, "DELETE mcp/grants/{mcpGrant!}", Expectation.Refusal(404)),
        Attack(ParentA, "DELETE mcp/grants/{mcpGrant!}", Expectation.Refusal(404)),
        Attack(Admin, "DELETE mcp/grants/{mcpGrant!}", Expectation.Refusal(404)),
        Control(OrganizerA, "DELETE mcp/grants/{mcpGrant!}", Expectation.Exactly(204)),

        // The passkeys of parents: the passkey is parent A's, nobody else deletes it or learns it exists. The control is A's own deletion.
        Attack(ParentB, "DELETE account/passkeys/{passkey!}", Expectation.Refusal(404)),
        Attack(OrganizerA, "DELETE account/passkeys/{passkey!}", Expectation.Refusal(404)),
        Attack(Admin, "DELETE account/passkeys/{passkey!}", Expectation.Refusal(404)),
        Control(ParentA, "DELETE account/passkeys/{passkey!}", Expectation.Exactly(204)),

        // The keys of the REST API: the key is organizer A's, another organizer does not revoke it and does not learn it exists.
        Attack(OrganizerB, "DELETE api-keys/{apiKey!}", Expectation.Refusal(404)),
        Control(OrganizerA, "DELETE api-keys/{apiKey!}", Expectation.Exactly(204)),

        // The proposals of AI assistants (D-123): the proposal is organizer A's; nobody else reads, uses or discards it, and the refusal does not tell it exists. The controls are A's own.
        Attack(OrganizerB, "GET mcp/proposals/{mcpProposal!}", Expectation.Refusal(404)),
        Attack(ParentA, "GET mcp/proposals/{mcpProposal!}", Expectation.Refusal(404)),
        Attack(Admin, "GET mcp/proposals/{mcpProposal!}", Expectation.Refusal(404)),
        Control(OrganizerA, "GET mcp/proposals/{mcpProposal!}", Expectation.Exactly(200)),
        Attack(OrganizerB, "POST mcp/proposals/{mcpProposal!}/apply", Expectation.Refusal(404), Json(new ApplyMcpProposalRequest { ConfirmChanged = true })),
        Attack(ParentA, "POST mcp/proposals/{mcpProposal!}/apply", Expectation.Refusal(404), Json(new ApplyMcpProposalRequest { ConfirmChanged = true })),
        Attack(Admin, "POST mcp/proposals/{mcpProposal!}/apply", Expectation.Refusal(404), Json(new ApplyMcpProposalRequest { ConfirmChanged = true })),
        Control(OrganizerA, "POST mcp/proposals/{mcpProposal!}/apply", Expectation.Exactly(200), Json(new ApplyMcpProposalRequest { ConfirmChanged = true })),
        Attack(OrganizerB, "DELETE mcp/proposals/{mcpProposal!}", Expectation.Refusal(404)),
        Attack(ParentA, "DELETE mcp/proposals/{mcpProposal!}", Expectation.Refusal(404)),
        Attack(Admin, "DELETE mcp/proposals/{mcpProposal!}", Expectation.Refusal(404)),
        Control(OrganizerA, "DELETE mcp/proposals/{mcpProposal!}", Expectation.Exactly(204)),
    ];

    private static AuthzNestedRow Attack(Actor actor, string endpoint, Expectation expected, Body? body = null) =>
        NestedRow(actor, endpoint, expected, body, isControl: false);

    private static AuthzNestedRow Control(Actor actor, string endpoint, Expectation expected, Body? body = null) =>
        NestedRow(actor, endpoint, expected, body, isControl: true);

    private static AuthzNestedRow NestedRow(Actor actor, string endpoint, Expectation expected, Body? body, bool isControl)
    {
        var space = endpoint.IndexOf(' ', StringComparison.Ordinal);
        return new AuthzNestedRow(actor, new HttpMethod(endpoint[..space]), "api/" + endpoint[(space + 1)..], body, expected, isControl);
    }

    // Rejecting is a status change the owner can complete for a fresh application (approving needs the parent's consents).
    private static async Task<object> BulkReject(AuthzContext context) => new BulkStatusChangeRequest
    {
        ApplicationIds = [await context.IdAsync("application!")],
        NewStatus = ApplicationStatus.Rejected,
        RejectionReason = "matice",
    };

    private static async Task<object> BulkGenerate(AuthzContext context) =>
        new BulkGenerateInvoiceRequest { ApplicationIds = [await context.IdAsync("approvedApplication!")] };

    // The text only: the attachments of a reply are the form files named "attachments", which the matrix does not need.
    private static Body ReplyForm() => _ => Task.FromResult<HttpContent>(new MultipartFormDataContent { { new StringContent("Děkujeme za zprávu."), "Body" } });

    private static Body BulkEmail() =>
        Multipart("priloha.pdf", "application/pdf", AuthzScenario.Pdf, ("Subject", "Matice"), ("Body", "Zpráva"), ("ApplicationIds", "{application}"));

    private static CreateCampRequest NewCamp() => new()
    {
        Name = $"Matice {Guid.NewGuid():N}"[..20],
        StartDate = DateTime.UtcNow.Date.AddMonths(3),
        EndDate = DateTime.UtcNow.Date.AddMonths(3).AddDays(7),
        Capacity = 20,
        Price = 1000m,
    };

    private static async Task<object> SelectedApplication(AuthzContext context) =>
        new ExportPrintFormsRequest { ApplicationIds = [await context.IdAsync("application")] };

    private static AuthzRow Make(Gate gate, string endpoint, Body? body, Actor[] allowed)
    {
        var space = endpoint.IndexOf(' ', StringComparison.Ordinal);
        return new AuthzRow
        {
            Verb = new HttpMethod(endpoint[..space]),
            Route = endpoint[(space + 1)..],
            Gate = gate,
            Allowed = allowed,
            Body = body,
        };
    }

    /// <summary>RequireOrganizer, a write: only the owning organizer; the policy admits the admin, the service refuses him (D-050).</summary>
    private static AuthzRow Org(string endpoint, Body? body = null) => Make(Gate.Organizer, endpoint, body, [OrganizerA]);

    /// <summary>RequireOrganizer, a read (also a POST that only reads: export, price preview): the owning organizer and the admin.</summary>
    private static AuthzRow OrgRead(string endpoint, Body? body = null) => Make(Gate.Organizer, endpoint, body, [OrganizerA, Admin]);

    /// <summary>
    /// RequireOrganizer, the mailbox of the organizer (D-098): the owner only, read or write. The policy admits the admin, the service refuses him
    /// with the message of the mailbox, which the row pins (<see cref="AuthzRow.AdminRefusal"/>).
    /// </summary>
    private static AuthzRow Mbx(string endpoint, Body? body = null) =>
        Make(Gate.Organizer, endpoint, body, [OrganizerA]) with { AdminRefusal = ResourceAccess.MailboxAdminDenied };

    /// <summary>
    /// RequireOrganizer, a setting of the whole instance (the AI assistant): every organizer of the instance owns it, so both organizers of the test instance pass; the
    /// policy admits the admin and the service refuses him with its own message.
    /// </summary>
    private static AuthzRow OrgInstance(string endpoint, Body? body = null) =>
        Make(Gate.Organizer, endpoint, body, [OrganizerA, OrganizerB]) with
        {
            AdminRefusal = Tabormat.Api.Mcp.McpInstanceSettingsService.NoOrganizerText,
            Note = "instance-wide: both organizers of the test instance own it",
        };

    /// <summary>RequireParent, a write: the owning parent only; the service compares the application's parent with the caller and refuses the admin (D-050).</summary>
    private static AuthzRow Par(string endpoint, Body? body = null) => Make(Gate.Parent, endpoint, body, [ParentA]);

    private static AuthzRow OwnProfile(string endpoint, Body? body = null) => Par(endpoint, body) with
    {
        Allowed = [ParentA, ParentB],
        AdminRefusal = Tabormat.Infrastructure.Services.ParentProfileService.OnlyParent,
        Note = "acts only on the authenticated parent's own profile and verified mail settings, without a tenant or user id",
    };

    /// <summary>A plain [Authorize]: the service decides, <paramref name="allowed"/> lists who gets through.</summary>
    private static AuthzRow Any(string endpoint, Actor[] allowed, Body? body = null) => Make(Gate.Authenticated, endpoint, body, allowed);

    private static IReadOnlyDictionary<string, string> Index(params (string Endpoint, string Reason)[] entries) =>
        entries.ToDictionary(
            e => { var space = e.Endpoint.IndexOf(' ', StringComparison.Ordinal); return AuthzRow.EndpointKey(e.Endpoint[..space], e.Endpoint[(space + 1)..]); },
            e => e.Reason);

    private static Body Json(object value) => _ => Task.FromResult<HttpContent>(JsonContent.Create(value));

    private static Body JsonLazy(Func<object> value) => _ => Task.FromResult<HttpContent>(JsonContent.Create(value()));

    private static Body JsonWith(Func<AuthzContext, Task<object>> value) => async c => JsonContent.Create(await value(c));

    private static Body Multipart(string fileName, string contentType, byte[] bytes, params (string Name, string Value)[] fields) =>
        async c =>
        {
            var form = new MultipartFormDataContent();
            foreach (var (name, value) in fields)
            {
                form.Add(new StringContent(await c.ResolveAsync(value)), name);
            }
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(file, "file", fileName);
            return form;
        };

    private static string FutureDate(int days) =>
        DateTime.UtcNow.Date.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
