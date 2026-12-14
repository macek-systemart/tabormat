using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Api.Mcp.Proposals.Kinds;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The draft of a bulk e-mail of an AI assistant (D-126): <c>draft_bulk_email</c> saves it and <b>sends nothing</b>, the click "Použít" of the list of proposals refuses it, and the text reaches a parent
/// only when a person sends it from the form of the bulk e-mail (<c>ProposalId</c>), which closes the draft. Every test counts what was queued for the families: no sequence of these calls queues
/// anything but the send of a person.
/// </summary>
[TestFixture]
public class McpBulkEmailDraftTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "1000",
        ["Mcp:WritePermitLimit"] = "1000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private HttpClient Organizer => _world.SessionOf(Actor.OrganizerA).Client;

    /// <summary>The bulk e-mails the queue got (the recording queue of the test host replaces the outbox), once the background work is done.</summary>
    private async Task<IReadOnlyList<Tabormat.Application.Models.EmailMessage>> QueuedMailsAsync()
    {
        await Task.Delay(150);
        return [.. _world.Host.Factory.EmailQueue.Emails.ToArray().Where(m => m.TemplateCode == "bulk_email")];
    }

    private async Task<int> QueuedAsync() => (await QueuedMailsAsync()).Count;

    private Task<int> SendLogsAsync() => _world.WithDbAsync(db => db.EmailSendLogs.CountAsync());

    private Task<int> ProposalsAsync() => _world.WithDbAsync(db => db.McpProposals.CountAsync());

    private static string Marker() => "MARKER" + Guid.NewGuid().ToString("N")[..10];

    private async Task<Guid> DraftAsync(string? body = null, string? subject = null)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "draft_bulk_email", new
        {
            campId = _world.CampId,
            applicationIds = new[] { _world.MarkedApplicationId },
            subject = subject ?? $"Chybí doklady {Marker()}",
            body = body ?? "Dobrý den, {{guardianName}}, u přihlášky {{childName}} chybí: {{missingItems}}",
        });
        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        return McpReadWorld.StructuredOf(reply)!["proposalId"]!.GetValue<Guid>();
    }

    private async Task<McpProposalResponse> GetAsync(Guid id, HttpClient? client = null) =>
        (await (client ?? Organizer).GetFromJsonAsync<McpProposalResponse>($"/api/mcp/proposals/{id}"))!;

    private static MultipartFormDataContent Form(Guid campApplicationId, string subject, string body, Guid? proposalId)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(campApplicationId.ToString()), "ApplicationIds" },
            { new StringContent(subject), "Subject" },
            { new StringContent(body), "Body" },
        };
        if (proposalId is { } id)
        {
            form.Add(new StringContent(id.ToString()), "ProposalId");
        }

        return form;
    }

    private Task<HttpResponseMessage> SendAsync(HttpClient client, Guid campId, Guid applicationId, string subject, string body, Guid? proposalId)
    {
        var form = Form(applicationId, subject, body, proposalId);
        return client.PostAsync($"/api/camps/{campId}/participants/bulk-email", form);
    }

    [Test]
    public async Task ADraft_IsSavedAsAProposal_ItShowsTheRecipientsAndTheUnknownVariable_AndNothingIsQueued()
    {
        var queued = await QueuedAsync();
        var logs = await SendLogsAsync();

        var id = await DraftAsync(body: "Dobrý den, {{guardianName}}, chybí: {{missingItems}} {{nesmysl}}");

        var shown = await GetAsync(id);
        Assert.Multiple(async () =>
        {
            Assert.That(shown.Kind, Is.EqualTo(BulkEmailProposalKind.Code));
            Assert.That(shown.Status, Is.EqualTo(McpProposalStatus.Pending));
            Assert.That(shown.TargetType, Is.EqualTo("Camp"));
            Assert.That(shown.TargetId, Is.EqualTo(_world.CampId));
            Assert.That(shown.RecipientCount, Is.EqualTo(1), "one parent address for the one application");
            Assert.That(shown.Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "applicationIds", "subject", "body" }));
            Assert.That(shown.Changes.Single(c => c.Field == "applicationIds").Ids, Is.EqualTo(new[] { _world.MarkedApplicationId }), "the page opens the form with exactly these applications");
            Assert.That(shown.Changes.Select(c => c.Before), Is.All.Null, "a draft has no before");
            Assert.That(shown.Warnings.Where(w => w.Code == McpProposalService.UnknownVariable).Select(w => w.Field), Is.EqualTo(new[] { "body" }));
            Assert.That(shown.Warnings.Single(w => w.Code == McpProposalService.UnknownVariable).Message, Does.Contain("{{nesmysl}}"));
            Assert.That(await QueuedAsync(), Is.EqualTo(queued), "no e-mail was queued");
            Assert.That(await SendLogsAsync(), Is.EqualTo(logs), "nothing was logged as sent");
        });
    }

    [Test]
    public async Task TheClickUse_RefusesADraft_AndNothingIsQueued_AndTheDraftWaitsStill()
    {
        var id = await DraftAsync();
        var queued = await QueuedAsync();
        var logs = await SendLogsAsync();

        var response = await Organizer.PostAsJsonAsync($"/api/mcp/proposals/{id}/apply", new ApplyMcpProposalRequest { ConfirmChanged = true });

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "the generic click does not send a bulk e-mail");
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Upravit a odeslat"));
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Pending), "the click is refused before the draft is taken, so it waits");
            Assert.That(await QueuedAsync(), Is.EqualTo(queued));
            Assert.That(await SendLogsAsync(), Is.EqualTo(logs));
        });
    }

    [Test]
    public async Task TheSendOfAPerson_QueuesTheTextOnce_AndClosesTheDraft_AndASecondSendWithItIsRefused()
    {
        var marker = Marker();
        var id = await DraftAsync();
        var queued = await QueuedAsync();

        var first = await SendAsync(Organizer, _world.CampId, _world.MarkedApplicationId, $"Doklady {marker}", "Dobrý den, {{guardianName}}.", id);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await first.Content.ReadAsStringAsync());
        var afterFirst = await QueuedAsync();
        var mail = (await QueuedMailsAsync()).Last();

        var again = await SendAsync(Organizer, _world.CampId, _world.MarkedApplicationId, $"Doklady {marker}", "Dobrý den.", id);

        Assert.Multiple(async () =>
        {
            Assert.That(afterFirst, Is.EqualTo(queued + 1), "one e-mail for the one parent");
            Assert.That(mail.Subject, Does.Contain(marker), "the text the person sent, not the draft");
            Assert.That(mail.Body, Does.Not.Contain("{{"), "the variables are filled in for the parent");
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Applied), "the send of a person closed the draft");
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "the draft is decided, nothing more is sent with it");
            Assert.That(await QueuedAsync(), Is.EqualTo(afterFirst));
        });
    }

    [Test]
    public async Task SeveralSendsWithOneDraftAtTheSameTime_QueueTheTextOnce()
    {
        var marker = Marker();
        var id = await DraftAsync();
        var queued = await QueuedAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SendAsync(Organizer, _world.CampId, _world.MarkedApplicationId, $"Doklady {marker}", "Dobrý den.", id)));
        var codes = responses.Select(r => r.StatusCode).ToList();

        Assert.Multiple(async () =>
        {
            Assert.That(codes.Count(c => c == HttpStatusCode.Accepted), Is.EqualTo(1), "the draft is taken atomically: one send wins");
            Assert.That(codes.Count(c => c == HttpStatusCode.Conflict), Is.EqualTo(4), "the others find it decided");
            Assert.That(await QueuedAsync(), Is.EqualTo(queued + 1), "one e-mail for the one parent, however many clicks");
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Applied));
        });
    }

    [Test]
    public async Task ASendThatFails_GivesTheDraftBack()
    {
        var id = await DraftAsync();
        var queued = await QueuedAsync();

        // The application of another event is no recipient of this one: the service refuses, and the draft must not stay closed by a send that did not happen.
        var response = await SendAsync(Organizer, _world.CampId, _world.ApplicationBId, "Předmět", "Text", id);

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Pending));
            Assert.That(await QueuedAsync(), Is.EqualTo(queued));
        });
    }

    [Test]
    public async Task TheDraftOfAnotherOrganizer_SendsNothing_AndIsNotClosed()
    {
        var id = await DraftAsync();
        var queued = await QueuedAsync();
        var other = _world.SessionOf(Actor.OrganizerB).Client;

        var response = await SendAsync(other, _world.CampBId, _world.ApplicationBId, "Předmět", "Text", id);

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the draft of somebody else is not found");
            Assert.That(await QueuedAsync(), Is.EqualTo(queued));
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Pending));
        });
    }

    [Test]
    public async Task AnUnknownDraft_AndADraftOfAnotherKind_SendNothing()
    {
        var queued = await QueuedAsync();
        var infoReply = await _world.CallAsync(Actor.OrganizerA, "propose_event_parent_info", new { campId = _world.CampId, html = "<p>Co s sebou.</p>" });
        var infoId = McpReadWorld.StructuredOf(infoReply)!["proposalId"]!.GetValue<Guid>();

        var unknown = await SendAsync(Organizer, _world.CampId, _world.MarkedApplicationId, "Předmět", "Text", Guid.NewGuid());
        var otherKind = await SendAsync(Organizer, _world.CampId, _world.MarkedApplicationId, "Předmět", "Text", infoId);

        Assert.Multiple(async () =>
        {
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(otherKind.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "a proposal of another kind is no draft of an e-mail");
            Assert.That(await QueuedAsync(), Is.EqualTo(queued));
            Assert.That((await GetAsync(infoId)).Status, Is.EqualTo(McpProposalStatus.Pending));
        });
    }

    [Test]
    public async Task ADiscardedDraft_CannotBeSent()
    {
        var id = await DraftAsync();
        var discard = await Organizer.DeleteAsync($"/api/mcp/proposals/{id}");
        Assert.That(discard.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var queued = await QueuedAsync();

        var response = await SendAsync(Organizer, _world.CampId, _world.MarkedApplicationId, "Předmět", "Text", id);

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await QueuedAsync(), Is.EqualTo(queued));
        });
    }

    [Test]
    public async Task AStrangersCall_AndForeignApplications_AndTooManyApplications_SaveNoDraft()
    {
        var proposals = await ProposalsAsync();

        var stranger = await _world.CallAsync(Actor.OrganizerB, "draft_bulk_email", new { campId = _world.CampId, applicationIds = new[] { _world.MarkedApplicationId }, subject = "s", body = "b" });
        var foreign = await _world.CallAsync(Actor.OrganizerA, "draft_bulk_email", new { campId = _world.CampId, applicationIds = new[] { _world.ApplicationBId }, subject = "s", body = "b" });
        var many = await _world.CallAsync(Actor.OrganizerA, "draft_bulk_email", new { campId = _world.CampId, applicationIds = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToArray(), subject = "s", body = "b" });
        var empty = await _world.CallAsync(Actor.OrganizerA, "draft_bulk_email", new { campId = _world.CampId, applicationIds = Array.Empty<Guid>(), subject = "s", body = "b" });
        var blank = await _world.CallAsync(Actor.OrganizerA, "draft_bulk_email", new { campId = _world.CampId, applicationIds = new[] { _world.MarkedApplicationId }, subject = "s", body = "" });

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(stranger), Is.True, "an event of another organizer is not found");
            Assert.That(McpReadWorld.TextOf(stranger), Does.Not.Contain(_world.MarkedApplicationId.ToString()));
            Assert.That(McpReadWorld.IsError(foreign), Is.True, "applications of another event are no recipients");
            Assert.That(McpReadWorld.IsError(many), Is.True, "more than Mcp:MaxBulkTargets");
            Assert.That(McpReadWorld.IsError(empty), Is.True);
            Assert.That(McpReadWorld.IsError(blank), Is.True, "an empty text is refused as the form of the bulk e-mail refuses it");
            Assert.That(await ProposalsAsync(), Is.EqualTo(proposals), "none of the refused calls saved a draft");
        });
    }

    [Test]
    public async Task TheRecipientsEndpoint_ListsTheApplicationsOfTheEvent_AndNotThoseOfAnother()
    {
        var response = await Organizer.PostAsJsonAsync($"/api/camps/{_world.CampId}/participants/bulk-email/recipients",
            new BulkEmailRecipientsRequest { ApplicationIds = [_world.MarkedApplicationId, _world.ApplicationBId] });
        var stranger = await _world.SessionOf(Actor.OrganizerB).Client.PostAsJsonAsync($"/api/camps/{_world.CampId}/participants/bulk-email/recipients",
            new BulkEmailRecipientsRequest { ApplicationIds = [_world.MarkedApplicationId] });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var list = (await response.Content.ReadFromJsonAsync<BulkEmailRecipientsResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(list.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { _world.MarkedApplicationId }), "the application of another event is left out");
            Assert.That(list.ParentCount, Is.EqualTo(1));
            Assert.That(stranger.StatusCode, Is.AnyOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound), "the organizer of another event does not see who is in it");
        });
    }
}
