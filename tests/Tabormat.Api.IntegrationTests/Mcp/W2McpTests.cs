using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The tools of the changes after sending, the transport and the handover (D-147), at their points that matter: the words of a parent that only the organizer and the parent read back, the consent to
/// independent departure that no tool gives or moves, the birth number and the insurer that an assistant never sees and never approves, and the text of an option of transport that the AI of the organizer only
/// proposes. The matrices (<see cref="McpReadToolMatrixTests"/>, <see cref="McpWriteToolMatrixTests"/>) and the sweep (<see cref="McpTextChannelSweepTests"/>) pin the roles, the strangers, the audit and the channels.
/// </summary>
[TestFixture]
public class W2McpTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "1000",
        ["Mcp:WritePermitLimit"] = "1000",
        ["Mcp:EmailEffectsPerUserPerHour"] = "1000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private HttpClient ParentClient => _world.SessionOf(Actor.ParentA).Client;

    private HttpClient OrganizerClient => _world.SessionOf(Actor.OrganizerA).Client;

    private string ParentEmail => _world.SessionOf(Actor.ParentA).Email;

    private async Task<Guid> FreshApplicationAsync() => await new AuthzContext(_world.Scenario).IdAsync("application!");

    private async Task<JsonNode> OkAsync(Actor actor, string tool, object arguments)
    {
        var reply = await _world.CallAsync(actor, tool, arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} as {actor}: {McpReadWorld.TextOf(reply)}");
        return McpReadWorld.StructuredOf(reply)!;
    }

    private async Task<string> RefusedAsync(Actor actor, string tool, object arguments)
    {
        var reply = await _world.CallAsync(actor, tool, arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.True, $"{tool} as {actor} should be refused: {reply.Body}");
        return McpReadWorld.TextOf(reply);
    }

    private async Task<ApplicationLogisticsResponse> LogisticsAsync(Guid applicationId, HttpClient? client = null) =>
        (await (client ?? OrganizerClient).GetFromJsonAsync<ApplicationLogisticsResponse>($"/api/applications/{applicationId}/logistics"))!;

    private IEnumerable<EmailMessage> MailsTo(string address, string templateCode) => _world.Host.Factory.EmailQueue.EmailsTo(address).Where(m => m.TemplateCode == templateCode);

    // ===== the words of the parent =====

    [Test]
    public async Task TheParentsNoteAndAdults_AreSavedByTheTool_AndReadBackWithoutTheNoteAndWithThePhoneOnlyInFullDetail()
    {
        var applicationId = await FreshApplicationAsync();
        var note = "POZNAMKA-" + Guid.NewGuid().ToString("N")[..8];

        var saved = await OkAsync(Actor.ParentA, "update_application_handover", new
        {
            applicationId, note, authorizedPersons = new[] { new { name = "Jana Nováková", relationship = "babička", phone = "777123456" } },
        });

        Assert.Multiple(async () =>
        {
            Assert.That(saved["hasNote"]!.GetValue<bool>(), Is.True);
            Assert.That(saved.ToJsonString(), Does.Not.Contain(note), "the note is never given back, only that there is one");
            Assert.That(saved["authorizedPersons"]![0]!["name"]!.GetValue<string>(), Is.EqualTo("Jana Nováková"));
            Assert.That(saved["authorizedPersons"]![0]!["phone"], Is.Null, "the answer of a write is concise: no phone");
            Assert.That((await LogisticsAsync(applicationId)).Note, Is.EqualTo(note), "the organizer reads it in the application");
        });

        foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA })
        {
            var concise = await OkAsync(actor, "get_application_logistics", new { applicationId });
            var full = await OkAsync(actor, "get_application_logistics", new { applicationId, detail = "full" });
            Assert.Multiple(() =>
            {
                Assert.That(concise.ToJsonString(), Does.Not.Contain("777123456"), $"{actor}: a phone is only given with detail=full");
                Assert.That(concise.ToJsonString(), Does.Not.Contain(note), actor.ToString());
                Assert.That(full["authorizedPersons"]![0]!["phone"]!.GetValue<string>(), Is.EqualTo("777123456"), actor.ToString());
                Assert.That(full.ToJsonString(), Does.Not.Contain(note), $"{actor}: not even in full detail");
            });
        }
    }

    [Test]
    public async Task TheAdultsAreAParentsListThatTheNextCallReplaces_AndAnUpdateOfOtherWordsKeepsThem()
    {
        var applicationId = await FreshApplicationAsync();
        await OkAsync(Actor.ParentA, "update_application_handover", new { applicationId, authorizedPersons = new[] { new { name = "Jana Nováková", relationship = "babička", phone = "777123456" } } });

        await OkAsync(Actor.ParentA, "update_application_handover", new { applicationId, note = "Jen poznámka" });
        Assert.That((await LogisticsAsync(applicationId)).AuthorizedPersons.Select(p => p.Name), Is.EqualTo(new[] { "Jana Nováková" }), "a call that does not mention the adults keeps them");

        await OkAsync(Actor.ParentA, "update_application_handover", new { applicationId, authorizedPersons = new[] { new { name = "Karel Novák", relationship = "strýc", phone = "777000111" } } });
        var replaced = await LogisticsAsync(applicationId);
        Assert.Multiple(() =>
        {
            Assert.That(replaced.AuthorizedPersons.Select(p => p.Name), Is.EqualTo(new[] { "Karel Novák" }), "a list replaces the old one");
            Assert.That(replaced.Note, Is.EqualTo("Jen poznámka"));
        });

        await OkAsync(Actor.ParentA, "update_application_handover", new { applicationId, authorizedPersons = Array.Empty<object>() });
        Assert.That((await LogisticsAsync(applicationId)).AuthorizedPersons, Is.Empty, "an empty list clears them");
    }

    [Test]
    public async Task ABadPhoneOfAnAdult_IsRefusedByTheService_AndNothingIsSaved()
    {
        var applicationId = await FreshApplicationAsync();

        var text = await RefusedAsync(Actor.ParentA, "update_application_handover", new { applicationId, authorizedPersons = new[] { new { name = "Jana Nováková", relationship = "babička", phone = "ne-telefon" } } });

        Assert.Multiple(async () =>
        {
            Assert.That(text, Is.Not.Empty);
            Assert.That((await LogisticsAsync(applicationId)).AuthorizedPersons, Is.Empty);
        });
    }

    [Test]
    public async Task AParentWhoOwnsNothingOfIt_AndAnOrganizerOfAnotherTenant_GetNotFound_AndTheAdultsAreNotRead()
    {
        var applicationId = await FreshApplicationAsync();
        await OkAsync(Actor.ParentA, "update_application_handover", new { applicationId, authorizedPersons = new[] { new { name = "Jana Nováková", relationship = "babička", phone = "777123456" } } });

        foreach (var actor in new[] { Actor.ParentB, Actor.OrganizerB })
        {
            Assert.That(await RefusedAsync(actor, "get_application_logistics", new { applicationId, detail = "full" }), Is.EqualTo(McpToolResult.NotFoundText), actor.ToString());
        }

        Assert.That(await RefusedAsync(Actor.ParentB, "update_application_handover", new { applicationId, note = "cizí" }), Is.EqualTo(McpToolResult.NotFoundText));
        Assert.That((await LogisticsAsync(applicationId)).Note, Is.Null.Or.Empty, "the call of the stranger changed nothing");
    }

    [Test]
    public async Task AfterTheDeadlineOfTheEvent_TheParentsTools_AreRefused_WithTheReason_AndTheEditStateSaysClosed()
    {
        var campId = await new AuthzContext(_world.Scenario).IdAsync("camp!");
        var applicationId = await _world.Scenario.Factory.SeedApprovedApplicationAsync(campId, _world.Scenario.ParentA);
        await _world.WithDbAsync(async db =>
        {
            await db.Camps.Where(c => c.Id == campId).ExecuteUpdateAsync(set => set.SetProperty(c => c.ParentEditDeadline, DateTime.UtcNow.AddDays(-1)));
            return 0;
        });

        var state = await OkAsync(Actor.ParentA, "get_application_edit_state", new { applicationId });
        var text = await RefusedAsync(Actor.ParentA, "update_application_handover", new { applicationId, note = "pozdě" });

        Assert.Multiple(async () =>
        {
            Assert.That(state["mode"]!.GetValue<string>(), Is.EqualTo("Closed"));
            Assert.That(state["closedReason"]!.GetValue<string>(), Is.Not.Empty);
            Assert.That(text, Is.Not.Empty);
            Assert.That((await LogisticsAsync(applicationId)).Note, Is.Null.Or.Empty, "nothing was saved after the deadline");
        });
    }

    // C1 (review of W2): the row was written when the question was harmless and the organizer marked it sensitive afterwards. The history an assistant reads is decided when it reads:
    // an answer the question holds back (hidden: true) is not given back through the history either.
    [Test]
    public async Task AnAnswerThatTheOrganizerMarkedSensitiveAfterTheParentChangedIt_NeverComesBackThroughTheHistory()
    {
        var campId = await new AuthzContext(_world.Scenario).IdAsync("camp!");
        var applicationId = await _world.Scenario.Factory.SeedApprovedApplicationAsync(campId, _world.Scenario.ParentA);
        var label = "Alergie " + Guid.NewGuid().ToString("N")[..6];
        var created = await OrganizerClient.PostAsJsonAsync($"/api/camps/{campId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = label, EditableAfterSubmit = true, IsSensitive = false });
        await CampFlow.EnsureAsync(created, HttpStatusCode.Created, "create the question");
        var fieldId = (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
        foreach (var answer in new[] { "ODPOVED-PRED-" + fieldId.ToString("N")[..8], "ODPOVED-PO-" + fieldId.ToString("N")[..8] })
        {
            // The clock of the host stands still: with one and the same moment the two rows would be ordered by their ids, and "the newest" below would be a coin toss.
            _world.Host.Time.Advance(TimeSpan.FromMilliseconds(1));
            await CampFlow.EnsureAsync(await ParentClient.PutAsJsonAsync($"/api/applications/{applicationId}/custom-fields", new UpdateCustomFieldValuesRequest
            {
                Values = [new CustomFieldValueItemRequest { CustomFieldId = fieldId, Value = answer }],
            }), HttpStatusCode.OK, "the parent changes the answer");
        }

        var before = await OkAsync(Actor.OrganizerA, "get_application_change_log", new { applicationId });
        Assert.That(before.ToJsonString(), Does.Contain("ODPOVED-PO-"), "control: while the question is harmless the history gives the values");

        await CampFlow.EnsureAsync(await OrganizerClient.PutAsJsonAsync($"/api/camps/{campId}/custom-fields/{fieldId}",
            new UpdateCustomFieldRequest { Label = label, IsSensitive = true, EditableAfterSubmit = true }), HttpStatusCode.OK, "mark the question sensitive");

        var after = await OkAsync(Actor.OrganizerA, "get_application_change_log", new { applicationId });
        var parentSees = await OkAsync(Actor.ParentA, "get_application_change_log", new { applicationId });
        Assert.Multiple(() =>
        {
            Assert.That(after.ToJsonString(), Does.Not.Contain("ODPOVED-PRED-").And.Not.Contain("ODPOVED-PO-"));
            var row = after["items"]!.AsArray().First(i => i!["fieldLabel"]!.GetValue<string>() == label)!;
            Assert.That(row["valuesHidden"]!.GetValue<bool>(), Is.True, "the history still says that the answer changed");
            Assert.That(parentSees.ToJsonString(), Does.Not.Contain("ODPOVED-PRED-").And.Not.Contain("ODPOVED-PO-"), "the assistant of the parent gets nothing more than the one of the organizer");
        });
        var inTheApp = await OrganizerClient.GetFromJsonAsync<List<ApplicationChangeLogItemResponse>>($"/api/applications/{applicationId}/change-log");
        Assert.That(inTheApp!.First(i => i.FieldLabel == label).NewValue, Does.StartWith("ODPOVED-PO-"), "the history in the application shows the organizer what it always did");
    }

    // ===== the consent to independent departure =====

    [Test]
    public async Task AConsentGivenInTheApp_SurvivesEveryUpdateOfAToolOfTheParentAndOfTheOrganizer_WithItsVersionAndTime()
    {
        var applicationId = _world.MarkedApplicationId;
        var current = await LogisticsAsync(applicationId);
        var consent = await ParentClient.PutAsJsonAsync($"/api/applications/{applicationId}/logistics", new UpdateApplicationLogisticsRequest
        {
            OutboundOptionId = current.OutboundOptionId, ReturnOwnTransport = current.ReturnOwnTransport, Note = current.Note, AuthorizedPersons = current.AuthorizedPersons,
            SelfDepartureConsent = true, SelfDepartureConsentVersion = current.SelfDepartureCurrentVersion,
        });
        await CampFlow.EnsureAsync(consent, HttpStatusCode.OK, "the consent of the parent in the application");
        var given = await LogisticsAsync(applicationId);

        await OkAsync(Actor.ParentA, "update_application_logistics", new { applicationId, returnOwnTransport = false });
        await OkAsync(Actor.ParentA, "update_application_handover", new { applicationId, note = "jiná poznámka" });
        await OkAsync(Actor.OrganizerA, "update_application_logistics", new { applicationId, returnOwnTransport = true });
        var after = await LogisticsAsync(applicationId);

        Assert.Multiple(() =>
        {
            Assert.That(given.SelfDepartureConsent, Is.True);
            Assert.That(after.SelfDepartureConsent, Is.True, "no update of a tool withdrew it");
            Assert.That(after.SelfDepartureConsentVersion, Is.EqualTo(given.SelfDepartureConsentVersion), "and none moved it to another text");
            Assert.That(after.SelfDepartureConsentAt, Is.EqualTo(given.SelfDepartureConsentAt), "the moment the parent agreed is the moment he agreed");
            Assert.That(after.ReturnOwnTransport, Is.True, "the organizer's change of the transport was made");
        });

        var seen = await OkAsync(Actor.OrganizerA, "get_application_logistics", new { applicationId });
        Assert.That(seen["selfDepartureConsent"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task NoToolOfAParent_CanGiveTheConsent_BecauseNoneTakesIt()
    {
        var applicationId = await FreshApplicationAsync();

        var reply = await _world.CallAsync(Actor.ParentA, "update_application_handover", new { applicationId, note = "n", selfDepartureConsent = true });

        Assert.That((await LogisticsAsync(applicationId)).SelfDepartureConsent, Is.False, "an argument the tool does not know gives no consent, whatever the call does with it");
        Assert.That(reply.Body, Is.Not.Empty);
    }

    // ===== the requests for a correction and the masked values =====

    [Test]
    public async Task RequestNotesAndDecisionNotes_NeverAppearInMcpResponses()
    {
        var applicationId = await FreshApplicationAsync();
        var marker = Guid.NewGuid().ToString("N");
        var note = "NOTE-" + marker;
        var decisionNote = "DECISION-" + marker;

        var created = await _world.CallAsync(Actor.ParentA, "request_application_correction", new { applicationId, firstName = "Opravená", note });
        Assert.That(McpReadWorld.IsError(created), Is.False);
        var requestId = McpReadWorld.StructuredOf(created)!["id"]!.GetValue<Guid>();
        Assert.That(created.Body, Does.Not.Contain(note), "the create response hides the parent's note");

        var pending = await _world.CallAsync(Actor.OrganizerA, "list_camp_change_requests", new { });
        Assert.That(McpReadWorld.IsError(pending), Is.False);
        Assert.That(McpReadWorld.StructuredOf(pending)!["items"]!.AsArray().Any(i => i!["id"]!.GetValue<Guid>() == requestId), Is.True);
        Assert.That(pending.Body, Does.Not.Contain(note), "the pending list hides the parent's note");

        await CampFlow.EnsureAsync(await OrganizerClient.PostAsJsonAsync($"/api/changerequests/{requestId}/reject", new RejectChangeRequestRequest { Note = decisionNote }),
            HttpStatusCode.OK, "reject with a decision note");
        var inTheApp = (await OrganizerClient.GetFromJsonAsync<List<ChangeRequestResponse>>($"/api/applications/{applicationId}/change-requests"))!.Single(r => r.Id == requestId);
        Assert.Multiple(() =>
        {
            Assert.That(inTheApp.Note, Is.EqualTo(note));
            Assert.That(inTheApp.DecisionNote, Is.EqualTo(decisionNote));
        });

        foreach (var (actor, tool, arguments) in new (Actor, string, object)[]
        {
            (Actor.ParentA, "list_change_requests", new { applicationId }),
            (Actor.OrganizerA, "list_change_requests", new { applicationId }),
            (Actor.OrganizerA, "list_camp_change_requests", new { campId = _world.CampId }),
        })
        {
            var reply = await _world.CallAsync(actor, tool, arguments);
            Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} as {actor}");
            var item = McpReadWorld.StructuredOf(reply)!["items"]!.AsArray().Single(i => i!["id"]!.GetValue<Guid>() == requestId)!;
            Assert.Multiple(() =>
            {
                Assert.That(reply.Body, Does.Not.Contain(note).And.Not.Contain(decisionNote), $"{actor} {tool}");
                Assert.That(item.AsObject().ContainsKey("untrustedNote"), Is.False);
                Assert.That(item.AsObject().ContainsKey("untrustedDecisionNote"), Is.False);
            });
        }

        // The history rows of a request name the fields and the status only; neither note may reach an assistant through the change log.
        foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA })
        {
            var log = await _world.CallAsync(actor, "get_application_change_log", new { applicationId });
            Assert.That(McpReadWorld.IsError(log), Is.False, $"get_application_change_log as {actor}");
            Assert.That(log.Body, Does.Not.Contain(note).And.Not.Contain(decisionNote), $"the change log of {actor} hides both notes");
        }

        var another = await OkAsync(Actor.ParentA, "request_application_correction", new { applicationId, firstName = "Opravená", note });
        var reviewed = await _world.CallAsync(Actor.OrganizerA, "review_change_request", new { applicationId, requestId = another["id"]!.GetValue<Guid>(), decision = "Approve" });
        Assert.That(McpReadWorld.IsError(reviewed), Is.False);
        Assert.That(reviewed.Body, Does.Not.Contain(note), "the review response hides the parent's note");
    }

    [Test]
    public async Task ARequestThatAsksForTheBirthNumberAndTheInsurer_IsSeenMasked_ByTheOrganizerAndTheParent()
    {
        var applicationId = _world.MarkedApplicationId;

        foreach (var (actor, tool, arguments) in new (Actor, string, object)[]
        {
            (Actor.OrganizerA, "list_change_requests", new { applicationId }),
            (Actor.ParentA, "list_change_requests", new { applicationId }),
            (Actor.OrganizerA, "list_camp_change_requests", new { campId = _world.CampId }),
            (Actor.OrganizerA, "list_camp_change_requests", new { }),
        })
        {
            var reply = await _world.CallAsync(actor, tool, arguments);
            var node = McpReadWorld.StructuredOf(reply)!;
            var mine = node["items"]!.AsArray().Single(i => i!["id"]!.GetValue<Guid>() == _world.ChangeRequestId)!;
            var fields = mine["fields"]!.AsArray().ToDictionary(f => f!["key"]!.GetValue<string>());

            Assert.Multiple(() =>
            {
                Assert.That(mine["hasMaskedFields"]!.GetValue<bool>(), Is.True, $"{actor} {tool}");
                Assert.That(fields["firstName"]!["masked"]!.GetValue<bool>(), Is.False);
                Assert.That(fields["firstName"]!["untrustedRequestedValue"]!.GetValue<string>(), Is.EqualTo(McpReadWorld.RequestedFirstName));
                foreach (var key in new[] { "birthNumber", "healthInsurance" })
                {
                    Assert.That(fields[key]!["masked"]!.GetValue<bool>(), Is.True, $"{actor} {tool} {key}");
                    Assert.That(fields[key]!["untrustedCurrentValue"], Is.Null, $"{actor} {tool} {key}");
                    Assert.That(fields[key]!["untrustedRequestedValue"], Is.Null, $"{actor} {tool} {key}");
                }

                McpReadToolMatrixTests.AssertNothingSensitive(tool, actor, McpReadWorld.Searchable(reply));
            });
        }
    }

    [Test]
    public async Task ARequestThatHoldsAMaskedField_IsNotApprovedThroughMcp_ButAnOrdinaryOneIs_AndTheParentIsMailedWithoutTheValues()
    {
        var withMasked = _world.ChangeRequestId;
        var refusedText = await RefusedAsync(Actor.OrganizerA, "review_change_request", new { applicationId = _world.MarkedApplicationId, requestId = withMasked, decision = "Approve" });
        var child = await _world.WithDbAsync(db => db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == _world.MarkedApplicationId));
        var stillPending = await _world.WithDbAsync(db => db.ApplicationChangeRequests.AsNoTracking().SingleAsync(r => r.Id == withMasked));

        Assert.Multiple(() =>
        {
            Assert.That(refusedText, Does.Contain("v aplikaci"), "the sentence sends the organizer to the application");
            Assert.That(stillPending.Status, Is.EqualTo(ChangeRequestStatus.Pending));
            Assert.That(child.FirstName, Is.EqualTo(McpReadWorld.MarkedChildFirstName), "nothing was written into the application");
        });

        var applicationId = await FreshApplicationAsync();
        var created = await OkAsync(Actor.ParentA, "request_application_correction", new { applicationId, firstName = "Opravená", note = "překlep v přihlášce" });
        var requestId = created["id"]!.GetValue<Guid>();
        var before = _world.Host.Factory.EmailQueue.Emails.Count;

        var approved = await OkAsync(Actor.OrganizerA, "review_change_request", new { applicationId, requestId, decision = "Approve" });

        var mails = MailsTo(ParentEmail, "application_change_request_approved").ToList();
        Assert.Multiple(async () =>
        {
            Assert.That(created["status"]!.GetValue<string>(), Is.EqualTo("Pending"));
            Assert.That(approved["status"]!.GetValue<string>(), Is.EqualTo("Approved"));
            Assert.That((await _world.WithDbAsync(db => db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == applicationId))).FirstName, Is.EqualTo("Opravená"), "approving writes the values into the application");
            Assert.That(mails, Is.Not.Empty, "the parent is mailed");
            Assert.That(_world.Host.Factory.EmailQueue.Emails.Count, Is.GreaterThan(before));
            Assert.That(mails.Select(m => m.Body), Has.Some.Contain("Opraveno: jméno"), "the e-mail names the fields that were corrected (D-144); the child is named as the application now has it");
            Assert.That(mails.Select(m => m.Body), Has.None.Contain("překlep v přihlášce"), "the note of the parent is the parent's words for the organizer, never in a mail to the family");
        });
    }

    [Test]
    public async Task ARequestWithAMaskedFieldIsRejectedThroughMcp_WithAFixedSentence_AndNothingChanges()
    {
        var applicationId = await FreshApplicationAsync();
        var created = await ParentClient.PostAsJsonAsync($"/api/applications/{applicationId}/change-requests", new CreateChangeRequestRequest { HealthInsuranceCompanyOther = "Jiná pojišťovna " + Guid.NewGuid().ToString("N")[..6] });
        await CampFlow.EnsureAsync(created, HttpStatusCode.Created, "a request for another insurer");
        var requestId = (await created.Content.ReadFromJsonAsync<ChangeRequestResponse>())!.Id;

        var rejected = await OkAsync(Actor.OrganizerA, "review_change_request", new { applicationId, requestId, decision = "Reject" });

        var mails = MailsTo(ParentEmail, "application_change_request_rejected").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(rejected["status"]!.GetValue<string>(), Is.EqualTo("Rejected"));
            Assert.That(rejected["untrustedDecisionNote"], Is.Null, "a rejection through the tool carries no reason: the reason is a free text for the family");
            Assert.That(mails, Is.Not.Empty);
            Assert.That(mails.Select(m => m.Body), Has.None.Contain("Jiná pojišťovna"));
        });
    }

    [Test]
    public async Task TheDateOfBirthOfACzechChild_CannotBeCorrectedThroughMcp_BecauseItFollowsFromTheBirthNumber()
    {
        var text = await RefusedAsync(Actor.ParentA, "request_application_correction", new { applicationId = _world.MarkedApplicationId, dateOfBirth = "2012-01-01" });

        Assert.That(text, Is.Not.Empty);
    }

    // ===== what the log and the answers never hold =====

    [Test]
    public async Task WhatTheToolsRead_NeverHoldsTheNoteTheReasonOrAnAskedForValue_AndNeitherDoesTheLog()
    {
        var applicationId = _world.MarkedApplicationId;
        var answers = new List<string>();
        foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA })
        {
            foreach (var detail in new[] { "concise", "full" })
            {
                answers.Add((await _world.CallAsync(actor, "get_application_logistics", new { applicationId, detail })).Body);
                answers.Add((await _world.CallAsync(actor, "get_application_change_log", new { applicationId })).Body);
                answers.Add((await _world.CallAsync(actor, "get_application_edit_state", new { applicationId })).Body);
                answers.Add((await _world.CallAsync(actor, "list_change_requests", new { applicationId })).Body);
            }
        }

        answers.Add((await _world.CallAsync(Actor.OrganizerA, "get_transport_overview", new { campId = _world.CampId })).Body);
        answers.Add((await _world.CallAsync(Actor.OrganizerA, "list_camp_transport_options", new { campId = _world.CampId })).Body);

        var text = string.Join("\n", answers);
        var logged = string.Join("\n", _world.Sink.Texts());
        Assert.Multiple(() =>
        {
            foreach (var marker in McpReadWorld.ForbiddenMarkers)
            {
                Assert.That(text, Does.Not.Contain(marker), "an answer holds a value an AI client must never get");
                Assert.That(logged, Does.Not.Contain(marker), "the log holds a value that must never be logged");
            }

            Assert.That(logged, Does.Not.Contain(McpReadWorld.AuthorizedPersonPhone), "the phone of an adult who is not a user is not in the log");
            Assert.That(text, Does.Not.Contain(McpReadWorld.AuthorizedPersonPhone).Or.Contain("authorizedPersons"), "the phone is only given by the logistics tool in full detail");
        });
    }

    [Test]
    public async Task TheOverview_HasTheNamesAndTheAgesOfTheChildren_ButNoPhoneNoNoteAndNoAdults()
    {
        var overview = await OkAsync(Actor.OrganizerA, "get_transport_overview", new { campId = _world.CampId });
        var text = overview.ToJsonString();

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain(McpReadWorld.MarkedChildLastName));
            Assert.That(text, Does.Contain(McpReadWorld.TransportOptionName));
            Assert.That(text, Does.Not.Contain(McpReadWorld.AuthorizedPersonName));
            Assert.That(text, Does.Not.Contain(McpReadWorld.AuthorizedPersonPhone));
            Assert.That(text, Does.Not.Contain(McpReadWorld.LogisticsNoteMarker));
        });
    }

    // ===== the early pickup =====

    [Test]
    public async Task AnEarlyPickup_ConfirmedThroughMcp_MailsTheParentTheDayAndTheHour_NeverTheReason()
    {
        var applicationId = _world.MarkedApplicationId;
        var before = await OkAsync(Actor.OrganizerA, "get_application_logistics", new { applicationId });

        var confirmed = await OkAsync(Actor.OrganizerA, "confirm_early_pickup", new { applicationId });
        var seenByTheParent = await OkAsync(Actor.ParentA, "get_application_logistics", new { applicationId });

        var mails = MailsTo(ParentEmail, "early_pickup_confirmed").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(before["earlyPickup"]!["status"]!.GetValue<string>(), Is.EqualTo("Requested"));
            Assert.That(before["earlyPickup"]!["hasReason"]!.GetValue<bool>(), Is.True);
            Assert.That(confirmed["earlyPickup"]!["status"]!.GetValue<string>(), Is.EqualTo("Confirmed"));
            Assert.That(seenByTheParent["earlyPickup"]!["status"]!.GetValue<string>(), Is.EqualTo("Confirmed"));
            Assert.That(mails, Is.Not.Empty, "the parent is mailed");
            Assert.That(mails.Select(m => m.Body), Has.None.Contain(McpReadWorld.PickupReasonMarker), "the e-mail never carries the reason");
            Assert.That(confirmed.ToJsonString(), Does.Not.Contain(McpReadWorld.PickupReasonMarker));
        });

        var again = await RefusedAsync(Actor.OrganizerA, "confirm_early_pickup", new { applicationId });
        Assert.That(again, Is.Not.Empty, "a confirmed pickup is not confirmed twice");
    }

    // ===== the options of transport: the AI of the organizer only proposes =====

    [Test]
    public async Task TheTextOfAnOptionOfTransport_ReachesTheParentOnlyAfterTheClickOfAPerson()
    {
        var name = "Autobus " + Guid.NewGuid().ToString("N")[..8];
        var before = await _world.WithDbAsync(db => db.CampTransportOptions.AsNoTracking().CountAsync(o => o.CampId == _world.CampId));
        var mailsBefore = _world.Host.Factory.EmailQueue.Emails.Count;

        var proposed = await OkAsync(Actor.OrganizerA, "propose_transport_option", new { campId = _world.CampId, direction = "Return", name, place = "Autobusové nádraží", time = "16:30" });
        var proposalId = proposed["proposalId"]!.GetValue<Guid>();

        var seenByTheParent = await OkAsync(Actor.ParentA, "list_camp_transport_options", new { campId = _world.CampId });
        Assert.Multiple(async () =>
        {
            Assert.That(await _world.WithDbAsync(db => db.CampTransportOptions.AsNoTracking().CountAsync(o => o.CampId == _world.CampId)), Is.EqualTo(before), "the proposal made no option");
            Assert.That(seenByTheParent.ToJsonString(), Does.Not.Contain(name), "no parent reads the proposed text");
            Assert.That(_world.Host.Factory.EmailQueue.EmailsTo(ParentEmail).Where(m => m.Body.Contains(name, StringComparison.Ordinal)), Is.Empty);
            Assert.That(_world.Host.Factory.EmailQueue.Emails.Count, Is.EqualTo(mailsBefore), "the proposal mailed nobody");
        });

        var shown = (await OrganizerClient.GetFromJsonAsync<McpProposalResponse>($"/api/mcp/proposals/{proposalId}"))!;
        var applied = await OrganizerClient.PostAsJsonAsync($"/api/mcp/proposals/{proposalId}/apply", new ApplyMcpProposalRequest());
        await CampFlow.EnsureAsync(applied, HttpStatusCode.OK, "the click Použít of the organizer");

        var afterTheClick = await OkAsync(Actor.ParentA, "list_camp_transport_options", new { campId = _world.CampId });
        Assert.Multiple(() =>
        {
            Assert.That(shown.Kind, Is.EqualTo("transport_option_create"));
            Assert.That(shown.Changes.Select(c => c.Field), Is.SupersetOf(new[] { "direction", "name", "place", "time" }));
            Assert.That(afterTheClick.ToJsonString(), Does.Contain(name), "after the click the parents read it");
        });
    }

    [Test]
    public async Task AChangeOfAnOptionThatSomeoneChose_IsOnlyProposed_AndTheClickChangesIt()
    {
        var optionId = _world.TransportOptionId;
        var name = "Změněný autobus " + Guid.NewGuid().ToString("N")[..6];

        var proposed = await OkAsync(Actor.OrganizerA, "propose_transport_option", new { campId = _world.CampId, optionId, name });
        var untouched = await _world.WithDbAsync(db => db.CampTransportOptions.AsNoTracking().SingleAsync(o => o.Id == optionId));

        var proposalId = proposed["proposalId"]!.GetValue<Guid>();
        var shown = (await OrganizerClient.GetFromJsonAsync<McpProposalResponse>($"/api/mcp/proposals/{proposalId}"))!;
        var applied = await OrganizerClient.PostAsJsonAsync($"/api/mcp/proposals/{proposalId}/apply", new ApplyMcpProposalRequest());
        await CampFlow.EnsureAsync(applied, HttpStatusCode.OK, "the click Použít of the organizer");
        var changed = await _world.WithDbAsync(db => db.CampTransportOptions.AsNoTracking().SingleAsync(o => o.Id == optionId));

        Assert.Multiple(() =>
        {
            Assert.That(untouched.Name, Is.EqualTo(McpReadWorld.TransportOptionName), "the proposal changed nothing");
            Assert.That(shown.Kind, Is.EqualTo("transport_option_update"));
            Assert.That(shown.Changes.Select(c => c.Field), Does.Contain("name").And.Not.Contain("direction"), "a change of an option never moves its direction");
            Assert.That(changed.Name, Is.EqualTo(name));
            Assert.That(changed.Direction, Is.EqualTo(untouched.Direction), "what the proposal did not set is as it was");
            Assert.That(changed.Place, Is.EqualTo(untouched.Place));
            Assert.That(changed.Time, Is.EqualTo(untouched.Time));
        });

        await _world.WithDbAsync(async db =>
        {
            await db.CampTransportOptions.Where(o => o.Id == optionId).ExecuteUpdateAsync(set => set.SetProperty(o => o.Name, McpReadWorld.TransportOptionName));
            return 0;
        });
    }

    [Test]
    public async Task AnOptionThatAnApplicationChose_IsNotDeletedThroughMcp_AndAFreeOneIs()
    {
        var chosen = await RefusedAsync(Actor.OrganizerA, "delete_camp_transport_option", new { campId = _world.CampId, optionId = _world.TransportOptionId });
        var free = await FreeOptionAsync();

        var deleted = await OkAsync(Actor.OrganizerA, "delete_camp_transport_option", new { campId = _world.CampId, optionId = free });

        Assert.Multiple(async () =>
        {
            Assert.That(chosen, Is.Not.Empty);
            Assert.That(await _world.WithDbAsync(db => db.CampTransportOptions.AsNoTracking().AnyAsync(o => o.Id == _world.TransportOptionId)), Is.True, "the choice of a parent is not taken away silently");
            Assert.That(deleted["message"]!.GetValue<string>(), Is.Not.Empty);
            Assert.That(await _world.WithDbAsync(db => db.CampTransportOptions.AsNoTracking().AnyAsync(o => o.Id == free)), Is.False);
        });

        async Task<Guid> FreeOptionAsync()
        {
            var created = await OrganizerClient.PostAsJsonAsync($"/api/camps/{_world.CampId}/transport-options",
                new CreateTransportOptionRequest { Direction = TransportDirection.Return, Name = "Volný autobus", Time = new TimeOnly(15, 0) });
            await CampFlow.EnsureAsync(created, HttpStatusCode.Created, "a free option");
            return (await created.Content.ReadFromJsonAsync<TransportOptionResponse>())!.Id;
        }
    }

    // ===== the organizer chooses the transport for the family =====

    [Test]
    public async Task TheOrganizerChoosesAnOptionForAnApplication_AndTheParentReadsTheChoice_ButNeverWritesTheNoteOrTheAdults()
    {
        var applicationId = await FreshApplicationAsync();

        var set = await OkAsync(Actor.OrganizerA, "update_application_logistics", new { applicationId, outboundOptionId = _world.TransportOptionId, returnOwnTransport = true });
        var seen = await OkAsync(Actor.ParentA, "get_application_logistics", new { applicationId });
        var handover = await _world.CallAsync(Actor.OrganizerA, "update_application_handover", new { applicationId, note = "od pořadatele" });

        Assert.Multiple(async () =>
        {
            Assert.That(set["outboundOptionId"]!.GetValue<Guid>(), Is.EqualTo(_world.TransportOptionId));
            Assert.That(seen["outboundOptionId"]!.GetValue<Guid>(), Is.EqualTo(_world.TransportOptionId));
            Assert.That(seen["returnOwnTransport"]!.GetValue<bool>(), Is.True);
            Assert.That(McpReadWorld.IsError(handover), Is.True, "the tool of the parent's words is not offered to an organizer");
            Assert.That((await LogisticsAsync(applicationId)).Note, Is.Null.Or.Empty);
        });
    }

    [Test]
    public async Task AnOptionOfAnotherEvent_IsRefused_AndTheChoiceStaysAsItWas()
    {
        var foreignOption = await new AuthzContext(_world.Scenario).IdAsync("transportOption!");
        var applicationId = await FreshApplicationAsync();

        var text = await RefusedAsync(Actor.OrganizerA, "update_application_logistics", new { applicationId, outboundOptionId = foreignOption });

        Assert.Multiple(async () =>
        {
            Assert.That(text, Is.Not.Empty);
            Assert.That((await LogisticsAsync(applicationId)).OutboundOptionId, Is.Null);
        });
    }
}
