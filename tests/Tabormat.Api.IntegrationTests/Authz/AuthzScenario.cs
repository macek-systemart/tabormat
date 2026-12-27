using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.IntegrationTests.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Authz;

/// <summary>Who sends the request in the authorization matrix. Two tenants of each kind plus the platform admin.</summary>
public enum Actor
{
    Anonymous,
    OrganizerA,
    OrganizerB,
    ParentA,
    ParentB,
    Admin,
    Leader,
    Viewer,
}

/// <summary>
/// Two tenants built once per fixture: organizer A (open camp with a required document, a text and a
/// File custom field, a submitted and approved application of parent A with a document, a custom-field file and an
/// invoice), organizer B, parent B and the admin. Resources are named by tokens (<c>{camp}</c>) that a row's route
/// and body use. A token with a trailing <c>!</c> (<c>{camp!}</c>) is a throwaway created on demand for the one request
/// that uses it, so a destructive or state-changing call of the owner or the admin never spoils another row.
/// </summary>
public sealed class AuthzScenario
{
    public const string TemplateCode = "application_confirmed";
    public const string OrganizationName = "IT Tábory z.s.";

    /// <summary>First name of the child of tenant A's application; the mixed-id rows look for it in answers that must not contain it.</summary>
    public const string ChildFirstName = "Ondřej";

    public static readonly byte[] Pdf = "%PDF-1.4 authz matrix"u8.ToArray();

    private readonly Dictionary<string, string> _shared = new(StringComparer.Ordinal);
    private readonly Dictionary<Actor, ApiSession> _sessions = new();
    private readonly Queue<Guid> _throwawayDrafts = new();

    private AuthzScenario(TabormatApiFactory factory) => Factory = factory;

    public TabormatApiFactory Factory { get; }

    public HttpClient Anonymous { get; private set; } = null!;

    /// <summary>
    /// When set, the throwaway behind <c>{camp!}</c> is this camp instead of a new one: the sweep of the text channels (<see cref="Mcp.McpTextChannelSweepTests"/>) makes every call land on
    /// the one camp that has an application of a parent, so what a call writes and what a later call sends can meet. Only the world of that sweep sets it.
    /// </summary>
    public Guid? FreshCampOverride { get; set; }

    public ApiSession OrganizerA => _sessions[Actor.OrganizerA];

    public ApiSession ParentA => _sessions[Actor.ParentA];

    public ApiSession Admin => _sessions[Actor.Admin];

    public HttpClient ClientOf(Actor actor) => actor == Actor.Anonymous ? Anonymous : _sessions[actor].Client;

    /// <summary>The signed-in session of an actor (not the anonymous one): what the MCP tests need to connect an AI client as that user.</summary>
    public ApiSession SessionOf(Actor actor) => _sessions[actor];

    public string Shared(string token) =>
        _shared.TryGetValue(token, out var value) ? value : throw new InvalidOperationException($"Unknown scenario token {{{token}}}.");

    public async Task AddTeamAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var hash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().HashPassword(Sessions.Password);
        foreach (var (actor, role) in new[] { (Actor.Leader, TeamRole.Leader), (Actor.Viewer, TeamRole.Viewer) })
        {
            var user = new User
            {
                Id = Guid.NewGuid(), Email = Sessions.UniqueEmail("team"), Role = UserRole.Organizer,
                PasswordHash = hash, SecurityStamp = Guid.NewGuid(), EmailVerifiedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            await Factory.WithDbAsync(async db =>
            {
                db.OrganizerMembers.Add(new OrganizerMember
                {
                    User = user, UserId = user.Id, OrganizerId = OrganizerA.OrganizerId!.Value,
                    Role = role, FullName = "Alex Test", IsActive = true
                });
                await db.SaveChangesAsync();
            });
            _sessions[actor] = await Factory.LoginAsync(user.Email, Sessions.Password);
        }
    }

    public static async Task<AuthzScenario> BuildAsync(TabormatApiFactory factory)
    {
        var scenario = new AuthzScenario(factory) { Anonymous = factory.CreateClient() };
        scenario._sessions[Actor.Admin] = await factory.LoginAdminAsync();
        var organizerA = await factory.RegisterOrganizerAsync();
        scenario._sessions[Actor.OrganizerA] = organizerA;
        scenario._sessions[Actor.OrganizerB] = await factory.RegisterOrganizerAsync();
        scenario._sessions[Actor.ParentA] = await factory.RegisterParentAsync();
        scenario._sessions[Actor.ParentB] = await factory.RegisterParentAsync();
        var organizerId = organizerA.OrganizerId!.Value;
        scenario._shared["organizer"] = organizerId.ToString();

        // Tenant B owns a camp, and parent B an application in it: the own resources of the mixed-id rows (AuthzMatrix.NestedIdRows).
        var organizerB = scenario._sessions[Actor.OrganizerB];
        scenario._shared["organizerB"] = organizerB.OrganizerId!.Value.ToString();
        var campB = await factory.SeedCampAsync(organizerB);
        scenario._shared["campB"] = campB.ToString();
        scenario._shared["applicationB"] =
            (await factory.SeedApprovedApplicationAsync(campB, scenario._sessions[Actor.ParentB], ApplicationStatus.New)).ToString();
        scenario._shared["templateCode"] = TemplateCode;

        // One e-mail with a PDF attachment in organizer A's mailbox (its raw message is a file of the storage, as the processor leaves it).
        var (inboxEmailId, inboxAttachmentId) = await scenario.SeedInboxEmailAsync();
        scenario._shared["inboxEmail"] = inboxEmailId.ToString();
        scenario._shared["inboxAttachment"] = inboxAttachmentId.ToString();
        scenario._shared["inboxThread"] = inboxEmailId.ToString();

        // The privacy policy and the consent texts let organizer A open registration, the billing details let it issue an invoice.
        await organizerA.SetLegalTextsAsync();
        await factory.CompleteBillingAsync(organizerA);

        var campId = await organizerA.CreateOpenCampAsync(c => c.Capacity = 1000);
        scenario._shared["camp"] = campId.ToString();
        scenario._shared["parentInfoAttachment"] = (await scenario.SeedParentInfoAttachmentAsync(campId)).ToString();
        var requiredDocumentId = await organizerA.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        scenario._shared["requiredDocument"] = requiredDocumentId.ToString();
        scenario._shared["photo"] = (await AddPhotoAsync(organizerA, campId)).ToString();
        scenario._shared["customField"] = (await CreateCustomFieldAsync(organizerA, campId, CustomFieldType.ShortText, "Alergie")).ToString();
        var fileFieldId = await CreateCustomFieldAsync(organizerA, campId, CustomFieldType.File, "Lékařský posudek");
        scenario._shared["fileField"] = fileFieldId.ToString();
        await PutEmailTemplateAsync(organizerA, campId);

        var parentA = scenario._sessions[Actor.ParentA];
        // The file answer is uploaded while the application is still a draft: once it is sent a parent no longer uploads (D-143).
        var applicationId = await parentA.CreateFilledDraftAsync(campId, ChildFirstName);
        await CampFlow.EnsureAsync(await UploadCustomFieldFileAsync(parentA, applicationId, fileFieldId),
            HttpStatusCode.OK, "custom field file");
        await CampFlow.EnsureAsync(await parentA.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");
        scenario._shared["application"] = applicationId.ToString();
        scenario._shared["document"] = (await UploadDocumentAsync(parentA, applicationId, requiredDocumentId)).ToString();
        scenario._shared["applicationFile"] = (await scenario.SeedApplicationFileAsync(applicationId)).ToString();
        using (var scope = factory.Services.CreateScope())
        {
            var (message, error, _) = await scope.ServiceProvider.GetRequiredService<IApplicationConversationService>().SendAsync(
                applicationId, parentA.UserId, false, new SendConversationMessageRequest { ClientMessageId = Guid.NewGuid() },
                [new("dotaz.pdf", "application/pdf", Pdf.Length, () => new MemoryStream(Pdf))]);
            if (message is null) throw new InvalidOperationException($"Seeding a conversation failed: {error}");
            scenario._shared["conversationMessage"] = message.Id.ToString();
            scenario._shared["conversationAttachment"] = message.Attachments.Single().Id.ToString();
        }
        await CampFlow.EnsureAsync(
            await organizerA.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        scenario._shared["invoice"] = (await organizerA.GenerateInvoiceAsync(applicationId)).InvoiceId.ToString();
        // The conversation of one of the e-mails that the steps above sent about the application.
        scenario._shared["applicationThread"] = (await factory.WithDbAsync(db => db.ApplicationEmailLogs
            .Where(l => l.ApplicationId == applicationId).OrderBy(l => l.SentAt).ThenBy(l => l.Id).Select(l => l.ThreadKey).FirstAsync())).ToString();

        scenario._shared["snippet"] = (await scenario.CreateSnippetOfOrganizerAAsync()).ToString();
        return scenario;
    }

    private static async Task<Guid> AddPhotoAsync(ApiSession organizer, Guid campId)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Tabormat.Tests.TestDoubles.TestImages.Png(2, 2)), "file", "foto.png" } };
        using var response = await organizer.Client.PostAsync($"/api/camps/{campId}/photos", form);
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "gallery photo");
        return (await response.Content.ReadFromJsonAsync<CampMediaResponse>())!.Photos.Last().Id;
    }

    private static async Task<Guid> CreateCustomFieldAsync(ApiSession organizer, Guid campId, CustomFieldType fieldType, string label)
    {
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = fieldType, Label = label });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, $"custom field {fieldType}");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    private static async Task PutEmailTemplateAsync(ApiSession organizer, Guid campId)
    {
        var response = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/email-templates/{TemplateCode}",
            new UpsertCampEmailTemplateRequest { Subject = "Přihláška přijata", Body = "Děkujeme za přihlášku." });
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "custom e-mail template");
    }

    private static async Task<Guid> UploadDocumentAsync(ApiSession parent, Guid applicationId, Guid requiredDocumentId)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(requiredDocumentId.ToString()), "requiredDocumentId");
        form.Add(PdfPart(), "file", "potvrzeni.pdf");
        var response = await parent.Client.PostAsync($"/api/applications/{applicationId}/documents", form);
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "upload application document");
        return (await response.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
    }

    private static async Task<HttpResponseMessage> UploadCustomFieldFileAsync(ApiSession parent, Guid applicationId, Guid fieldId)
    {
        using var form = new MultipartFormDataContent();
        form.Add(PdfPart(), "file", "posudek.pdf");
        return await parent.Client.PostAsync($"/api/applications/{applicationId}/custom-fields/{fieldId}/file", form);
    }

    /// <summary>A request of parent A to correct the first name of his application: the throwaway behind a <c>{changeRequest!}</c> token.</summary>
    private async Task<Guid> CreatePendingChangeRequestAsync(Guid applicationId)
    {
        var response = await ParentA.Client.PostAsJsonAsync($"/api/applications/{applicationId}/change-requests",
            new CreateChangeRequestRequest { FirstName = "Opravené", Note = "překlep" });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "change request");
        return (await response.Content.ReadFromJsonAsync<ChangeRequestResponse>())!.Id;
    }

    /// <summary>A bus to the event that organizer A offers: the throwaway behind a <c>{transportOption!}</c> token.</summary>
    private async Task<Guid> CreateTransportOptionAsync(Guid campId)
    {
        var response = await OrganizerA.Client.PostAsJsonAsync($"/api/camps/{campId}/transport-options",
            new CreateTransportOptionRequest { Direction = TransportDirection.Outbound, Name = $"Autobus {Guid.NewGuid():N}"[..16], Place = "Hlavní nádraží", Time = new TimeOnly(7, 30) });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "transport option");
        return (await response.Content.ReadFromJsonAsync<TransportOptionResponse>())!.Id;
    }

    private static ByteArrayContent PdfPart()
    {
        var part = new ByteArrayContent(Pdf);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return part;
    }

    /// <summary>A passkey of parent A, put straight into the database: who may delete it does not depend on the key (PasskeyTests registers real ones).</summary>
    private Task<Guid> SeedPasskeyOfParentAAsync() =>
        Factory.WithDbAsync(async db =>
        {
            var passkey = new Tabormat.Domain.Entities.PasskeyCredential
            {
                Id = Guid.NewGuid(),
                UserId = ParentA.UserId,
                CredentialId = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32),
                PublicKey = [0xA0],
                Name = "Matice",
                CreatedAt = DateTime.UtcNow,
            };
            db.PasskeyCredentials.Add(passkey);
            await db.SaveChangesAsync();
            return passkey.Id;
        });

    /// <summary>Creates the throwaway behind a <c>{name!}</c> token. <paramref name="context"/> shares the dependencies of one request.</summary>
    public async Task<string> CreateFreshAsync(string token, AuthzContext context)
    {
        var campId = Guid.Parse(Shared("camp"));
        switch (token)
        {
            case "organizer!":
                return (await Factory.RegisterOrganizerAsync()).OrganizerId!.Value.ToString();
            case "camp!":
                return (FreshCampOverride ?? await Factory.SeedCampAsync(OrganizerA)).ToString();
            case "childProfile!":
                return await Factory.WithDbAsync(async db =>
                {
                    var profile = new ChildProfile { Id = Guid.NewGuid(), ParentId = ParentA.UserId, FirstName = ChildFirstName, LastName = "Testovací" };
                    db.ChildProfiles.Add(profile);
                    await db.SaveChangesAsync();
                    return profile.Id.ToString();
                });
            case "application!":
                return (await Factory.SeedApprovedApplicationAsync(campId, ParentA, ApplicationStatus.New)).ToString();
            case "approvedApplication!":
                return (await Factory.SeedApprovedApplicationAsync(campId, ParentA)).ToString();
            case "waitlistedApplication!":
                // The camp of the scenario has places to spare, so a waiting application can be offered one (D-128).
                return (await Factory.SeedApprovedApplicationAsync(campId, ParentA, ApplicationStatus.Waitlisted)).ToString();
            case "offeredApplication!":
                var offered = await Factory.SeedApprovedApplicationAsync(campId, ParentA, ApplicationStatus.Waitlisted);
                await CampFlow.EnsureAsync(await OrganizerA.Client.PostAsync($"/api/applications/{offered}/waitlist-offer", null), HttpStatusCode.Created, "offer a place");
                return offered.ToString();
            case "draft!":
                await ForgetOldDraftsAsync();
                return Remember(await SeedDraftAsync(campId)).ToString();
            case "document!":
                return (await SeedDocumentAsync(await context.IdAsync("application!"))).ToString();
            case "draftDocument!":
                return (await SeedDocumentAsync(await context.IdAsync("draft!"))).ToString();
            case "originalApplication!":
                // An application of an event of its own (W1, D-141): the type of its document asks for the paper original, which no other test of the shared event should have to care about.
                return (await Factory.SeedApprovedApplicationAsync(await Factory.SeedCampAsync(OrganizerA), ParentA, ApplicationStatus.New)).ToString();
            case "originalDocument!":
                return (await SeedDocumentThatAsksForTheOriginalAsync(await context.IdAsync("originalApplication!"))).ToString();
            case "requiredDocument!":
                return (await OrganizerA.CreateRequiredDocumentAsync(
                    await context.IdAsync("camp!"), submissionRequired: false, $"Doklad {Guid.NewGuid():N}")).ToString();
            case "photo!":
                return (await AddPhotoAsync(OrganizerA, await context.IdAsync("camp!"))).ToString();
            case "campWithPoster!":
                var withPoster = await context.IdAsync("camp!");
                using (var form = new MultipartFormDataContent { { PdfPart(), "file", "plakat.pdf" } })
                    await CampFlow.EnsureAsync(await OrganizerA.Client.PutAsync($"/api/camps/{withPoster}/custom-poster", form), HttpStatusCode.OK, "poster");
                return withPoster.ToString();
            case "customField!":
                return (await CreateCustomFieldAsync(OrganizerA, await context.IdAsync("camp!"), CustomFieldType.ShortText, $"Pole {Guid.NewGuid():N}"[..20])).ToString();
            case "templateCode!":
                await PutEmailTemplateAsync(OrganizerA, await context.IdAsync("camp!"));
                return TemplateCode;
            case "invoice!":
                var applicationId = await Factory.SeedApprovedApplicationAsync(campId, ParentA);
                return (await OrganizerA.GenerateInvoiceAsync(applicationId)).InvoiceId.ToString();
            case "inboxEmail!":
                return (await SeedInboxEmailAsync()).EmailId.ToString();
            case "draftedInboxEmail!":
                return (await SeedInboxEmailWithDraftAsync()).ToString();
            case "filledDraft!":
                await ForgetOldDraftsAsync();
                return Remember(await ParentA.CreateFilledDraftAsync(campId)).ToString();
            case "parentInfoAttachment!":
                return (await SeedParentInfoAttachmentAsync(campId)).ToString();
            case "applicationFile!":
                return (await SeedApplicationFileAsync(Guid.Parse(Shared("application")))).ToString();
            case "transportOption!":
                return (await CreateTransportOptionAsync(await context.IdAsync("camp!"))).ToString();
            case "changeRequest!":
                return (await CreatePendingChangeRequestAsync(await context.IdAsync("application!"))).ToString();
            case "parentFile!":
                return (await SeedApplicationFileAsync(await context.IdAsync("application!"), ApplicationFileSource.Parent, ParentA.UserId)).ToString();
            case "onBehalfDocument!":
                return (await SeedDocumentAsync(await context.IdAsync("application!"), OrganizerA.UserId)).ToString();
            case "oauthRequest!":
                return (await StartOAuthRequestAsync()).RequestId;
            case "mcpGrant!":
                return (await CreateMcpGrantOfOrganizerAAsync()).ToString();
            case "teamInvitation!":
                return await Factory.WithDbAsync(async db =>
                {
                    var id = Guid.NewGuid();
                    db.TeamInvitations.Add(new TeamInvitation
                    {
                        Id = id, OrganizerId = OrganizerA.OrganizerId!.Value, Email = $"{id:N}@example.test",
                        Role = TeamRole.Viewer, TokenHash = id.ToString("N"), ExpiresAt = DateTime.UtcNow.AddHours(1)
                    });
                    await db.SaveChangesAsync();
                    return id.ToString();
                });
            case "teamMember!":
                return await Factory.WithDbAsync(async db =>
                {
                    var id = Guid.NewGuid();
                    var now = DateTime.UtcNow;
                    db.OrganizerMembers.Add(new OrganizerMember
                    {
                        UserId = id, OrganizerId = OrganizerA.OrganizerId!.Value, Role = TeamRole.Viewer, FullName = "Matice", IsActive = true,
                        User = new User { Id = id, Email = $"{id:N}@example.test", Role = UserRole.Organizer, EmailVerifiedAt = now, CreatedAt = now, UpdatedAt = now }
                    });
                    await db.SaveChangesAsync();
                    return id.ToString();
                });
            case "apiKey!":
                return (await OrganizerA.CreateApiKeyAsync()).Key.Id.ToString();
            case "mcpProposal!":
                return (await SeedMcpProposalOfOrganizerAAsync(campId)).ToString();
            case "snippet!":
                return (await CreateSnippetOfOrganizerAAsync()).ToString();
            case "passkey!":
                return (await SeedPasskeyOfParentAAsync()).ToString();
            case "demoEmail!":
                // The hosts of the matrix are no demo and keep no mail: any id is one nobody may read (DemoMailTests reads them on a demo).
                return Guid.NewGuid().ToString();
            default:
                throw new InvalidOperationException($"Unknown throwaway token {{{token}}}.");
        }
    }

    /// <summary>
    /// Registers an AI client and starts its authorization the way the browser of the user does (D-108): the id of the request is what the consent page of the
    /// SPA receives. Nothing is decided yet.
    /// </summary>
    private async Task<(string ClientName, string RequestId, string ClientId, string Verifier)> StartOAuthRequestAsync()
    {
        using var http = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var name = $"Matice {Guid.NewGuid():N}"[..20];
        var registered = await http.PostAsJsonAsync("/oauth/register", new { redirect_uris = new[] { McpTestHost.LoopbackRedirect }, client_name = name });
        await CampFlow.EnsureAsync(registered, HttpStatusCode.Created, "register OAuth client");
        var clientId = (await registered.Content.ReadFromJsonAsync<JsonObject>())!["client_id"]!.GetValue<string>();

        var verifier = OAuthClientHelper.NewVerifier();
        var authorize = await http.GetAsync(QueryHelpers.AddQueryString("/oauth/authorize", new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = McpTestHost.LoopbackRedirect,
            ["code_challenge"] = OAuthClientHelper.Challenge(verifier),
            ["code_challenge_method"] = "S256",
            ["scope"] = "tabormat.read tabormat.write",
            ["resource"] = McpTestHost.Resource,
        }));
        await CampFlow.EnsureAsync(authorize, HttpStatusCode.Redirect, "start OAuth authorization");
        return (name, authorize.Headers.Location!.Fragment["#request=".Length..], clientId, verifier);
    }

    /// <summary>
    /// An AI application organizer A has connected (consent approved and the code exchanged, which is when a connection exists and the list shows it): the
    /// grant a <c>{mcpGrant!}</c> route names.
    /// </summary>
    private async Task<Guid> CreateMcpGrantOfOrganizerAAsync()
    {
        var (name, requestId, clientId, verifier) = await StartOAuthRequestAsync();
        var approved = await OrganizerA.Client.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", new ApproveOAuthRequest { Access = McpAccess.Read });
        await CampFlow.EnsureAsync(approved, HttpStatusCode.OK, "approve OAuth request");
        var redirect = new Uri((await approved.Content.ReadFromJsonAsync<JsonObject>())!["redirectUrl"]!.GetValue<string>());

        using var http = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var exchanged = await http.PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = System.Web.HttpUtility.ParseQueryString(redirect.Query)["code"]!,
            ["client_id"] = clientId,
            ["redirect_uri"] = McpTestHost.LoopbackRedirect,
            ["code_verifier"] = verifier,
            ["resource"] = McpTestHost.Resource,
        }));
        await CampFlow.EnsureAsync(exchanged, HttpStatusCode.OK, "exchange the OAuth code");

        var grants = (await OrganizerA.Client.GetFromJsonAsync<List<McpGrantResponse>>("/api/mcp/grants"))!;
        return grants.Single(g => g.ClientName == name).Id;
    }

    /// <summary>A quick reply of organizer A (D-125): the reply a <c>{snippet}</c> route names, or, as <c>{snippet!}</c>, a throwaway.</summary>
    private async Task<Guid> CreateSnippetOfOrganizerAAsync()
    {
        var response = await OrganizerA.Client.PostAsJsonAsync($"/api/organizers/{OrganizerA.OrganizerId}/reply-snippets",
            new SaveReplySnippetRequest { Name = $"Matice {Guid.NewGuid():N}"[..20], Body = "Dobrý den, {{guardianName}}." });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "reply snippet");
        return (await response.Content.ReadFromJsonAsync<ReplySnippetResponse>())!.Id;
    }

    /// <summary>
    /// A proposal of the information for parents that an AI application saved for organizer A and nobody decided yet (D-123): the proposal a <c>{mcpProposal!}</c> route names. The
    /// fingerprint is empty on purpose (it never matches), so the rows that apply it say they confirm a change.
    /// </summary>
    private Task<Guid> SeedMcpProposalOfOrganizerAAsync(Guid campId) =>
        Factory.WithDbAsync(async db =>
        {
            var proposal = new McpProposal
            {
                Id = Guid.NewGuid(), UserId = OrganizerA.UserId, ClientName = "Matice", Kind = "camp_parent_info", TargetType = "Camp", TargetId = campId,
                Payload = "{\"html\":\"<p>Co s sebou: matice.</p>\"}", TargetFingerprint = string.Empty, Status = McpProposalStatus.Pending, CreatedAt = DateTime.UtcNow,
            };
            db.McpProposals.Add(proposal);
            await db.SaveChangesAsync();
            return proposal.Id;
        });

    /// <summary>
    /// An e-mail with one PDF attachment in the mailbox of organizer A: the queue row, the e-mail, the attachment and the raw file. The sender, the texts and the verification of the sender are
    /// the ones the matrix does not care about; the sweep of the incoming mail of a stranger sets them (a marker in each).
    /// </summary>
    public async Task<(Guid EmailId, Guid AttachmentId)> SeedInboxEmailAsync(
        string from = "jana@example.test", string fromName = "Jana Nováková", string subject = "Matice", string text = "Dobrý den, posílám doklad.", string fileName = "doklad.pdf",
        SenderVerificationStatus verification = SenderVerificationStatus.Unknown)
    {
        var organizerId = Guid.Parse(Shared("organizer"));
        var messageId = $"<{Guid.NewGuid():N}@mail.example.test>";
        var raw = Encoding.UTF8.GetBytes(string.Join("\r\n",
        [
            $"From: {fromName} <{from}>",
            "To: tabor@poradatel.example.test",
            $"Subject: {subject}",
            "Date: Wed, 02 Dec 2026 10:00:00 +0100",
            $"Message-ID: {messageId}",
            "MIME-Version: 1.0",
            "Content-Type: multipart/mixed; boundary=\"matice\"",
            "",
            "--matice",
            "Content-Type: text/plain; charset=utf-8",
            "",
            text,
            "--matice",
            $"Content-Type: application/pdf; name=\"{fileName}\"",
            "Content-Transfer-Encoding: base64",
            $"Content-Disposition: attachment; filename=\"{fileName}\"",
            "",
            Convert.ToBase64String(Pdf),
            "--matice--",
            "",
        ]));

        string rawPath;
        using (var scope = Factory.Services.CreateScope())
        {
            rawPath = await scope.ServiceProvider.GetRequiredService<IFileStorageService>()
                .SaveRawInboundMailAsync(DateTime.UtcNow, new ReadOnlySequence<byte>(raw));
        }

        return await Factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var message = new InboundMessage
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, Source = InboundMessageSource.Imap, Size = raw.Length, RawPath = rawPath,
                ReceivedAt = now, Status = InboundMessageStatus.Processed, ProcessedAt = now,
            };
            var emailId = Guid.NewGuid();
            var email = new InboundEmail
            {
                Id = emailId, ThreadKey = emailId, OrganizerId = organizerId, InboundMessageId = message.Id, Source = InboundMessageSource.Imap,
                MessageIdHeader = messageId.Trim('<', '>'), FromAddress = from, FromName = fromName,
                To = "tabor@poradatel.example.test", Subject = subject, TextBody = text, Preview = text, ReceivedAt = now,
                RawPath = rawPath, Size = raw.Length, RawSha256 = new string('b', 64), SenderVerification = verification,
            };
            var attachment = new InboundEmailAttachment
            {
                Id = Guid.NewGuid(), InboundEmailId = email.Id, FileName = fileName, ContentType = "application/pdf", Size = Pdf.Length, PartIndex = 1,
            };
            db.InboundMessages.Add(message);
            db.InboundEmails.Add(email);
            db.InboundEmailAttachments.Add(attachment);
            await db.SaveChangesAsync();
            return (email.Id, attachment.Id);
        });
    }

    /// <summary>An e-mail of organizer A's mailbox with the reply draft an AI assistant left for it (D-120).</summary>
    private async Task<Guid> SeedInboxEmailWithDraftAsync()
    {
        var emailId = (await SeedInboxEmailAsync()).EmailId;
        await Factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            db.InboxReplyDrafts.Add(new InboxReplyDraft
            {
                Id = Guid.NewGuid(), InboundEmailId = emailId, CreatedByUserId = OrganizerA.UserId, ClientName = "Matice", Body = "Dobrý den, děkujeme za zprávu.", CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        });
        return emailId;
    }

    /// <summary>One parent may have only <c>MaxOpenDraftsPerCamp</c> open drafts on a camp; the sweeps make many throwaway ones, so the old ones are deleted (they are never needed again).</summary>
    private Guid Remember(Guid draftId)
    {
        _throwawayDrafts.Enqueue(draftId);
        return draftId;
    }

    private async Task ForgetOldDraftsAsync()
    {
        while (_throwawayDrafts.Count > 3)
        {
            // Best effort: a tool under test may have deleted the draft already.
            await ParentA.Client.DeleteAsync($"/api/applications/{_throwawayDrafts.Dequeue()}");
        }
    }

    private Task<Guid> SeedDraftAsync(Guid campId) =>
        Factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var draft = new Domain.Entities.Application
            {
                Id = Guid.NewGuid(),
                CampId = campId,
                ParentId = ParentA.UserId,
                Status = ApplicationStatus.New,
                SubmittedAt = null,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Applications.Add(draft);
            await db.SaveChangesAsync();
            return draft.Id;
        });

    private async Task<Guid> SeedParentInfoAttachmentAsync(Guid campId)
    {
        using var scope = Factory.Services.CreateScope();
        using var stream = new MemoryStream(Pdf);
        var (attachment, error, _) = await scope.ServiceProvider.GetRequiredService<ICampParentInfoService>()
            .UploadAttachmentAsync(campId, OrganizerA.UserId, false, "pokyny.pdf", stream);
        return attachment?.Id ?? throw new InvalidOperationException($"Seeding a parent info attachment failed: {error}");
    }

    /// <summary>A file of the "Další soubory" of an application with its bytes on the disk (the organizer saved it from an e-mail).</summary>
    private async Task<Guid> SeedApplicationFileAsync(Guid applicationId, ApplicationFileSource source = ApplicationFileSource.InboundEmail, Guid? uploadedByUserId = null)
    {
        string storagePath;
        using (var scope = Factory.Services.CreateScope())
        using (var stream = new MemoryStream(Pdf))
        {
            var (path, error, _) = await scope.ServiceProvider.GetRequiredService<IFileStorageService>()
                .UploadApplicationFileAsync(applicationId, "posudek.pdf", stream, Pdf.Length);
            storagePath = path ?? throw new InvalidOperationException($"Seeding an application file failed: {error}");
        }

        return await Factory.WithDbAsync(async db =>
        {
            var file = new ApplicationFile
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, FileName = "posudek.pdf", ContentType = "application/pdf", Size = Pdf.Length,
                StoragePath = storagePath, Source = source, UploadedByUserId = uploadedByUserId ?? OrganizerA.UserId,
                Note = "poznámka matice", CreatedAt = DateTime.UtcNow,
            };
            db.ApplicationFiles.Add(file);
            await db.SaveChangesAsync();
            return file.Id;
        });
    }

    /// <summary>A document waiting for the review whose type asks for the paper original (D-141), on the event of the application.</summary>
    private Task<Guid> SeedDocumentThatAsksForTheOriginalAsync(Guid applicationId) =>
        Factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var type = new Domain.Entities.CampRequiredDocument
            {
                Id = Guid.NewGuid(),
                CampId = await db.Applications.Where(a => a.Id == applicationId).Select(a => a.CampId).SingleAsync(),
                Name = $"Posudek s originálem {Guid.NewGuid():N}"[..40],
                DocumentType = DocumentType.ZdravotniPosudek,
                SubmissionRequired = false,
                RequiresOriginal = true,
                CreatedAt = now,
            };
            var document = new Domain.Entities.ApplicationDocument
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                RequiredDocumentId = type.Id,
                FileName = "posudek.pdf",
                StoragePath = $"application-documents/{applicationId}/{Guid.NewGuid():N}.pdf",
                FileSize = Pdf.Length,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.CampRequiredDocuments.Add(type);
            db.ApplicationDocuments.Add(document);
            await db.SaveChangesAsync();
            return document.Id;
        });

    private Task<Guid> SeedDocumentAsync(Guid applicationId, Guid? uploadedByUserId = null) =>
        Factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var document = new Domain.Entities.ApplicationDocument
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                RequiredDocumentId = Guid.Parse(Shared("requiredDocument")),
                FileName = "potvrzeni.pdf",
                StoragePath = $"application-documents/{applicationId}/{Guid.NewGuid():N}.pdf",
                FileSize = Pdf.Length,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedByUserId = uploadedByUserId,
                UploadedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.ApplicationDocuments.Add(document);
            await db.SaveChangesAsync();
            return document.Id;
        });
}

/// <summary>One request of the matrix: resolves the tokens of a route and body, keeping a throwaway shared across them.</summary>
public sealed class AuthzContext(AuthzScenario scenario)
{
    private readonly Dictionary<string, string> _throwaways = new(StringComparer.Ordinal);

    public AuthzScenario Scenario { get; } = scenario;

    /// <summary>Makes <paramref name="token"/> (a <c>{name!}</c> throwaway) this value for the one request: the sweep points a call at a target it has made.</summary>
    public void Bind(string token, string value) => _throwaways[token] = value;

    public async Task<string> ValueAsync(string token)
    {
        if (!token.EndsWith('!'))
        {
            return Scenario.Shared(token);
        }
        if (!_throwaways.TryGetValue(token, out var value))
        {
            value = await Scenario.CreateFreshAsync(token, this);
            _throwaways[token] = value;
        }
        return value;
    }

    public async Task<Guid> IdAsync(string token) => Guid.Parse(await ValueAsync(token));

    /// <summary>Replaces every <c>{token}</c> of <paramref name="template"/>.</summary>
    public async Task<string> ResolveAsync(string template)
    {
        var result = new StringBuilder();
        var position = 0;
        foreach (System.Text.RegularExpressions.Match match in AuthzMatrix.TokenPattern().Matches(template))
        {
            result.Append(template, position, match.Index - position);
            result.Append(await ValueAsync(match.Groups["name"].Value));
            position = match.Index + match.Length;
        }
        result.Append(template, position, template.Length - position);
        return result.ToString();
    }
}
