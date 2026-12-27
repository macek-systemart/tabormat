using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// "Povolit AI přístup ke všem údajům", end to end: the owner turns it on after one confirmation, and then the assistant of the parent and of the organizer reads every value the services give the same
/// user over REST, the content of the uploaded files included. It decides <b>what</b> of an item is returned, never <b>whose</b>: somebody of the other tenant gets "not found" and nothing, from every read tool, as
/// without it. Turned off again, the answers are what they were. The log and the audits never hold a value. The choice is the instance's, so the class has a database of its own.
/// </summary>
[TestFixture]
public class McpAllDataTests
{
    private const string TypedBirthNumber = "140510/1005";
    private const string ParentNote = "POZNAMKA-RODICE-MARKER-4711";

    private IsolatedDatabase _database = null!;
    private McpReadWorld _world = null!;
    private int _logStart;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("mcp_all_data");
        _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
        {
            [_database.Setting.Key] = _database.Setting.Value,
            ["Mcp:WritePermitLimit"] = "1000",
        });
        await _world.AddMarkedConversationAsync();
        // A birth number typed into a free text: masked without the access, as it was typed with it.
        await _world.WithDbAsync(async db =>
        {
            await db.Applications.Where(a => a.Id == _world.MarkedApplicationId).ExecuteUpdateAsync(set => set.SetProperty(a => a.RejectionReason, $"číslo {TypedBirthNumber} nesedí"));
            return await db.ApplicationConsents.Where(c => c.ApplicationId == _world.MarkedApplicationId).ExecuteUpdateAsync(set => set.SetProperty(c => c.ParentNote, ParentNote));
        });
        _logStart = _world.Sink.Events.Count;
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        try
        {
            await TheLogAndTheAudits_OfTheWholeClass_HoldNoValueAsync();
        }
        finally
        {
            _world.Dispose();
            await _database.DisposeAsync();
        }
    }

    [SetUp]
    public Task TurnItOnAsync() => SetAsync(true);

    private HttpClient Organizer => _world.SessionOf(Actor.OrganizerA).Client;

    private Task<HttpResponseMessage> PutAsync(bool allow, bool confirm)
    {
        // The clock of the host stands still: each save gets a moment of its own, so the entries of the audit of the instance keep their order.
        _world.Host.Time.Advance(TimeSpan.FromMilliseconds(1));
        return Organizer.PutAsJsonAsync("/api/mcp/settings", new UpdateMcpSettingsRequest { AllowSensitiveData = allow, ConfirmSensitiveDataRisk = confirm });
    }

    private async Task SetAsync(bool allow)
    {
        var response = await PutAsync(allow, confirm: allow);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private async Task<JsonNode> ReadAsync(Actor actor, string tool, object arguments)
    {
        var reply = await _world.CallAsync(actor, tool, arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} as {actor}: {reply.Body}");
        return McpReadWorld.StructuredOf(reply)!;
    }

    private static JsonObject[] BlocksOf(RawMcp.Reply reply) => [.. reply.Json()!["result"]!["content"]!.AsArray().Select(block => block!.AsObject())];

    private async Task<(JsonNode View, JsonObject[] Blocks)> FileAsync(Actor actor, object arguments)
    {
        var reply = await _world.CallAsync(actor, FileTools.ToolName, arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.False, $"{actor}: {reply.Body}");
        return (McpReadWorld.StructuredOf(reply)!, BlocksOf(reply));
    }

    private static byte[] BytesOf(JsonObject[] blocks) => Convert.FromBase64String(blocks.Single(b => b["type"]!.GetValue<string>() == "resource")["resource"]!["blob"]!.GetValue<string>());

    private async Task TheLogAndTheAudits_OfTheWholeClass_HoldNoValueAsync()
    {
        string[] values =
        [
            .. McpReadWorld.ForbiddenMarkers, TypedBirthNumber, ParentNote, McpReadWorld.MarkedChildLastName, McpReadWorld.AuthorizedPersonName, "Testovací", "marker-dokument", "potvrzeni.pdf",
        ];
        var log = _world.Sink.Events.Skip(_logStart).Select(e => e.RenderMessage() + "\n" + string.Join("\n", e.Properties.Select(p => $"{p.Key}={p.Value}")) + "\n" + e.Exception).ToList();
        var audits = await _world.WithDbAsync(async db => (await db.McpAuditEntries.AsNoTracking().ToListAsync()).Select(e => JsonSerializer.Serialize(e))
            .Concat((await db.InstanceAuditEntries.AsNoTracking().ToListAsync()).Select(e => JsonSerializer.Serialize(e))).ToList());

        foreach (var value in values)
        {
            Assert.That(log.Where(t => t.Contains(value, StringComparison.Ordinal)), Is.Empty, $"the log holds '{value}'");
            Assert.That(audits.Where(t => t.Contains(value, StringComparison.Ordinal)), Is.Empty, $"an audit holds '{value}'");
        }
    }

    // ---- the switch ----

    [Test]
    public async Task TurningItOn_TakesOneConfirmation_AndTheAuditOfTheInstanceSaysWho_WithoutAnyDetail()
    {
        await SetAsync(false);
        var userId = _world.SessionOf(Actor.OrganizerA).UserId;
        Task<List<(string Action, string? Detail)>> AuditAsync() => _world.WithDbAsync(async db =>
            (await db.InstanceAuditEntries.AsNoTracking().Where(e => e.UserId == userId).OrderBy(e => e.CreatedAt).Select(e => new { e.Action, e.Detail }).ToListAsync()).Select(e => (e.Action, e.Detail)).ToList());
        var before = (await AuditAsync()).Count;

        var refused = await PutAsync(allow: true, confirm: false);
        var kept = await Organizer.GetFromJsonAsync<McpSettingsResponse>("/api/mcp/settings");
        var confirmed = await PutAsync(allow: true, confirm: true);
        var again = await PutAsync(allow: true, confirm: false);
        var features = await _world.Host.Factory.CreateClient().GetFromJsonAsync<InstanceFeaturesResponse>("/api/system/features");
        var untouched = await Organizer.PutAsJsonAsync("/api/mcp/settings", new UpdateMcpSettingsRequest { Enabled = true });
        var on = (await untouched.Content.ReadFromJsonAsync<McpSettingsResponse>())!;
        await SetAsync(false);
        var off = await _world.Host.Factory.CreateClient().GetFromJsonAsync<InstanceFeaturesResponse>("/api/system/features");

        Assert.Multiple(async () =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await refused.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>(), Is.EqualTo(McpInstanceSettingsService.ConfirmSensitiveDataText));
            Assert.That(kept!.AllowSensitiveData, Is.False, "nothing was saved");
            Assert.That(confirmed.StatusCode, Is.EqualTo(HttpStatusCode.OK), "one confirmation, no password");
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.OK), "keeping it on needs none");
            Assert.That(features!.AiReadsAllData, Is.True, "the page that connects an AI application tells everybody what it will see");
            Assert.That(on.AllowSensitiveData, Is.True, "a save of another switch does not touch it");
            Assert.That(on.Tools.Where(t => t.NeedsAllData).Select(t => t.Name), Is.EqualTo(new[] { FileTools.ToolName }));
            Assert.That(off!.AiReadsAllData, Is.False);
            Assert.That((await AuditAsync()).Skip(before), Is.EqualTo(new[] { (InstanceAuditActions.AiSensitiveDataOn, (string?)null), (InstanceAuditActions.AiSensitiveDataOff, (string?)null) }),
                "one entry per change, none for a refusal or a save that changed nothing");
        });
    }

    [Test]
    public async Task TurnedOffAgain_TheAnswersAreWhatTheyWereBefore_AndTheFileToolIsRefusedAndAudited()
    {
        (string Tool, object Arguments)[] calls =
        [
            ("get_application", new { applicationId = _world.MarkedApplicationId, detail = "full" }),
            ("get_application_child", new { applicationId = _world.MarkedApplicationId }),
            ("get_application_guardians", new { applicationId = _world.MarkedApplicationId }),
            ("get_application_consents", new { applicationId = _world.MarkedApplicationId }),
            ("get_application_custom_fields", new { applicationId = _world.MarkedApplicationId }),
            ("get_application_logistics", new { applicationId = _world.MarkedApplicationId, detail = "full" }),
            ("get_application_conversation", new { applicationId = _world.MarkedApplicationId }),
            ("list_application_conversations", new { campId = _world.CampId }),
            ("list_change_requests", new { applicationId = _world.MarkedApplicationId }),
        ];
        async Task<List<string>> AnswersAsync()
        {
            var answers = new List<string>();
            foreach (var (tool, arguments) in calls)
            {
                answers.Add((await ReadAsync(Actor.OrganizerA, tool, arguments)).ToJsonString());
            }

            return answers;
        }

        await SetAsync(false);
        var before = await AnswersAsync();
        await SetAsync(true);
        var on = await AnswersAsync();
        await SetAsync(false);
        var after = await AnswersAsync();
        var listed = await _world.ToolNamesAsync(Actor.OrganizerA);
        var call = await _world.CallAsync(Actor.OrganizerA, FileTools.ToolName, new { source = "ApplicationDocument", fileId = _world.MarkedDocumentId, applicationId = _world.MarkedApplicationId });
        var audit = (await Organizer.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("/api/mcp/audit?pageSize=50"))!.Items.First(e => e.Tool == FileTools.ToolName);

        Assert.Multiple(() =>
        {
            Assert.That(after, Is.EqualTo(before), "from the next call, without a restart");
            for (var i = 0; i < calls.Length; i++)
            {
                Assert.That(on[i], Is.Not.EqualTo(before[i]), $"{calls[i].Tool}: the access adds something to it");
            }

            Assert.That(string.Join("\n", before), Does.Not.Contain("\"birthNumber\":").And.Not.Contain("untrustedHealthRestrictions").And.Not.Contain("\"address\":"), "not even the names of the sensitive properties");
            Assert.That(before[0], Does.Not.Contain(TypedBirthNumber));
            Assert.That(listed, Does.Not.Contain(FileTools.ToolName));
            Assert.That(McpReadWorld.IsError(call), Is.True);
            Assert.That(McpReadWorld.TextOf(call), Is.EqualTo(McpToolSwitches.AllDataText));
            Assert.That(audit.Outcome, Is.EqualTo(McpAuditOutcome.Rejected));
        });
    }

    // ---- what the owner of the data gets ----

    [TestCase(Actor.ParentA)]
    [TestCase(Actor.OrganizerA)]
    public async Task TheOwner_ReadsEveryValueTheRestApiGivesHim(Actor actor)
    {
        var application = new { applicationId = _world.MarkedApplicationId };
        var rest = _world.SessionOf(actor).Client;
        var restChild = (await rest.GetFromJsonAsync<GetChildInfoResponse>($"/api/applications/{_world.MarkedApplicationId}/child"))!;
        var restGuardians = (await rest.GetFromJsonAsync<GetGuardiansResponse>($"/api/applications/{_world.MarkedApplicationId}/guardians"))!;
        var restConsents = (await rest.GetFromJsonAsync<GetConsentsResponse>($"/api/applications/{_world.MarkedApplicationId}/consents"))!;

        var child = await ReadAsync(actor, "get_application_child", application);
        var guardians = await ReadAsync(actor, "get_application_guardians", application);
        var consents = await ReadAsync(actor, "get_application_consents", application);
        var fields = (await ReadAsync(actor, "get_application_custom_fields", application))["fields"]!.AsArray();
        var logistics = await ReadAsync(actor, "get_application_logistics", application);
        var request = (await ReadAsync(actor, "list_change_requests", application))["items"]!.AsArray().Single(r => r!["id"]!.GetValue<Guid>() == _world.ChangeRequestId)!;
        var overview = await ReadAsync(actor, "get_application", application);

        JsonNode Field(string label) => fields.Single(f => f!["label"]!.GetValue<string>() == label)!;
        JsonNode Requested(string key) => request["fields"]!.AsArray().Single(f => f!["key"]!.GetValue<string>() == key)!;
        Assert.Multiple(() =>
        {
            Assert.That(restChild.BirthNumber, Is.Not.Null.And.Not.Empty, "the event asks for the birth number, so both see it");
            Assert.That(child["birthNumber"]!.GetValue<string>(), Is.EqualTo(restChild.BirthNumber));
            Assert.That(child["healthInsuranceCompany"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.InsurerMarker));
            Assert.That(child["untrustedHealthRestrictions"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.HealthMarker));
            Assert.That(guardians["primary"]!["address"]?.GetValue<string>(), Is.Not.Null.And.EqualTo(restGuardians.PrimaryGuardian!.Address));
            Assert.That(consents["untrustedParentNote"]?.GetValue<string>(), Is.EqualTo(ParentNote).And.EqualTo(restConsents.ParentNote));
            Assert.That(fields.Select(f => f!["hidden"]!.GetValue<bool>()), Has.All.False, "no answer is hidden");
            Assert.That(Field("Tajné poznámky")["untrustedText"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.SecretAnswerMarker));
            Assert.That(Field("Tajné číslo")["number"]!.GetValue<decimal>(), Is.EqualTo(decimal.Parse(McpReadWorld.SecretNumberText, System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(Field("Tajné datum")["date"]!.GetValue<string>(), Does.StartWith(McpReadWorld.SecretDateText));
            Assert.That(Field("Tajná odpověď ano či ne")["checked"]!.GetValue<bool>(), Is.True);
            Assert.That(Field("Tajný výběr více")["selectedOptions"]!.AsArray().Select(o => o!.GetValue<string>()), Is.EqualTo(new[] { McpReadWorld.MultiOptionLabel }));
            Assert.That(Field("Tajný soubor")["untrustedFileName"]!.GetValue<string>(), Is.EqualTo("Tajný soubor.pdf"));
            Assert.That(logistics["untrustedNote"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.LogisticsNoteMarker));
            Assert.That(logistics["earlyPickup"]!["untrustedReason"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.PickupReasonMarker));
            Assert.That(request["untrustedNote"]!.GetValue<string>(), Is.EqualTo("překlep v přihlášce"));
            // The application shows the requested birth number only to the organizer who decides about it; the assistant gets what its user gets.
            Assert.That(request["hasMaskedFields"]!.GetValue<bool>(), Is.EqualTo(actor == Actor.ParentA));
            Assert.That(Requested("birthNumber")["untrustedRequestedValue"]?.GetValue<string>().Replace("/", string.Empty), Is.EqualTo(actor == Actor.ParentA ? null : CampFlow.ValidBirthNumber.Replace("/", string.Empty)));
            Assert.That(Requested("healthInsurance")["untrustedRequestedValue"]!.GetValue<string>(), Does.Contain(McpReadWorld.RequestedInsurerMarker));
            Assert.That(overview["rejectionReason"]!.GetValue<string>(), Is.EqualTo($"číslo {TypedBirthNumber} nesedí"), "a birth number typed into a text is not masked");
        });
    }

    [Test]
    public async Task Conversation_OnlyMetadataByDefault_AndTheDraftBelongsOnlyToTheOwner_EvenWithAllData()
    {
        var applicationId = _world.MarkedApplicationId;
        var path = $"/api/applications/{applicationId}/conversation";
        var before = (await Organizer.GetFromJsonAsync<ApplicationConversationResponse>(path))!;
        Assert.That(before.UnreadCount, Is.Positive);
        await SetAsync(false);
        var saved = await _world.CallAsync(Actor.OrganizerA, "draft_application_conversation_reply", new { applicationId, lastSequence = before.LastSequence, body = McpReadWorld.ConversationDraftMarker });
        Assert.That(McpReadWorld.IsError(saved), Is.False, saved.Body);
        var metadata = await _world.CallAsync(Actor.OrganizerA, "get_application_conversation", new { applicationId });
        var list = await _world.CallAsync(Actor.OrganizerA, "list_application_conversations", new { campId = _world.CampId });
        var file = await _world.CallAsync(Actor.ParentA, FileTools.ToolName, new { source = "ConversationAttachment", applicationId, messageId = _world.FirstMessageId, fileId = _world.ConversationAttachmentId });
        Assert.That(McpReadWorld.StructuredOf(metadata)!["messages"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(McpReadWorld.StructuredOf(list)!["items"]!.AsArray(), Is.Not.Empty);
        var output = string.Join("\n", new[] { saved, metadata, list, file }.Select(McpReadWorld.Searchable));
        McpReadToolMatrixTests.AssertNothingSensitive("conversation", Actor.OrganizerA, output);
        Assert.That(output, Does.Not.Contain("untrustedBody").And.Not.Contain("untrustedFileName").And.Not.Contain("untrustedCampName").And.Not.Contain("untrustedChildName")
            .And.Not.Contain(McpReadWorld.MarkedChildLastName));
        Assert.That(McpReadWorld.TextOf(file), Is.EqualTo(McpToolSwitches.AllDataText));

        await SetAsync(true);
        var queue = await ReadAsync(Actor.OrganizerA, "list_application_conversations", new { status = "NeedsReply", unreadOnly = true });
        var item = queue["items"]!.AsArray().Single(i => i!["applicationId"]!.GetValue<Guid>() == applicationId)!;
        Assert.That(item["untrustedCampName"]!.GetValue<string>(), Is.Not.Empty);
        Assert.That(item["untrustedChildName"]!.GetValue<string>(), Does.Contain(McpReadWorld.MarkedChildLastName));
        foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA })
        {
            var thread = await ReadAsync(actor, "get_application_conversation", new { applicationId });
            var first = thread["messages"]![0]!;
            Assert.That(first["untrustedBody"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.ConversationMarker));
            Assert.That(first["attachments"]![0]!["untrustedFileName"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.ConversationFileName));
            Assert.That(thread["notice"]!.GetValue<string>(), Is.EqualTo(McpUntrusted.Notice));
            if (actor == Actor.OrganizerA)
            {
                Assert.That(thread["draft"]!["untrustedBody"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.ConversationDraftMarker));
            }
            else
            {
                Assert.That(thread["draft"], Is.Null);
            }

            Assert.That(thread.ToJsonString(), Does.Not.Contain("version").And.Not.Contain(Convert.ToBase64String(McpReadWorld.ConversationBytes)));
        }

        var after = (await Organizer.GetFromJsonAsync<ApplicationConversationResponse>(path))!;
        Assert.That((after.Status, after.LastSequence, after.LastReadSequence, after.UnreadCount), Is.EqualTo((before.Status, before.LastSequence, before.LastReadSequence, before.UnreadCount)));
        Assert.That(after.Draft!.Body, Is.EqualTo(McpReadWorld.ConversationDraftMarker));
    }

    [TestCaseSource(nameof(ReadTools))]
    public async Task EveryReadTool_AnswersTheOwnerWithinItsSchema_AndNeverWithAnInvoiceFile(string tool)
    {
        foreach (var testCase in McpToolCases.CasesOf(tool).Where(c => c.SkipSweepBecause is null))
        {
            foreach (var actor in McpToolCases.ActorsOf(RolesOf(tool).RolePolicy).Where(a => a is Actor.ParentA or Actor.OrganizerA or Actor.Admin))
            {
                var schemas = await _world.OutputSchemasAsync(actor);
                foreach (var full in testCase.Details)
                {
                    var marker = testCase.Marker(_world, actor);
                    var reply = await _world.CallUntilAsync(actor, tool, await testCase.ArgumentsAsync(_world, full), marker);
                    var answer = McpReadWorld.Searchable(reply);

                    Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} as {actor} (full={full}): {answer}");
                    Assert.That(answer, Does.Contain(marker), $"{tool} as {actor} (full={full})");
                    McpReadToolMatrixTests.AssertWithinSchema($"{tool} as {actor} (full={full})", McpReadWorld.StructuredOf(reply), schemas[tool]);
                    Assert.That(answer, Does.Not.Contain(Encoding.UTF8.GetString(McpReadWorld.InvoiceFileBytes)).And.Not.Contain(Convert.ToBase64String(McpReadWorld.InvoiceFileBytes)), tool);
                }
            }
        }
    }

    [Test]
    public async Task ASensitiveProperty_IsNeverRequiredByTheSchema_SoAnAnswerWithoutItIsValidToo()
    {
        var schemas = await _world.OutputSchemasAsync(Actor.OrganizerA);

        static IEnumerable<string> Required(JsonNode? node) => node switch
        {
            JsonObject o => (o["required"] is JsonArray names ? names.Select(n => n!.GetValue<string>()) : []).Concat(o.SelectMany(p => Required(p.Value))),
            JsonArray a => a.SelectMany(Required),
            _ => [],
        };
        Assert.Multiple(() =>
        {
            foreach (var tool in new[] { "get_application_child", "get_application_guardians", "get_application_consents", "get_application_logistics", "list_change_requests", FileTools.ToolName })
            {
                Assert.That(Required(schemas[tool]).Intersect(["birthNumber", "healthInsuranceCompany", "untrustedHealthRestrictions", "address", "untrustedParentNote", "untrustedNote", "untrustedReason", "decisionNote",
                    "untrustedText"]), Is.Empty, tool);
            }
            Assert.That(Required(schemas["get_application_conversation"]).Intersect(["untrustedBody", "untrustedFileName"]), Is.Empty);
            Assert.That(Required(schemas["list_application_conversations"]).Intersect(["untrustedCampName", "untrustedChildName"]), Is.Empty);
        });
    }

    // ---- somebody else ----

    public static IEnumerable<string> ReadTools => McpToolCases.Registered.Where(t => t.ReadOnly).Select(t => t.Name);

    private static McpToolCases.ToolRoles RolesOf(string tool) => McpToolCases.Registered.Single(t => t.Name == tool);

    [TestCaseSource(nameof(ReadTools))]
    public async Task SomebodyElse_GetsNothingOfTheData_FromAnyReadTool(string tool)
    {
        string[] secrets =
        [
            .. McpReadWorld.ForbiddenMarkers, TypedBirthNumber, ParentNote, McpReadWorld.OrdinaryAnswerMarker, McpReadWorld.MarkedChildFirstName, McpReadWorld.MarkedChildLastName, McpReadWorld.AuthorizedPersonName,
            McpReadWorld.AuthorizedPersonPhone, McpReadWorld.RequestedFirstName, AuthzScenario.ChildFirstName, _world.InvoiceId.ToString(), _world.ChangeRequestId.ToString(),
        ];
        foreach (var testCase in McpToolCases.CasesOf(tool))
        {
            foreach (var actor in McpToolCases.Signed.Where(a => a is Actor.ParentB or Actor.OrganizerB || !McpToolCases.ActorsOf(RolesOf(tool).RolePolicy).Contains(a)))
            {
                foreach (var full in testCase.Details)
                {
                    var reply = await _world.CallAsync(actor, tool, await testCase.ArgumentsAsync(_world, full));
                    var answer = McpReadWorld.Searchable(reply);
                    var refused = McpToolCases.ActorsOf(RolesOf(tool).RolePolicy).Contains(actor)
                        && (testCase.Refusal == Refusal.StrangersOfAnyRole || testCase.Refusal == Refusal.OrganizerStrangers && actor == Actor.OrganizerB);

                    if (refused)
                    {
                        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText), $"{tool} as {actor}: somebody else's reads like one that does not exist");
                    }

                    foreach (var secret in secrets)
                    {
                        Assert.That(answer, Does.Not.Contain(secret), $"{tool} as {actor} (full={full})");
                    }
                }
            }
        }
    }

    // ---- files ----

    private IEnumerable<(string Source, object Arguments, byte[] Bytes)> Files()
    {
        yield return ("ApplicationDocument", new { source = "ApplicationDocument", fileId = _world.MarkedDocumentId, applicationId = _world.MarkedApplicationId }, McpReadWorld.DocumentBytes);
        yield return ("ApplicationFile", new { source = "ApplicationFile", fileId = _world.MarkedApplicationFileId, applicationId = _world.MarkedApplicationId }, McpReadWorld.ApplicationFileBytes);
        yield return ("CustomFieldFile", new { source = "CustomFieldFile", fileId = _world.FileFieldId, applicationId = _world.MarkedApplicationId }, McpReadWorld.CustomFieldFileBytes);
        yield return ("InboxAttachment", new { source = "InboxAttachment", fileId = _world.InboxAttachmentId, emailId = _world.InboxEmailId }, AuthzScenario.Pdf);
        yield return ("ConversationAttachment", new { source = "ConversationAttachment", fileId = _world.ConversationAttachmentId, applicationId = _world.MarkedApplicationId, messageId = _world.FirstMessageId },
            McpReadWorld.ConversationBytes);
    }

    [Test]
    public async Task TheContentOfAFile_IsWhatTheOwnerDownloads_AndNotFoundForEverybodyElse()
    {
        foreach (var (source, arguments, bytes) in Files())
        {
            foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA, Actor.ParentB, Actor.OrganizerB })
            {
                // The mailbox is the organizer's: for the parent the attachment does not exist, his own mail included.
                if (actor == Actor.OrganizerA || actor == Actor.ParentA && source != "InboxAttachment")
                {
                    var (view, blocks) = await FileAsync(actor, arguments);
                    Assert.That(BytesOf(blocks), Is.EqualTo(bytes), $"{source} as {actor}");
                    Assert.That((view["kind"]!.GetValue<string>(), view["originalAttached"]!.GetValue<bool>(), view["size"]!.GetValue<long>()), Is.EqualTo(("Pdf", true, (long)bytes.Length)), $"{source} as {actor}");
                    Assert.That(view["untrustedText"], Is.Null, "the bytes are no readable PDF, so there is no text and the call still answers");
                }
                else
                {
                    var reply = await _world.CallAsync(actor, FileTools.ToolName, arguments);
                    Assert.That((McpReadWorld.IsError(reply), McpReadWorld.TextOf(reply), BlocksOf(reply).Length), Is.EqualTo((true, McpToolResult.NotFoundText, 1)), $"{source} as {actor}");
                }
            }
        }
    }

    [Test]
    public async Task TheIdOfAFile_UnderAnApplicationItDoesNotBelongTo_IsNotFound_ForThePartiesOfTheOtherApplicationToo()
    {
        // The document of tenant A named under the own application of tenant B, and under the other application of parent A.
        foreach (var (actor, applicationId) in new[] { (Actor.ParentB, _world.ApplicationBId), (Actor.OrganizerB, _world.ApplicationBId), (Actor.ParentA, _world.ApplicationId) })
        {
            foreach (var (source, fileId) in new[] { ("ApplicationDocument", _world.MarkedDocumentId), ("ApplicationFile", _world.MarkedApplicationFileId) })
            {
                var reply = await _world.CallAsync(actor, FileTools.ToolName, new { source, fileId, applicationId });
                Assert.That((McpReadWorld.IsError(reply), McpReadWorld.TextOf(reply)), Is.EqualTo((true, McpToolResult.NotFoundText)), $"{source} as {actor}");
            }
        }
    }

    [Test]
    public async Task ConversationAttachment_MustBelongToBothTheMessageAndTheApplication()
    {
        var fileId = _world.ConversationAttachmentId;
        foreach (var (applicationId, messageId) in new[] { (_world.ApplicationId, _world.FirstMessageId), (_world.MarkedApplicationId, _world.LastMessageId) })
        {
            var reply = await _world.CallAsync(Actor.ParentA, FileTools.ToolName, new { source = "ConversationAttachment", applicationId, messageId, fileId });
            Assert.That((McpReadWorld.IsError(reply), McpReadWorld.TextOf(reply), BlocksOf(reply).Length), Is.EqualTo((true, McpToolResult.NotFoundText, 1)));
        }
    }

    [Test]
    public async Task APictureComesAsAPicture()
    {
        var fileId = await _world.WithDbAsync(async db =>
        {
            var file = await db.ApplicationFiles.AsNoTracking().SingleAsync(f => f.Id == _world.MarkedApplicationFileId);
            using var scope = _world.Host.Services.CreateScope();
            var png = Tabormat.Tests.TestDoubles.TestImages.Png(40, 20);
            using var stream = new MemoryStream(png);
            var (path, error, _) = await scope.ServiceProvider.GetRequiredService<IFileStorageService>().UploadApplicationFileAsync(_world.MarkedApplicationId, "ockovani.png", stream, png.Length);
            Assert.That(error, Is.Null);
            (file.Id, file.FileName, file.ContentType, file.Size, file.StoragePath) = (Guid.NewGuid(), "ockovani.png", "image/png", png.Length, path!);
            db.ApplicationFiles.Add(file);
            await db.SaveChangesAsync();
            return file.Id;
        });

        var (view, blocks) = await FileAsync(Actor.OrganizerA, new { source = "ApplicationFile", fileId, applicationId = _world.MarkedApplicationId });

        var image = blocks.Single(b => b["type"]!.GetValue<string>() == "image");
        var (_, width, height, pixels) = Tabormat.Tests.TestDoubles.TestImages.Decode(Convert.FromBase64String(image["data"]!.GetValue<string>()));
        pixels.Dispose();
        Assert.That((view["kind"]!.GetValue<string>(), view["originalAttached"]!.GetValue<bool>(), image["mimeType"]!.GetValue<string>(), width, height), Is.EqualTo(("Image", false, "image/png", 40, 20)));
    }

    // ---- what stays as it was ----

    [Test]
    public async Task AFieldTheEventHides_StaysHiddenFromTheOrganizersAssistant_AsInTheRestApi()
    {
        var organizer = _world.SessionOf(Actor.OrganizerA);
        var campId = await organizer.CreateOpenCampAsync();
        var applicationId = await _world.Scenario.Factory.SeedApprovedApplicationAsync(campId, _world.SessionOf(Actor.ParentA));
        await _world.WithDbAsync(async db =>
        {
            await db.ChildInfos.Where(c => c.ApplicationId == applicationId).ExecuteUpdateAsync(set => set.SetProperty(c => c.BirthNumber, McpReadWorld.BirthNumber));
            return 0;
        });
        async Task<string?> BirthNumberAsync(Actor actor) => (await ReadAsync(actor, "get_application_child", new { applicationId }))["birthNumber"]?.GetValue<string>();
        async Task<string?> RestAsync(Actor actor) => (await _world.SessionOf(actor).Client.GetFromJsonAsync<GetChildInfoResponse>($"/api/applications/{applicationId}/child"))!.BirthNumber;
        var asked = await BirthNumberAsync(Actor.OrganizerA);

        await _world.WithDbAsync(async db =>
        {
            var camp = await db.Camps.SingleAsync(c => c.Id == campId);
            camp.FieldSettings = new Dictionary<string, string> { [ApplicationFieldCatalog.ChildBirthNumber] = nameof(ApplicationFieldMode.Hidden) };
            camp.RequireBirthNumber = false;
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.That(asked, Is.EqualTo(McpReadWorld.BirthNumber), "while the event asks for it");
        Assert.That(await RestAsync(Actor.OrganizerA), Is.Null, "the rule of the REST API: the organizer does not see the number he does not ask for");
        Assert.That(await BirthNumberAsync(Actor.OrganizerA), Is.Null, "and so does his assistant");
        Assert.That(await BirthNumberAsync(Actor.ParentA), Is.EqualTo(await RestAsync(Actor.ParentA)), "the parent sees his own");
    }

    [Test]
    public async Task ADocument_IsStillApprovedByAPersonOnly_ThoughTheAssistantCanReadIt()
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "review_application_document",
            new { applicationId = _world.MarkedApplicationId, documentId = _world.MarkedDocumentId, status = "Approved" });

        Assert.That((McpReadWorld.IsError(reply), McpReadWorld.TextOf(reply)), Is.EqualTo((true, OrganizerWriteTools.ApprovalAlwaysByPersonText)));
        Assert.That(await _world.WithDbAsync(db => db.ApplicationDocuments.Where(d => d.Id == _world.MarkedDocumentId).Select(d => d.Status).SingleAsync()), Is.EqualTo(ApplicationDocumentStatus.PendingReview));
    }

    [Test]
    public async Task ARequestForACorrectionOfTheBirthNumber_IsApprovedByTheAssistant_OnlyWhileItSeesIt()
    {
        var applicationId = await _world.AddApplicationOfParentAAsync(ApplicationStatus.Approved);
        var created = await _world.SessionOf(Actor.ParentA).Client.PostAsJsonAsync($"/api/applications/{applicationId}/change-requests", new CreateChangeRequestRequest { BirthNumber = McpReadWorld.BirthNumber });
        await CampFlow.EnsureAsync(created, HttpStatusCode.Created, "a request for a correction");
        var requestId = (await created.Content.ReadFromJsonAsync<ChangeRequestResponse>())!.Id;
        var approve = new { applicationId, requestId, decision = "Approve" };

        await SetAsync(false);
        var blind = await _world.CallAsync(Actor.OrganizerA, "review_change_request", approve);
        await SetAsync(true);
        var seeing = await _world.CallAsync(Actor.OrganizerA, "review_change_request", approve);

        Assert.That(McpReadWorld.IsError(blind), Is.True, "it would approve what it cannot see");
        Assert.That(McpReadWorld.TextOf(blind), Does.Contain("asistent nevidí"));
        Assert.That(McpReadWorld.IsError(seeing), Is.False, seeing.Body);
        Assert.That(await _world.WithDbAsync(db => db.ChildInfos.Where(c => c.ApplicationId == applicationId).Select(c => c.BirthNumber).SingleAsync()), Is.EqualTo(McpReadWorld.BirthNumber));
    }
}
