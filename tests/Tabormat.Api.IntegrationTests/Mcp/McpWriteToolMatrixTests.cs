using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.Mcp;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// Every write tool of the server, called as every kind of user against the data of two tenants (D-120, M3), in a world of its own so a write never changes what the sweeps of
/// the read tools look for. The owner is served with a target made for the call, a stranger is refused as for a thing that does not exist and nothing of tenant A is in what
/// he gets, a user of another role is refused, a read grant is not enough, and no answer holds a birth number, an insurer, a health text, the answer to a sensitive question
/// or the bytes of a file. The arguments are the register of <see cref="McpWriteCases"/>.
/// </summary>
[TestFixture]
public class McpWriteToolMatrixTests
{
    private McpReadWorld _world = null!;
    private int _logStart;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?> { ["Mcp:WritePermitLimit"] = "5000", ["Mcp:EmailEffectsPerUserPerHour"] = "5000" });
        _logStart = _world.Sink.Events.Count;
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        try
        {
            TheLogOfTheWholeSweep_HoldsNoDataOfTheAnswers();
        }
        finally
        {
            _world.Dispose();
        }
    }

    /// <summary>After the sweep of every write tool as every actor: not one log event of the host holds a marker of the data the tools handled or the text of an argument.</summary>
    private void TheLogOfTheWholeSweep_HoldsNoDataOfTheAnswers()
    {
        var events = _world.Sink.Events.Skip(_logStart).ToList();
        // A sweep that logged no call of a tool would pass the checks below for nothing: the log is not wired, or no test of the fixture ran (T13).
        Assert.That(events.Any(e => e.RenderMessage().StartsWith("MCP tool ", StringComparison.Ordinal)), Is.True, "the sweep of the write tools logged no call of a tool");

        var texts = events.Select(e => e.RenderMessage() + "\n" + string.Join("\n", e.Properties.Select(p => $"{p.Key}={p.Value}")) + "\n" + e.Exception).ToList();
        string[] data = ["Nová nápověda", "Odpověď v testu", "Dobrý den, děkujeme za zprávu.", "Vráceno v testu", "Zrušeno v testu", "Matyáš", "Podpis testu", "tmatl_"];
        foreach (var marker in data.Concat(McpReadWorld.ForbiddenMarkers))
        {
            Assert.That(texts.Where(t => t.Contains(marker, StringComparison.Ordinal)), Is.Empty, $"the log of the sweep holds '{marker}'");
        }
    }

    public static IEnumerable<string> WriteTools => McpToolCases.Registered.Where(t => !t.ReadOnly).Select(t => t.Name);

    private static IEnumerable<McpToolCase> SweptCases(string tool) => McpToolCases.CasesOf(tool).Where(c => c.SkipSweepBecause is null);

    public static IEnumerable<string> WriteToolsWithStrangers =>
        McpToolCases.Registered.Where(t => !t.ReadOnly && McpToolCases.ActorsOf(t.RolePolicy).Any(a => a is Actor.ParentB or Actor.OrganizerB)).Select(t => t.Name);

    public static IEnumerable<string> WriteToolsWithRefusedActors =>
        McpToolCases.Registered.Where(t => !t.ReadOnly && McpToolCases.Signed.Any(a => !McpToolCases.ActorsOf(t.RolePolicy).Contains(a))).Select(t => t.Name);

    private static McpToolCases.ToolRoles RolesOf(string tool) => McpToolCases.Registered.Single(t => t.Name == tool);

    private IReadOnlyList<string> SecretsOfTenantA() =>
    [
        _world.ApplicationId.ToString(), _world.MarkedApplicationId.ToString(), _world.InvoiceId.ToString(), _world.UploadedInvoiceId.ToString(), _world.InboxEmailId.ToString(),
        _world.InboxAttachmentId.ToString(), _world.Scenario.Shared("document"), McpReadWorld.MarkedChildFirstName, McpReadWorld.MarkedChildLastName,
        AuthzScenario.ChildFirstName,
    ];

    [Test]
    public void EveryWriteTool_HasACaseThatChangesData_WithATargetOfItsOwn()
    {
        var changing = McpToolCases.Registered.Where(t => !t.ReadOnly).Select(t => t.Name).ToList();

        Assert.That(changing, Has.Count.GreaterThanOrEqualTo(40));
        Assert.That(McpWriteCases.All.Select(c => c.Tool), Is.EquivalentTo(changing), "one case for every tool that is not read-only");
        Assert.That(McpWriteCases.All.Where(c => c.SkipSweepBecause is { Length: < 30 }).Select(c => c.Tool), Is.Empty, "a case the sweeps leave out says why, in words somebody can weigh");
        Assert.That(McpWriteCases.All.Count(c => c.SkipSweepBecause is not null), Is.LessThanOrEqualTo(2), "a tool that cannot be swept is the exception, with a test of its own");
    }

    [Test]
    public void EveryWriteTool_NeedsTheWriteScope_AndExactlyOneRolePolicyAtMost()
    {
        var offenders = typeof(McpEndpoints).Assembly.GetTypes().Where(t => System.Reflection.CustomAttributeExtensions.GetCustomAttributes(t, typeof(ModelContextProtocol.Server.McpServerToolTypeAttribute)).Any())
            .SelectMany(t => t.GetMethods())
            .Select(m => (Method: m, Tool: m.GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false).Cast<ModelContextProtocol.Server.McpServerToolAttribute>().SingleOrDefault()))
            .Where(x => x.Tool is { ReadOnly: false })
            .Where(x =>
            {
                var policies = x.Method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Select(a => a.Policy).ToList();
                return !policies.Contains(McpPolicies.Write) || policies.Count(p => McpPolicies.RolePolicies.Contains(p ?? "")) > 1;
            })
            .Select(x => x.Tool!.Name!)
            .ToList();

        Assert.That(offenders, Is.Empty);
    }

    // The write tools of the roles, written out: a tool that appears or disappears from a role is a decision somebody makes here (D-120).
    private static readonly string[] ParentWrite =
    [
        "accept_waitlist_offer", "cancel_application", "create_application_draft", "decline_waitlist_offer", "delete_application_document", "delete_application_draft",
        "delete_application_file", "reuse_document", "submit_application", "update_application_child", "update_application_custom_fields", "update_application_guardians",
        "request_application_correction", "update_application_logistics", "update_application_handover",
    ];

    private static readonly string[] OrganizerWrite =
    [
        "assign_inbox_message", "bulk_delete_inbox_messages", "bulk_set_inbox_message_state", "bulk_update_application_status", "cancel_invoice",
        "delete_application_document", "delete_application_file", "delete_camp", "delete_camp_custom_field",
        "delete_camp_email_template", "delete_camp_required_document", "delete_inbox_message", "delete_reply_snippet", "draft_bulk_email", "generate_invoices", "create_reply_snippet", "mark_all_inbox_messages_read", "mark_original_presented", "mark_original_returned", "offer_waitlist_spot", "propose_custom_field", "propose_document_issued_date", "propose_email_signature", "propose_event_change", "propose_event_email_template", "propose_event_parent_info",
        "propose_invoice_generation", "propose_invoice_numbering", "propose_invoice_payment", "propose_new_event", "propose_organizer_profile", "propose_required_document", "record_invoice_payment",
        "refund_invoice_payment", "reply_to_inbox_message", "review_application_document", "save_inbox_attachment_as_document", "save_inbox_attachment_as_file",
        "send_invoice_reminder", "send_invoices", "send_missing_documents_reminder", "set_camp_registration_open", "set_inbox_message_state", "update_application_status", "update_camp_custom_field",
        "update_camp_required_document", "update_reply_snippet",
        "confirm_early_pickup", "delete_camp_transport_option", "propose_transport_option", "review_change_request", "update_application_logistics",
        "draft_application_conversation_reply",
    ];

    [Test]
    public async Task TheWriteGrant_OffersEachRoleExactlyItsWriteTools_AndTheReadGrantNone()
    {
        var parent = (await _world.ToolNamesAsync(Actor.ParentA, "write")).Where(n => !McpToolCases.Registered.Single(t => t.Name == n).ReadOnly).ToArray();
        var organizer = (await _world.ToolNamesAsync(Actor.OrganizerA, "write")).Where(n => !McpToolCases.Registered.Single(t => t.Name == n).ReadOnly).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(parent, Is.EqualTo(ParentWrite.Order(StringComparer.Ordinal)).AsCollection, "a parent writes his own applications and nothing of the organizers, the mailbox or the administration");
            Assert.That(organizer, Is.EqualTo(OrganizerWrite.Order(StringComparer.Ordinal)).AsCollection, "an organizer writes his events, the mailbox, the invoices and the applications of his events");
            Assert.That(ParentWrite.Concat(OrganizerWrite).Distinct().Count(), Is.EqualTo(McpToolCases.Registered.Count(t => !t.ReadOnly)), "every write tool is in one of the lists (delete_application_document and delete_application_file are in two)");
        });
    }

    [TestCaseSource(nameof(WriteTools))]
    public async Task TheOwner_IsServed_WithNothingSensitiveInTheAnswer_AndTheAnswerKeepsToItsSchema(string tool)
    {
        var roles = RolesOf(tool);
        var owners = McpToolCases.ActorsOf(roles.RolePolicy).Where(a => a is Actor.ParentA or Actor.OrganizerA or Actor.Admin).ToList();
        var schemas = new Dictionary<Actor, IReadOnlyDictionary<string, JsonNode>>();

        Assert.That(owners, Is.Not.Empty);
        foreach (var testCase in SweptCases(tool))
        {
            foreach (var actor in owners)
            {
                var arguments = await testCase.ArgumentsAsync(_world, false, actor);
                var auditedBefore = await AuditedCountAsync(tool);
                var tablesBefore = await FingerprintAsync();
                var reply = await _world.CallAsync(actor, tool, arguments);
                var answer = McpReadWorld.Searchable(reply);
                var structured = McpReadWorld.StructuredOf(reply);

                Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} as {actor}: {answer}");
                Assert.That(structured, Is.Not.Null, $"{tool} as {actor}: a structured answer");
                testCase.Check?.Invoke(_world, actor, structured!);
                await AssertAuditedOnceAndWrittenAsync(tool, actor, structured!, auditedBefore, tablesBefore);
                McpReadToolMatrixTests.AssertNothingSensitive(tool, actor, answer);

                if (!schemas.TryGetValue(actor, out var schemasOfActor))
                {
                    schemas[actor] = schemasOfActor = await _world.OutputSchemasAsync(actor, "write");
                }

                Assert.That(schemasOfActor.ContainsKey(tool), Is.True, $"{tool}: tools/list gives an output schema, the answer is structured");
                McpReadToolMatrixTests.AssertWithinSchema($"{tool} as {actor}", structured, schemasOfActor[tool]);
            }
        }
    }

    private static readonly JsonSerializerOptions FingerprintJson = new() { ReferenceHandler = ReferenceHandler.IgnoreCycles };

    private static async Task<string> RowsAsync<T>(TabormatDbContext db) where T : class =>
        string.Join("\n", (await db.Set<T>().AsNoTracking().ToListAsync()).Select(row => JsonSerializer.Serialize(row, FingerprintJson)).Order(StringComparer.Ordinal));

    /// <summary>
    /// Every row of the tables the tenants' data live in (events and their questions, documents and templates, applications with the child, the guardians, the consents and the
    /// answers, invoices and payments, the mailbox and its drafts, the profiles), one text per table. A call that was refused must leave
    /// every one of them as it was; the tables a call writes to by being made (the audit, the tokens, the log of sent e-mails) are not here.
    /// </summary>
    private Task<Dictionary<string, string>> FingerprintAsync() => _world.WithDbAsync(async db => new Dictionary<string, string>
    {
        ["Organizers"] = await RowsAsync<Organizer>(db),
        ["OrganizerBillingInfos"] = await RowsAsync<OrganizerBillingInfo>(db),
        ["OrganizerMailSettings"] = await RowsAsync<OrganizerMailSettings>(db),
        ["Camps"] = await RowsAsync<Camp>(db),
        ["CampRequiredDocuments"] = await RowsAsync<CampRequiredDocument>(db),
        ["CustomFields"] = await RowsAsync<CustomField>(db),
        ["CustomFieldOptions"] = await RowsAsync<CustomFieldOption>(db),
        ["CampEmailTemplates"] = await RowsAsync<CampEmailTemplate>(db),
        ["Applications"] = await RowsAsync<CampApplication>(db),
        ["WaitlistOffers"] = await RowsAsync<WaitlistOffer>(db),
        ["ChildInfos"] = await RowsAsync<ChildInfo>(db),
        ["PrimaryGuardians"] = await RowsAsync<PrimaryGuardian>(db),
        ["SecondaryGuardians"] = await RowsAsync<SecondaryGuardian>(db),
        ["ApplicationConsents"] = await RowsAsync<ApplicationConsents>(db),
        ["CustomFieldValues"] = await RowsAsync<CustomFieldValue>(db),
        ["ApplicationDocuments"] = await RowsAsync<ApplicationDocument>(db),
        ["ApplicationFiles"] = await RowsAsync<ApplicationFile>(db),
        ["ApplicationConversations"] = await RowsAsync<ApplicationConversation>(db),
        ["ConversationMessages"] = await RowsAsync<ConversationMessage>(db),
        ["ConversationAttachments"] = await RowsAsync<ConversationAttachment>(db),
        ["ConversationReaders"] = await RowsAsync<ConversationReader>(db),
        ["ConversationDrafts"] = await RowsAsync<ConversationDraft>(db),
        ["Invoices"] = await RowsAsync<Invoice>(db),
        ["Payments"] = await RowsAsync<Payment>(db),
        ["InvoiceNumberCounters"] = await RowsAsync<InvoiceNumberCounter>(db),
        ["InboundEmails"] = await RowsAsync<InboundEmail>(db),
        ["InboundEmailReplies"] = await RowsAsync<InboundEmailReply>(db),
        ["InboxReplyDrafts"] = await RowsAsync<InboxReplyDraft>(db),
        ["McpProposals"] = await RowsAsync<McpProposal>(db),
        ["OrganizerReplySnippets"] = await RowsAsync<OrganizerReplySnippet>(db),
        ["OrganizerConsentTexts"] = await RowsAsync<OrganizerConsentTexts>(db),
        ["CampTransportOptions"] = await RowsAsync<CampTransportOption>(db),
        ["ApplicationLogistics"] = await RowsAsync<ApplicationLogistics>(db),
        ["ApplicationChangeRequests"] = await RowsAsync<ApplicationChangeRequest>(db),
        ["ApplicationChangeLogs"] = await RowsAsync<ApplicationChangeLog>(db),
    });

    private static string[] TablesThatDiffer(Dictionary<string, string> before, Dictionary<string, string> after) =>
        [.. before.Keys.Where(k => before[k] != after[k])];

    /// <summary>What the audit says of a tool and which of the fingerprinted tables a call of it changes: any of <paramref name="Tables"/>.</summary>
    private sealed record AuditExpectation(string[] TargetTypes, string[] Tables, bool SingleTarget = true);

    // Every write tool, written out (T3): a tool that is added, or starts to write elsewhere, is a decision somebody makes here. The bulk tools are called as a preview by the sweep, which changes nothing.
    private static readonly Dictionary<string, AuditExpectation> Audited = new()
    {
        ["delete_camp"] = new(["Camp"], ["Camps"]),
        ["set_camp_registration_open"] = new(["Camp"], ["Camps"]),
        ["update_camp_custom_field"] = new(["CustomField"], ["CustomFields"]),
        ["delete_camp_custom_field"] = new(["CustomField"], ["CustomFields"]),
        ["update_camp_required_document"] = new(["RequiredDocument"], ["CampRequiredDocuments"]),
        ["delete_camp_required_document"] = new(["RequiredDocument"], ["CampRequiredDocuments"]),
        ["delete_camp_email_template"] = new(["Camp"], ["CampEmailTemplates"]),
        ["assign_inbox_message"] = new(["InboxMessage"], ["InboundEmails"]),
        ["set_inbox_message_state"] = new(["InboxMessage"], ["InboundEmails"]),
        ["bulk_set_inbox_message_state"] = new(["InboxMessage"], ["InboundEmails"], SingleTarget: false),
        ["bulk_delete_inbox_messages"] = new(["InboxMessage"], ["InboundEmails"], SingleTarget: false),
        ["mark_all_inbox_messages_read"] = new(["InboxMessage"], ["InboundEmails"], SingleTarget: false),
        ["delete_inbox_message"] = new(["InboxMessage"], ["InboundEmails"]),
        ["save_inbox_attachment_as_document"] = new(["InboxMessage"], ["ApplicationDocuments"]),
        ["save_inbox_attachment_as_file"] = new(["InboxMessage"], ["ApplicationFiles"]),
        ["reply_to_inbox_message"] = new(["InboxMessage"], ["InboxReplyDrafts"]),
        ["draft_application_conversation_reply"] = new(["Application"], ["ConversationDrafts"]),
        ["create_reply_snippet"] = new(["ReplySnippet"], ["OrganizerReplySnippets"]),
        ["update_reply_snippet"] = new(["ReplySnippet"], ["OrganizerReplySnippets"]),
        ["delete_reply_snippet"] = new(["ReplySnippet"], ["OrganizerReplySnippets"]),
        ["draft_bulk_email"] = new(["Camp"], ["McpProposals"]),
        ["propose_event_parent_info"] = new(["Camp"], ["McpProposals"]),
        ["propose_event_change"] = new(["Camp"], ["McpProposals"]),
        ["propose_new_event"] = new(["Camp"], ["McpProposals"], SingleTarget: false),
        ["propose_custom_field"] = new(["Camp"], ["McpProposals"]),
        ["propose_required_document"] = new(["Camp"], ["McpProposals"]),
        ["propose_event_email_template"] = new(["Camp"], ["McpProposals"]),
        ["propose_organizer_profile"] = new(["Organizer"], ["McpProposals"]),
        ["propose_email_signature"] = new(["Organizer"], ["McpProposals"]),
        ["propose_invoice_numbering"] = new(["Camp", "Organizer"], ["McpProposals"]),
        ["propose_invoice_payment"] = new(["Invoice"], ["McpProposals"]),
        ["propose_invoice_generation"] = new(["Camp"], ["McpProposals"]),
        ["update_application_status"] = new(["Application"], ["Applications"]),
        ["bulk_update_application_status"] = new(["Camp"], ["Applications"], SingleTarget: false),
        ["review_application_document"] = new(["ApplicationDocument"], ["ApplicationDocuments"]),
        ["mark_original_presented"] = new(["ApplicationDocument"], ["ApplicationDocuments"]),
        ["mark_original_returned"] = new(["ApplicationDocument"], ["ApplicationDocuments"]),
        ["propose_document_issued_date"] = new(["Application"], ["McpProposals"]),
        ["send_missing_documents_reminder"] = new(["Camp"], ["Applications"]),
        ["reuse_document"] = new(["Application"], ["ApplicationDocuments"]),
        ["generate_invoices"] = new(["Camp"], ["Invoices"], SingleTarget: false),
        ["send_invoices"] = new(["Invoice"], ["Invoices"], SingleTarget: false),
        ["record_invoice_payment"] = new(["Invoice"], ["Payments", "Invoices"]),
        ["refund_invoice_payment"] = new(["Invoice"], ["Payments", "Invoices"]),
        ["cancel_invoice"] = new(["Invoice"], ["Invoices"]),
        ["send_invoice_reminder"] = new(["Invoice"], ["Invoices"], SingleTarget: false),
        ["create_application_draft"] = new(["Application", "Camp"], ["Applications"]),
        ["update_application_child"] = new(["Application"], ["ChildInfos"]),
        ["update_application_guardians"] = new(["Application"], ["PrimaryGuardians", "SecondaryGuardians"]),
        ["update_application_custom_fields"] = new(["Application"], ["CustomFieldValues"]),
        ["submit_application"] = new(["Application"], ["Applications"]),
        ["cancel_application"] = new(["Application"], ["Applications"]),
        ["offer_waitlist_spot"] = new(["Application"], ["WaitlistOffers"]),
        ["accept_waitlist_offer"] = new(["Application"], ["Applications", "WaitlistOffers"]),
        ["decline_waitlist_offer"] = new(["Application"], ["Applications", "WaitlistOffers"]),
        ["delete_application_draft"] = new(["Application"], ["Applications"]),
        ["delete_application_document"] = new(["ApplicationDocument"], ["ApplicationDocuments"]),
        ["delete_application_file"] = new(["ApplicationFile"], ["ApplicationFiles"]),
        ["delete_camp_transport_option"] = new(["TransportOption"], ["CampTransportOptions"]),
        ["propose_transport_option"] = new(["Camp"], ["McpProposals"]),
        ["update_application_logistics"] = new(["Application"], ["ApplicationLogistics"]),
        ["update_application_handover"] = new(["Application"], ["ApplicationLogistics"]),
        ["confirm_early_pickup"] = new(["Application"], ["ApplicationLogistics"]),
        ["request_application_correction"] = new(["Application"], ["ApplicationChangeRequests"]),
        ["review_change_request"] = new(["ChangeRequest"], ["ApplicationChangeRequests"]),
    };

    [Test]
    public void EveryWriteTool_HasAnExpectationOfItsAudit_AndOfTheTableItChanges() =>
        Assert.That(Audited.Keys, Is.EquivalentTo(McpToolCases.Registered.Where(t => !t.ReadOnly).Select(t => t.Name)), "one expectation for every tool that is not read-only");

    private Task<int> AuditedCountAsync(string tool) => _world.WithDbAsync(db => db.McpAuditEntries.CountAsync(e => e.Tool == tool));

    /// <summary>
    /// A call of the owner leaves exactly one audit entry (the tool, the outcome, what it was about, how many things it changed), and a call that is not a preview changes at least
    /// one of the tables the tool is for, while a preview changes none (T3): the entry says what happened, the tables say it really did.
    /// </summary>
    private async Task AssertAuditedOnceAndWrittenAsync(string tool, Actor actor, JsonNode answer, int auditedBefore, Dictionary<string, string> tablesBefore)
    {
        var expected = Audited[tool];
        var entries = await _world.WithDbAsync(db => db.McpAuditEntries.AsNoTracking().Where(e => e.Tool == tool).OrderBy(e => e.CreatedAt).ToListAsync());
        Assert.That(entries, Has.Count.EqualTo(auditedBefore + 1), $"{tool} as {actor}: one audit entry for one call");
        var entry = entries[^1];
        var differing = TablesThatDiffer(tablesBefore, await FingerprintAsync());
        var preview = answer["dryRun"]?.GetValue<bool>() == true;

        Assert.Multiple(() =>
        {
            Assert.That(entry.Outcome, Is.EqualTo(McpAuditOutcome.Ok), $"{tool} as {actor}");
            Assert.That(entry.StatusCode, Is.EqualTo(200), $"{tool} as {actor}");
            Assert.That(entry.TargetType, Is.AnyOf(expected.TargetTypes), $"{tool} as {actor}: what the call was about");
            if (expected.SingleTarget)
            {
                Assert.That(entry.TargetId, Is.Not.Null, $"{tool} as {actor}: the thing the call was about");
            }

            if (preview)
            {
                Assert.That(entry.Affected, Is.Zero, $"{tool} as {actor}: a preview changes nothing");
                Assert.That(entry.Reason, Is.EqualTo(McpAuditReasons.DryRun), $"{tool} as {actor}");
                Assert.That(differing, Is.Empty, $"{tool} as {actor}: a preview changed these tables");
            }
            else
            {
                var reason = tool is "reply_to_inbox_message" or "draft_application_conversation_reply" ? McpAuditReasons.Draft
                    : tool.StartsWith("propose_", StringComparison.Ordinal) || tool == "draft_bulk_email" ? McpAuditReasons.Proposal : null;
                Assert.That(entry.Reason, Is.EqualTo(reason), $"{tool} as {actor}");
                Assert.That(entry.Affected, answer["affected"] is { } affected ? Is.EqualTo(affected.GetValue<int>()) : Is.GreaterThanOrEqualTo(1), $"{tool} as {actor}: how many things changed");
                Assert.That(differing.Intersect(expected.Tables), Is.Not.Empty, $"{tool} as {actor}: a call that writes changed none of {string.Join(", ", expected.Tables)} (changed: {string.Join(", ", differing)})");
            }
        });
    }

    // The sweeps below say "nothing changed" by comparing fingerprints: this one proves the comparison would notice (a check that cannot fail proves nothing).
    [Test]
    public async Task TheFingerprint_NoticesAnOwnersWrite_AndNotAReadOnlyCall()
    {
        var campId = await new AuthzContext(_world.Scenario).IdAsync("camp!");
        // The registration is open before the measured call, so that closing it is a change whatever the state of the event was.
        var opened = await _world.CallAsync(Actor.OrganizerA, "set_camp_registration_open", new { campId, open = true });
        Assert.That(McpReadWorld.IsError(opened), Is.False, opened.Body);
        var before = await FingerprintAsync();

        await _world.CallAsync(Actor.OrganizerA, "list_organizer_camps", new { });
        Assert.That(TablesThatDiffer(before, await FingerprintAsync()), Is.Empty, "a read changes nothing");

        var reply = await _world.CallAsync(Actor.OrganizerA, "set_camp_registration_open", new { campId, open = false });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(TablesThatDiffer(before, await FingerprintAsync()), Is.EqualTo(new[] { "Camps" }));
    }

    [TestCaseSource(nameof(WriteToolsWithStrangers))]
    public async Task AStranger_GetsNotFound_AndNothingOfTheOtherTenant_AndNothingOfTheTargetChanges(string tool)
    {
        var roles = RolesOf(tool);
        var strangers = McpToolCases.ActorsOf(roles.RolePolicy).Where(a => a is Actor.ParentB or Actor.OrganizerB).ToList();

        Assert.That(strangers, Is.Not.Empty);
        foreach (var testCase in SweptCases(tool))
        {
            foreach (var actor in strangers)
            {
                var arguments = await testCase.ArgumentsAsync(_world, false, actor);
                var refused = testCase.Refusal switch
                {
                    Refusal.StrangersOfAnyRole => true,
                    Refusal.OrganizerStrangers => actor == Actor.OrganizerB,
                    _ => false,
                };
                var untouchable = refused || (testCase.Refusal == Refusal.OrganizerStrangersAsMissingItems && actor == Actor.OrganizerB);
                var before = await FingerprintAsync();

                var reply = await _world.CallAsync(actor, tool, arguments);
                var answer = McpReadWorld.Searchable(reply);

                if (untouchable)
                {
                    Assert.That(TablesThatDiffer(before, await FingerprintAsync()), Is.Empty, $"{tool} as {actor}: a call about the data of another tenant changed these tables");
                }
                else
                {
                    // A tool that is about nobody else's data (the own profile, a new draft) works for the stranger on what is his; it still changes only the tables it is for (T13).
                    Assert.That(TablesThatDiffer(before, await FingerprintAsync()).Except(Audited[tool].Tables), Is.Empty, $"{tool} as {actor}: a call not about another tenant changed tables it is not for");
                }

                if (refused)
                {
                    Assert.That(McpReadWorld.IsError(reply), Is.True, $"{tool} as {actor}: {answer}");
                    Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText), $"{tool} as {actor}: a resource of somebody else reads like one that does not exist");
                }
                else if (testCase.Refusal == Refusal.OrganizerStrangersAsMissingItems && actor == Actor.OrganizerB)
                {
                    var preview = McpReadWorld.StructuredOf(reply);
                    Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} as {actor}: {answer}");
                    Assert.That(preview, Is.Not.Null, $"{tool} as {actor}: a structured preview");
                    Assert.That(preview!["dryRun"]!.GetValue<bool>(), Is.True, $"{tool} as {actor}: the default is a preview");
                    Assert.That(preview["wouldApply"]!.GetValue<int>() + preview["applied"]!.GetValue<int>() + preview["skipped"]!.GetValue<int>(), Is.Zero, $"{tool} as {actor}: nothing of somebody else is touched");
                    var items = preview["items"]!.AsArray();
                    Assert.That(items, Is.Not.Empty, $"{tool} as {actor}: the targets are reported");
                    foreach (var item in items)
                    {
                        Assert.That(item!["problem"]!.GetValue<string>(), Is.EqualTo(McpToolResult.NotFoundText), $"{tool} as {actor}: a target of somebody else reads like one that does not exist");
                    }
                }

                foreach (var secret in SecretsOfTenantA())
                {
                    Assert.That(answer, Does.Not.Contain(secret), $"{tool} as {actor}: the answer holds data of the other tenant");
                }

                McpReadToolMatrixTests.AssertNothingSensitive(tool, actor, answer);
            }
        }
    }

    [TestCaseSource(nameof(WriteToolsWithRefusedActors))]
    public async Task AUserOfAnotherRole_IsRefused_AndTheToolDoesNotRun(string tool)
    {
        var roles = RolesOf(tool);
        var allowed = McpToolCases.ActorsOf(roles.RolePolicy);
        var refusedActors = McpToolCases.Signed.Where(a => !allowed.Contains(a)).ToList();

        Assert.That(refusedActors, Is.Not.Empty);
        foreach (var testCase in McpToolCases.CasesOf(tool))
        {
            foreach (var actor in refusedActors)
            {
                var reply = await _world.CallAsync(actor, tool, await testCase.ArgumentsAsync(_world, false, actor));
                var answer = McpReadWorld.Searchable(reply);

                Assert.That(McpReadWorld.IsError(reply), Is.True, $"{tool} as {actor}: the role policy refuses the call: {answer}");
                foreach (var secret in SecretsOfTenantA().Concat(McpReadWorld.ForbiddenMarkers))
                {
                    Assert.That(answer, Does.Not.Contain(secret), $"{tool} as {actor}: a refused call answers with data");
                }
            }
        }
    }

    [TestCaseSource(nameof(WriteTools))]
    public async Task AReadGrant_IsRefusedWithTheScopeItLacks_AndNothingIsChanged(string tool)
    {
        var roles = RolesOf(tool);
        var actor = McpToolCases.ActorsOf(roles.RolePolicy).First(a => a is Actor.ParentA or Actor.OrganizerA or Actor.Admin);
        var testCase = McpToolCases.CasesOf(tool).First();
        var arguments = await testCase.ArgumentsAsync(_world, false, actor);

        var before = await FingerprintAsync();

        var reply = await _world.CallAsync(actor, tool, arguments, "read");

        Assert.That(reply.Status, Is.EqualTo(System.Net.HttpStatusCode.Forbidden), $"{tool}: {McpReadWorld.Searchable(reply)}");
        Assert.That(TablesThatDiffer(before, await FingerprintAsync()), Is.Empty, $"{tool}: a refused call changed these tables (T13)");
        Assert.That(reply.Message.Headers.WwwAuthenticate.ToString(), Does.Contain("insufficient_scope").And.Contain("tabormat.write"), "the refusal names the scope the client has to ask for");
    }
}
