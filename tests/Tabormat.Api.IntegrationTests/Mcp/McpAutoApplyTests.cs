using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// "Návrhy AI použít automaticky", end to end: the owner turns it on only after the warning, and then a proposal without warnings is used at once as the organizer would
/// use it (the change is made, the proposal is applied and marked so, nobody is e-mailed, the audit says it), while a proposal with a warning of the guard of the texts, one that empties a value,
/// and every proposal of money, invoices or a draft of a message waits as before, and the result says why. The choice is the instance's, so the class has a database of its own.
/// </summary>
[TestFixture]
public class McpAutoApplyTests
{
    private IsolatedDatabase _database = null!;
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("mcp_auto_apply");
        _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
        {
            [_database.Setting.Key] = _database.Setting.Value,
            ["Mcp:WritePermitLimit"] = "1000",
        });
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _world.Dispose();
        await _database.DisposeAsync();
    }

    /// <summary>Every test ends with the automatic use off, and the proposals of a test do not count against the limit of the next one.</summary>
    [TearDown]
    public async Task TurnItOff()
    {
        await SetAutoApplyAsync(false);
        await _world.WithDbAsync(db => db.McpProposals.Where(p => p.Status == McpProposalStatus.Pending).ExecuteDeleteAsync());
    }

    private HttpClient Organizer => _world.SessionOf(Actor.OrganizerA).Client;

    private static string Marker() => McpTestText.Unique("MARKER")[..17];

    private string OrganizerPassword => _world.SessionOf(Actor.OrganizerA).Password!;

    private Task<HttpResponseMessage> PutSettingsAsync(bool autoApply, bool confirm, string? password = null)
    {
        // The clock of the host stands still: each save gets a moment of its own, so the entries of the audit of the instance keep their order.
        _world.Host.Time.Advance(TimeSpan.FromMilliseconds(1));
        return Organizer.PutAsJsonAsync("/api/mcp/settings", new UpdateMcpSettingsRequest { Enabled = true, AutoApplyProposals = autoApply, ConfirmAutoApplyRisk = confirm, Password = password });
    }

    private int EnabledEmails() =>
        _world.Host.Factory.EmailQueue.EmailsTo(_world.SessionOf(Actor.OrganizerA).Email).Count(e => e.TemplateCode == AiAutoApplyNotificationService.TemplateCode);

    private async Task SetAutoApplyAsync(bool on)
    {
        var response = await PutSettingsAsync(on, confirm: on, password: on ? OrganizerPassword : null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private async Task<JsonNode> ProposeAsync(string tool, object arguments)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, tool, arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        return McpReadWorld.StructuredOf(reply)!;
    }

    private async Task<McpProposalResponse> ProposalAsync(JsonNode saved) =>
        (await Organizer.GetFromJsonAsync<McpProposalResponse>($"/api/mcp/proposals/{saved["proposalId"]!.GetValue<Guid>()}"))!;

    private Task<string?> ParentInfoAsync() => _world.WithDbAsync(db => db.Camps.AsNoTracking().Where(c => c.Id == _world.CampId).Select(c => c.ParentInfoHtml).SingleAsync());

    /// <summary>The e-mails "a proposal waits" the organizer gets from now on (the quarter of an hour of the e-mails of proposals starts again).</summary>
    private async Task<Func<int>> CountNoticesFromNowAsync()
    {
        var session = _world.SessionOf(Actor.OrganizerA);
        await _world.WithDbAsync(db => db.McpProposals.Where(p => p.UserId == session.UserId).ExecuteUpdateAsync(set => set.SetProperty(p => p.NotifiedAt, (DateTime?)null)));
        var before = _world.Host.Factory.EmailQueue.EmailsTo(session.Email).Count(e => e.TemplateCode == "mcp_proposal_created");
        return () => _world.Host.Factory.EmailQueue.EmailsTo(session.Email).Count(e => e.TemplateCode == "mcp_proposal_created") - before;
    }

    private async Task<McpAuditEntryResponse> LastAuditAsync(string tool) =>
        (await Organizer.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("/api/mcp/audit?pageSize=50"))!.Items.First(e => e.Tool == tool);

    private async Task<List<string>> InstanceAuditAsync()
    {
        var userId = _world.SessionOf(Actor.OrganizerA).UserId;
        return await _world.WithDbAsync(db => db.InstanceAuditEntries.AsNoTracking().Where(e => e.UserId == userId).OrderBy(e => e.CreatedAt).Select(e => e.Action).ToListAsync());
    }

    [Test]
    public async Task TurningItOn_NeedsTheWarningConfirmed_AndThePassword_AndTheAuditOfTheInstanceSaysWho_AndTheOwnerGetsAnEmail()
    {
        var auditBefore = (await InstanceAuditAsync()).Count;
        var emailsBefore = EnabledEmails();
        var refused = await PutSettingsAsync(autoApply: true, confirm: false, password: OrganizerPassword);
        var withoutPassword = await PutSettingsAsync(autoApply: true, confirm: true);
        var wrongPassword = await PutSettingsAsync(autoApply: true, confirm: true, password: "Spatne-Heslo-123!");
        var settings = await Organizer.GetFromJsonAsync<McpSettingsResponse>("/api/mcp/settings");

        Assert.Multiple(async () =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await refused.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>(), Is.EqualTo(McpInstanceSettingsService.ConfirmAutoApplyText));
            Assert.That(withoutPassword.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await withoutPassword.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>(), Is.EqualTo(McpInstanceSettingsService.PasswordRequiredText));
            Assert.That(wrongPassword.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await wrongPassword.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>(), Is.EqualTo(McpInstanceSettingsService.WrongPasswordText));
            Assert.That(settings!.AutoApplyProposals, Is.False, "nothing was saved");
            Assert.That((await InstanceAuditAsync()).Skip(auditBefore), Is.EqualTo(new[] { InstanceAuditActions.AiAutoApplyWrongPassword }), "the wrong password is in the audit");
            Assert.That(EnabledEmails() - emailsBefore, Is.Zero, "nothing was turned on, nobody is e-mailed");
        });

        var confirmed = await PutSettingsAsync(autoApply: true, confirm: true, password: OrganizerPassword);
        var on = await confirmed.Content.ReadFromJsonAsync<McpSettingsResponse>();
        Assert.Multiple(() =>
        {
            Assert.That(confirmed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(on!.AutoApplyProposals, Is.True);
            Assert.That(on.AutoApplyChangedAt, Is.Not.Null, "when it was turned on is kept");
            Assert.That(EnabledEmails() - emailsBefore, Is.EqualTo(1), "the sign-in address learns that it was turned on");
        });

        var kept = await PutSettingsAsync(autoApply: true, confirm: false);
        Assert.That(kept.StatusCode, Is.EqualTo(HttpStatusCode.OK), "a save that keeps it on (the other switch) asks nothing again");

        var off = await PutSettingsAsync(autoApply: false, confirm: false);
        Assert.Multiple(async () =>
        {
            Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK), "turning it off asks for nothing");
            Assert.That((await InstanceAuditAsync()).Skip(auditBefore), Is.EqualTo(new[]
            {
                InstanceAuditActions.AiAutoApplyWrongPassword, InstanceAuditActions.AiAutoApplyOn, InstanceAuditActions.AiAutoApplyOff,
            }), "turning it on and off is in the audit of the instance, keeping it on is not");
            Assert.That(EnabledEmails() - emailsBefore, Is.EqualTo(1), "keeping it on and turning it off send no e-mail");
        });
    }

    // Every organizer of the instance shares the settings and each card of the page sends only its own switch: a page with an older state of the main switch does not turn it back.
    [Test]
    public async Task ASwitchLeftOut_StaysAsStored()
    {
        await SetAutoApplyAsync(true);

        var off = await Organizer.PutAsJsonAsync("/api/mcp/settings", new UpdateMcpSettingsRequest { Enabled = false });
        var afterOff = await off.Content.ReadFromJsonAsync<McpSettingsResponse>();
        var autoOff = await Organizer.PutAsJsonAsync("/api/mcp/settings", new UpdateMcpSettingsRequest { AutoApplyProposals = false });
        var afterAutoOff = await autoOff.Content.ReadFromJsonAsync<McpSettingsResponse>();
        var on = await Organizer.PutAsJsonAsync("/api/mcp/settings", new UpdateMcpSettingsRequest { Enabled = true });

        Assert.Multiple(() =>
        {
            Assert.That((off.StatusCode, autoOff.StatusCode, on.StatusCode), Is.EqualTo((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK)));
            Assert.That((afterOff!.Enabled, afterOff.AutoApplyProposals), Is.EqualTo((false, true)), "turning the AI assistant off keeps the automatic use");
            Assert.That((afterAutoOff!.Enabled, afterAutoOff.AutoApplyProposals), Is.EqualTo((false, false)), "turning the automatic use off does not turn the AI assistant on");
        });
    }

    [Test]
    public async Task On_AProposalWithoutWarnings_IsUsedAtOnce_MarkedAndAudited_WithoutAnEmail()
    {
        await SetAutoApplyAsync(true);
        var notices = await CountNoticesFromNowAsync();
        var marker = Marker();

        var saved = await ProposeAsync("propose_event_parent_info", new { campId = _world.CampId, html = $"<p>Co s sebou: {marker}</p>" });
        var proposal = await ProposalAsync(saved);
        // The list the page of the AI assistant reads for "Použito automaticky".
        var applied = (await Organizer.GetFromJsonAsync<List<McpProposalResponse>>("/api/mcp/proposals?status=Applied"))!.SingleOrDefault(p => p.Id == proposal.Id);

        Assert.Multiple(async () =>
        {
            Assert.That(saved["applied"]!.GetValue<bool>(), Is.True);
            Assert.That(saved["link"]!.GetValue<string>(), Is.EqualTo($"/organizer/camps/{_world.CampId}?tab=parent-info"));
            Assert.That(await ParentInfoAsync(), Does.Contain(marker), "the change is made");
            Assert.That(proposal.Status, Is.EqualTo(McpProposalStatus.Applied));
            Assert.That(proposal.AppliedAutomatically, Is.True);
            Assert.That(applied, Is.Not.Null, "the list of applied proposals has it");
            Assert.That(applied!.AppliedAutomatically, Is.True);
            Assert.That(applied.DecidedAt, Is.Not.Null);
            Assert.That(applied.Link, Is.EqualTo($"/organizer/camps/{_world.CampId}?tab=parent-info"));
            Assert.That(notices(), Is.Zero, "there is nothing for the organizer to decide");
        });
        Assert.That((await LastAuditAsync("propose_event_parent_info")).Reason, Is.EqualTo(McpAuditReasons.AutoApplied));
    }

    [TestCase("<p>Mapa je <a href=\"https://evil.example/mapa\">tady</a>.</p>", McpProposalTextChecker.ForeignLink)]
    [TestCase("<p>Sraz v‮ osm</p>", McpProposalTextChecker.HiddenCharacter)]
    public async Task On_AProposalWithAWarning_Waits_SaysWhy_AndTheOrganizerIsEmailed(string html, string code)
    {
        await SetAutoApplyAsync(true);
        var stored = await ParentInfoAsync();
        var notices = await CountNoticesFromNowAsync();

        var saved = await ProposeAsync("propose_event_parent_info", new { campId = _world.CampId, html });
        var proposal = await ProposalAsync(saved);

        Assert.Multiple(async () =>
        {
            Assert.That(saved["applied"]!.GetValue<bool>(), Is.False);
            Assert.That(saved["note"]!.GetValue<string>(), Does.Contain(code), "the result says why it was not used");
            Assert.That(await ParentInfoAsync(), Is.EqualTo(stored), "nothing changed");
            Assert.That(proposal.Status, Is.EqualTo(McpProposalStatus.Pending));
            Assert.That(proposal.AppliedAutomatically, Is.False);
            Assert.That(notices(), Is.EqualTo(1), "it waits, so the organizer is told as before");
        });
        Assert.That((await LastAuditAsync("propose_event_parent_info")).Reason, Is.EqualTo(McpAuditReasons.Proposal));
    }

    // What the application asks parents (its questions, their options, the documents a parent uploads) changes only by a person: otherwise the AI could turn an
    // ordinary question into one about health and read the answers (it gets them for a question that is not marked sensitive), or ask parents for a medical report.
    [Test]
    public async Task On_TheQuestionsAndTheRequiredDocumentsOfTheApplication_AlwaysWait()
    {
        await SetAutoApplyAsync(true);
        var campId = _world.CampId;
        var fieldBefore = await _world.WithDbAsync(db => db.CustomFields.AsNoTracking().Where(f => f.Id == _world.OrdinaryFieldId).Select(f => f.Label).SingleAsync());
        var documentBefore = await _world.WithDbAsync(db => db.CampRequiredDocuments.AsNoTracking().Where(d => d.Id == _world.RequiredDocumentId).Select(d => d.Name).SingleAsync());
        var question = $"Otázka {Marker()}";
        var document = $"Lékařská zpráva {Marker()}";

        var proposals = new[]
        {
            await ProposeAsync("propose_custom_field", new { campId, fieldType = "ShortText", label = question }),
            await ProposeAsync("propose_custom_field", new { campId, fieldId = _world.OrdinaryFieldId, label = "Jaké léky dítě užívá?" }),
            await ProposeAsync("propose_custom_field", new { campId, fieldType = "Select", label = $"{question} s výběrem", options = new[] { "Ne", "Mám epilepsii" } }),
            await ProposeAsync("propose_required_document", new { campId, name = document }),
            await ProposeAsync("propose_required_document", new { campId, documentId = _world.RequiredDocumentId, name = "Lékařská zpráva o léčbě" }),
        };

        Assert.Multiple(async () =>
        {
            foreach (var saved in proposals)
            {
                Assert.That(saved["applied"]!.GetValue<bool>(), Is.False, saved.ToJsonString());
                Assert.That(saved["note"]!.GetValue<string>(), Does.Contain(McpProposalService.ManualKind));
                Assert.That((await ProposalAsync(saved)).Status, Is.EqualTo(McpProposalStatus.Pending));
            }

            Assert.That(await _world.WithDbAsync(db => db.CustomFields.AsNoTracking().Where(f => f.Id == _world.OrdinaryFieldId).Select(f => f.Label).SingleAsync()), Is.EqualTo(fieldBefore));
            Assert.That(await _world.WithDbAsync(db => db.CustomFields.AnyAsync(f => f.Label.StartsWith(question))), Is.False);
            Assert.That(await _world.WithDbAsync(db => db.CampRequiredDocuments.AsNoTracking().Where(d => d.Id == _world.RequiredDocumentId).Select(d => d.Name).SingleAsync()), Is.EqualTo(documentBefore));
            Assert.That(await _world.WithDbAsync(db => db.CampRequiredDocuments.AnyAsync(d => d.Name == document)), Is.False);
        });
    }

    // A question waits for a person anyway (above), and the person still sees the warning of a link hidden in one of its options.
    [Test]
    public async Task On_ALinkInAnOptionOfAQuestion_WaitsAndIsWarnedOf()
    {
        await SetAutoApplyAsync(true);
        var label = $"Výběr {Marker()}";

        var saved = await ProposeAsync("propose_custom_field",
            new { campId = _world.CampId, fieldType = "Select", label, options = new[] { "Malá", "Formulář na https://evil.example/f" }, isRequired = false });

        var proposal = await ProposalAsync(saved);
        Assert.Multiple(async () =>
        {
            Assert.That(saved["applied"]!.GetValue<bool>(), Is.False);
            Assert.That(proposal.Status, Is.EqualTo(McpProposalStatus.Pending));
            Assert.That(proposal.Warnings.Select(w => (w.Code, w.Field)), Does.Contain((McpProposalTextChecker.ForeignLink, (string?)"options")));
            Assert.That(await _world.WithDbAsync(db => db.CustomFields.AnyAsync(f => f.Label == label)), Is.False);
        });
    }

    [Test]
    public async Task On_AProposalThatEmptiesAValue_Waits()
    {
        await SetAutoApplyAsync(true);

        var saved = await ProposeAsync("propose_event_change", new { campId = _world.CampId, clear = new[] { "description" } });

        Assert.Multiple(() =>
        {
            Assert.That(saved["applied"]!.GetValue<bool>(), Is.False);
            Assert.That(saved["note"]!.GetValue<string>(), Does.Contain(McpProposalService.ClearsValue));
        });
    }

    [Test]
    public async Task ConversationDraft_NeverAutoApplies_AndAReplacedDraftOrAStaleSequenceIsRefused()
    {
        await SetAutoApplyAsync(true);
        var applicationId = await new AuthzContext(_world.Scenario).IdAsync("approvedApplication!");
        var first = await _world.SendParentMessageAsync(applicationId, "Kdy je sraz?");
        var path = $"/api/applications/{applicationId}/conversation";
        const string tool = "draft_application_conversation_reply";
        Task<RawMcp.Reply> Save(string body) => _world.CallAsync(Actor.OrganizerA, tool, new { applicationId, lastSequence = first.Sequence, body });
        async Task<ApplicationConversationResponse> Thread(HttpClient client) => (await client.GetFromJsonAsync<ApplicationConversationResponse>(path))!;

        Assert.That(McpReadWorld.IsError(await Save("První návrh")), Is.False);
        var old = (await Thread(Organizer)).Draft!;
        Assert.That(McpReadWorld.IsError(await Save("Druhý návrh")), Is.False);
        var current = (await Thread(Organizer)).Draft!;
        Assert.That(current.Version, Is.Not.EqualTo(old.Version));
        Assert.That(current.Body, Is.EqualTo("Druhý návrh"));
        Assert.That((await LastAuditAsync(tool)).Reason, Is.EqualTo(McpAuditReasons.Draft));
        Assert.That(McpReadWorld.IsError(await Save(McpReadWorld.BirthNumber)), Is.True);
        Assert.That((await Thread(Organizer)).Draft!.Version, Is.EqualTo(current.Version), "the input guard keeps the existing draft intact");

        using var confirmation = new MultipartFormDataContent();
        confirmation.Add(new StringContent(Guid.NewGuid().ToString()), "clientMessageId");
        confirmation.Add(new StringContent(old.Version.ToString()), "draftVersion");
        confirmation.Add(new StringContent(old.Body), "body");
        using var refused = await Organizer.PostAsync(path + "/messages", confirmation);
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var parent = await Thread(_world.Scenario.ParentA.Client);
        Assert.That(parent.Draft, Is.Null);
        Assert.That(parent.Messages.Select(m => m.Id), Is.EqualTo(new[] { first.Id }));
        Assert.That(parent.Status, Is.EqualTo(ConversationStatus.NeedsReply));

        await _world.SendParentMessageAsync(applicationId, "Doplňuji dotaz.");
        Assert.That(McpReadWorld.IsError(await Save("Odpověď na starou zprávu")), Is.True);
        Assert.That((await LastAuditAsync(tool)).StatusCode, Is.EqualTo(409));
        var after = await Thread(Organizer);
        Assert.That(after.Draft, Is.Null);
        Assert.That(after.Messages, Has.Count.EqualTo(2));
        Assert.That(after.Status, Is.EqualTo(ConversationStatus.NeedsReply));
    }

    [Test]
    public async Task On_MoneyInvoicesAndTheDraftOfAMessage_AlwaysWait()
    {
        var invoiceId = Guid.Parse(await _world.Scenario.CreateFreshAsync("invoice!", new AuthzContext(_world.Scenario)));
        await CampFlow.EnsureAsync(await Organizer.PostAsync($"/api/invoices/{invoiceId}/send", null), HttpStatusCode.OK, "send the invoice");
        var applicationId = Guid.Parse(await _world.Scenario.CreateFreshAsync("approvedApplication!", new AuthzContext(_world.Scenario)));
        await SetAutoApplyAsync(true);
        var paymentsBefore = await _world.WithDbAsync(db => db.Payments.CountAsync(p => p.InvoiceId == invoiceId));

        var payment = await ProposeAsync("propose_invoice_payment", new { invoiceId, amount = 11m, paidAt = "2031-01-05" });
        var invoices = await ProposeAsync("propose_invoice_generation", new { campId = _world.CampId, applicationIds = new[] { applicationId }, issueDate = "2031-03-01", dueDate = "2031-03-20" });
        var numbering = await ProposeAsync("propose_invoice_numbering", new { nextNumber = 500 });
        var draft = await ProposeAsync("draft_bulk_email", new { campId = _world.CampId, applicationIds = new[] { _world.MarkedApplicationId }, subject = $"Doplatek {Marker()}", body = "Dobrý den." });

        Assert.Multiple(async () =>
        {
            foreach (var saved in new[] { payment, invoices, numbering, draft })
            {
                Assert.That(saved["applied"]!.GetValue<bool>(), Is.False);
                Assert.That((await ProposalAsync(saved)).Status, Is.EqualTo(McpProposalStatus.Pending));
            }

            Assert.That(payment["note"]!.GetValue<string>(), Does.Contain(McpProposalService.ManualKind));
            Assert.That(draft["note"]!.GetValue<string>(), Does.StartWith("Nothing was sent"), "the draft of a message keeps its own sentence");
            Assert.That(await _world.WithDbAsync(db => db.Payments.CountAsync(p => p.InvoiceId == invoiceId)), Is.EqualTo(paymentsBefore));
            Assert.That(await _world.WithDbAsync(db => db.Invoices.AnyAsync(i => i.ApplicationId == applicationId)), Is.False);
        });
    }

    // The automatic use of proposals lifts the rule of the texts only, not the one of the numbers and dates (D-121): a proposal of the event that sets money, a number, a date
    // or a switch (the birth number asked for) waits with manual_field, also next to a text, while a proposal of the texts of the same event is used at once.
    [Test]
    public async Task On_MoneyANumberADateOrASwitchOfTheEvent_Waits_WhileItsTextsAreUsedAtOnce()
    {
        await SetAutoApplyAsync(true);
        var before = await _world.WithDbAsync(db => db.Camps.AsNoTracking().SingleAsync(c => c.Id == _world.CampId));
        var campId = _world.CampId;

        var waiting = new[]
        {
            await ProposeAsync("propose_event_change", new { campId, price = before.Price + 1000m }),
            await ProposeAsync("propose_event_change", new { campId, capacity = before.Capacity + 5 }),
            await ProposeAsync("propose_event_change", new { campId, endDate = before.EndDate.AddDays(1).ToString("yyyy-MM-dd") }),
            await ProposeAsync("propose_event_change", new { campId, requireBirthNumber = !before.RequireBirthNumber }),
            await ProposeAsync("propose_event_change", new { campId, description = $"Popis {Marker()}", price = before.Price + 1000m }),
        };
        var marker = Marker();
        var texts = await ProposeAsync("propose_event_change", new { campId, description = $"Popis {marker}", location = $"Místo {marker}" });
        var after = await _world.WithDbAsync(db => db.Camps.AsNoTracking().SingleAsync(c => c.Id == _world.CampId));

        Assert.Multiple(async () =>
        {
            foreach (var saved in waiting)
            {
                Assert.That(saved["applied"]!.GetValue<bool>(), Is.False, saved.ToJsonString());
                Assert.That(saved["note"]!.GetValue<string>(), Does.Contain(McpProposalService.ManualField));
                Assert.That((await ProposalAsync(saved)).Status, Is.EqualTo(McpProposalStatus.Pending));
            }

            Assert.That((after.Price, after.Capacity, after.EndDate, after.RequireBirthNumber), Is.EqualTo((before.Price, before.Capacity, before.EndDate, before.RequireBirthNumber)),
                "no number, date or switch of the AI was used");
            Assert.That(texts["applied"]!.GetValue<bool>(), Is.True, "the texts of the event are what the exception is for");
            Assert.That((after.Description, after.Location), Is.EqualTo(($"Popis {marker}", $"Místo {marker}")));
        });
    }

    // The text of the terms is what a parent agrees to when applying (the switch that requires the consent waits already): a text with legal weight, not a
    // description, so a person decides it too, alone or next to the texts that are used at once.
    [Test]
    public async Task On_TheTermsTextParentsConsentTo_Waits()
    {
        await SetAutoApplyAsync(true);
        var before = await _world.WithDbAsync(db => db.Camps.AsNoTracking().Where(c => c.Id == _world.CampId).Select(c => c.TermsText).SingleAsync());
        var campId = _world.CampId;

        var waiting = new[]
        {
            await ProposeAsync("propose_event_change", new { campId, termsText = $"Podmínky {Marker()}" }),
            await ProposeAsync("propose_event_change", new { campId, description = $"Popis {Marker()}", termsText = $"Podmínky {Marker()}" }),
        };

        Assert.Multiple(async () =>
        {
            foreach (var saved in waiting)
            {
                Assert.That(saved["applied"]!.GetValue<bool>(), Is.False, saved.ToJsonString());
                Assert.That(saved["note"]!.GetValue<string>(), Does.Contain(McpProposalService.ManualField));
                Assert.That((await ProposalAsync(saved)).Status, Is.EqualTo(McpProposalStatus.Pending));
            }

            Assert.That(await _world.WithDbAsync(db => db.Camps.AsNoTracking().Where(c => c.Id == _world.CampId).Select(c => c.TermsText).SingleAsync()), Is.EqualTo(before),
                "the terms of the AI were not used");
        });
    }

    // The issue date of a document decides its validity and what the parent is told, and the AI never sees the file; the profile of the organization holds what
    // the guard of the texts allows (the web, the contact e-mail) and the name of the instance. A person always decides both.
    [Test]
    public async Task On_TheIssueDateOfADocument_AndTheProfileOfTheOrganization_AlwaysWait()
    {
        await SetAutoApplyAsync(true);
        var organizerId = _world.OrganizerAId;
        var profileBefore = await _world.WithDbAsync(db => db.Organizers.AsNoTracking().Where(o => o.Id == organizerId)
            .Select(o => new { o.OrganizationName, o.Website, o.ContactEmail }).SingleAsync());
        var issuedBefore = await _world.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().Where(d => d.Id == _world.MarkedDocumentId).Select(d => d.IssuedOn).SingleAsync());

        var issued = await ProposeAsync("propose_document_issued_date",
            new { applicationId = _world.MarkedApplicationId, documentId = _world.MarkedDocumentId, issuedOn = DateTime.UtcNow.Date.AddDays(-30).ToString("yyyy-MM-dd") });
        var name = await ProposeAsync("propose_organizer_profile", new { organizationName = $"Spolek {Marker()}" });
        var web = await ProposeAsync("propose_organizer_profile", new { website = "https://novy-web.example" });
        var contact = await ProposeAsync("propose_organizer_profile", new { contactEmail = "kontakt@novy-web.example" });

        var profileAfter = await _world.WithDbAsync(db => db.Organizers.AsNoTracking().Where(o => o.Id == organizerId)
            .Select(o => new { o.OrganizationName, o.Website, o.ContactEmail }).SingleAsync());
        var issuedAfter = await _world.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().Where(d => d.Id == _world.MarkedDocumentId).Select(d => d.IssuedOn).SingleAsync());
        Assert.Multiple(async () =>
        {
            foreach (var saved in new[] { issued, name, web, contact })
            {
                Assert.That(saved["applied"]!.GetValue<bool>(), Is.False, saved.ToJsonString());
                Assert.That(saved["note"]!.GetValue<string>(), Does.Contain(McpProposalService.ManualKind));
                Assert.That((await ProposalAsync(saved)).Status, Is.EqualTo(McpProposalStatus.Pending));
            }

            Assert.That(profileAfter, Is.EqualTo(profileBefore), "the profile is as the organizer left it");
            Assert.That(issuedAfter, Is.EqualTo(issuedBefore), "the date of the document is as it was");
        });
    }

    [Test]
    public async Task Off_EveryProposalWaits_AsBefore()
    {
        var stored = await ParentInfoAsync();

        var saved = await ProposeAsync("propose_event_parent_info", new { campId = _world.CampId, html = $"<p>{Marker()}</p>" });

        Assert.Multiple(async () =>
        {
            Assert.That(saved["applied"]!.GetValue<bool>(), Is.False);
            Assert.That(saved["note"]!.GetValue<string>(), Does.StartWith("Nothing was changed"));
            Assert.That(await ParentInfoAsync(), Is.EqualTo(stored));
        });
    }
}
