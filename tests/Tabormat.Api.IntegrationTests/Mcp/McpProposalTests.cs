using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The proposals of AI assistants (D-123), end to end: the tool saves a proposal and <b>changes nothing</b>, the organizer reads the difference and uses it with a JWT (the service of the REST
/// call), and nothing an assistant wrote reaches a parent before that click. The sweep of the text channels (<c>McpTextChannelSweepTests</c>) proves the same for every sequence of calls; these
/// tests pin the mechanism: the atomic use, the target that changed, the other tenant, the token of an AI client that decides nothing.
/// </summary>
[TestFixture]
public class McpProposalTests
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

    private HttpClient OrganizerB => _world.SessionOf(Actor.OrganizerB).Client;

    private HttpClient Parent => _world.SessionOf(Actor.ParentA).Client;

    private static string Marker() => "MARKER" + Guid.NewGuid().ToString("N")[..10];

    private Task<string?> StoredAsync() => _world.WithDbAsync(db => db.Camps.AsNoTracking().Where(c => c.Id == _world.CampId).Select(c => c.ParentInfoHtml).SingleAsync());

    private async Task SetStoredAsync(string? html) =>
        await CampFlow.EnsureAsync(await Organizer.PutAsJsonAsync($"/api/camps/{_world.CampId}/parent-info", new UpdateCampParentInfoRequest { Html = html }), HttpStatusCode.OK, "set the information");

    private async Task<Guid> ProposeAsync(string html)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "propose_event_parent_info", new { campId = _world.CampId, html });
        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        return McpReadWorld.StructuredOf(reply)!["proposalId"]!.GetValue<Guid>();
    }

    private async Task<McpProposalResponse> GetAsync(Guid id) =>
        (await Organizer.GetFromJsonAsync<McpProposalResponse>($"/api/mcp/proposals/{id}"))!;

    private Task<HttpResponseMessage> ApplyAsync(HttpClient client, Guid id, bool confirmChanged = false) =>
        client.PostAsJsonAsync($"/api/mcp/proposals/{id}/apply", new ApplyMcpProposalRequest { ConfirmChanged = confirmChanged });

    private async Task<string?> ParentReadsAsync()
    {
        var response = await Parent.GetAsync($"/api/camps/{_world.CampId}/parent-info");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the parent has a live submitted application of the event");
        return (await response.Content.ReadFromJsonAsync<CampParentInfoResponse>())!.Html;
    }

    [Test]
    public async Task AProposal_ChangesNothing_UntilTheOrganizerUsesIt_AndThenTheParentReadsIt()
    {
        await SetStoredAsync("<p>Původní text.</p>");
        var marker = Marker();

        var id = await ProposeAsync($"<p>Co s sebou: {marker}</p>");

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await StoredAsync(), Is.EqualTo("<p>Původní text.</p>"), "the proposal changed nothing");
            Assert.That(await ParentReadsAsync(), Does.Not.Contain(marker), "a parent reads nothing of it");
        });
        var shown = await GetAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(shown.Status, Is.EqualTo(McpProposalStatus.Pending));
            Assert.That(shown.Kind, Is.EqualTo("camp_parent_info"));
            Assert.That(shown.Title, Is.EqualTo("Informace pro rodiče"));
            Assert.That(shown.TargetId, Is.EqualTo(_world.CampId));
            Assert.That(shown.ClientName, Is.Not.Empty);
            Assert.That(shown.Changes.Single().Before, Is.EqualTo("<p>Původní text.</p>"));
            Assert.That(shown.Changes.Single().After, Does.Contain(marker));
            Assert.That(shown.Changes.Single().IsHtml, Is.True);
            Assert.That(shown.ChangedSinceProposal, Is.False);
            Assert.That(shown.Link, Is.EqualTo($"/organizer/camps/{_world.CampId}?tab=parent-info"));
        });
        Assert.That((await LastAuditAsync()).Reason, Is.EqualTo(McpAuditReasons.Proposal), "the audit says it was a proposal");

        var applied = await ApplyAsync(Organizer, id);

        Assert.That(applied.StatusCode, Is.EqualTo(HttpStatusCode.OK), await applied.Content.ReadAsStringAsync());
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await StoredAsync(), Does.Contain(marker));
            Assert.That(await ParentReadsAsync(), Does.Contain(marker), "after the click a parent reads it");
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Applied));
        });
        Assert.That((await ApplyAsync(Organizer, id)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "a proposal is used once");
    }

    [Test]
    public async Task TheTextOfAProposal_IsCleanedByTheServiceOfTheRestCall_WhenItIsUsed()
    {
        var marker = Marker();
        var id = await ProposeAsync($"<p>{marker}</p><script>alert(1)</script>");

        var shown = await GetAsync(id);
        Assert.That(shown.Changes.Single().After, Does.Contain(marker).And.Not.Contain("script"), "the preview is what a parent would receive");

        Assert.That((await ApplyAsync(Organizer, id)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await StoredAsync(), Does.Contain(marker).And.Not.Contain("script"));
    }

    [Test]
    public async Task TwoClicksAtOnce_MakeOneChange()
    {
        var id = await ProposeAsync($"<p>{Marker()}</p>");

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ApplyAsync(Organizer, id)));

        Assert.That(answers.Count(a => a.StatusCode == HttpStatusCode.OK), Is.EqualTo(1), "exactly one click wins");
        Assert.That(answers.Count(a => a.StatusCode == HttpStatusCode.Conflict), Is.EqualTo(3));
    }

    [Test]
    public async Task ATargetThatChangedSinceTheProposal_NeedsTheConfirmationOfThePerson()
    {
        await SetStoredAsync("<p>Text před návrhem.</p>");
        var marker = Marker();
        var id = await ProposeAsync($"<p>{marker}</p>");
        await SetStoredAsync("<p>Text, který mezitím napsal člověk.</p>");

        Assert.That((await GetAsync(id)).ChangedSinceProposal, Is.True);
        var refused = await ApplyAsync(Organizer, id);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await refused.Content.ReadAsStringAsync(), Does.Contain(McpProposalService.ChangedText));
            Assert.That(await StoredAsync(), Is.EqualTo("<p>Text, který mezitím napsal člověk.</p>"), "refused: nothing changed");
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Pending), "refused: the proposal still waits");
        });

        Assert.That((await ApplyAsync(Organizer, id, confirmChanged: true)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await StoredAsync(), Does.Contain(marker));
    }

    [Test]
    public async Task ADiscardedProposal_ChangesNothing_AndCannotBeUsedAfterwards()
    {
        await SetStoredAsync("<p>Zůstane.</p>");
        var id = await ProposeAsync($"<p>{Marker()}</p>");

        var discarded = await Organizer.DeleteAsync($"/api/mcp/proposals/{id}");

        Assert.That(discarded.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Discarded));
        Assert.That((await ApplyAsync(Organizer, id)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await StoredAsync(), Is.EqualTo("<p>Zůstane.</p>"));
    }

    [Test]
    public async Task AProposalOfAnotherOrganizer_ReadsLikeAMissingOne_AndNoneOfTheClicksTouchesIt()
    {
        await SetStoredAsync("<p>Jen pro A.</p>");
        var id = await ProposeAsync($"<p>{Marker()}</p>");

        var read = await OrganizerB.GetAsync($"/api/mcp/proposals/{id}");
        var missingRead = await OrganizerB.GetAsync($"/api/mcp/proposals/{Guid.NewGuid()}");
        var apply = await ApplyAsync(OrganizerB, id);
        var discard = await OrganizerB.DeleteAsync($"/api/mcp/proposals/{id}");

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await read.Content.ReadAsStringAsync(), Is.EqualTo(await missingRead.Content.ReadAsStringAsync()), "no difference from a proposal that does not exist");
            Assert.That(apply.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(discard.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await StoredAsync(), Is.EqualTo("<p>Jen pro A.</p>"));
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Pending));
            Assert.That((await OrganizerB.GetFromJsonAsync<List<McpProposalResponse>>("/api/mcp/proposals"))!.Select(p => p.Id), Does.Not.Contain(id));
        });
    }

    [Test]
    public async Task AProposalForAnEventOfAnotherOrganizer_IsTheSameAnswerAsForAMissingEvent()
    {
        var foreign = await _world.CallAsync(Actor.OrganizerB, "propose_event_parent_info", new { campId = _world.CampId, html = "<p>Cizí</p>" });
        var missing = await _world.CallAsync(Actor.OrganizerB, "propose_event_parent_info", new { campId = Guid.NewGuid(), html = "<p>Cizí</p>" });

        Assert.That(McpReadWorld.IsError(foreign), Is.True);
        Assert.That(McpReadWorld.TextOf(foreign), Is.EqualTo(McpReadWorld.TextOf(missing)));
        Assert.That(await _world.WithDbAsync(db => db.McpProposals.CountAsync(p => p.TargetId == _world.CampId && p.UserId == _world.SessionOf(Actor.OrganizerB).UserId)), Is.Zero);
    }

    [Test]
    public async Task AParent_AndAnAdministrator_SeeNoProposalOfTheOrganizer()
    {
        var id = await ProposeAsync($"<p>{Marker()}</p>");

        foreach (var actor in new[] { Actor.ParentA, Actor.Admin })
        {
            var client = _world.SessionOf(actor).Client;
            await Assert.MultipleAsync(async () =>
            {
                Assert.That((await client.GetFromJsonAsync<List<McpProposalResponse>>("/api/mcp/proposals"))!.Select(p => p.Id), Does.Not.Contain(id), $"{actor}: the list");
                Assert.That((await client.GetAsync($"/api/mcp/proposals/{id}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"{actor}: the detail");
                Assert.That((await ApplyAsync(client, id)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"{actor}: the use");
            });
        }
    }

    [Test]
    public async Task TheTokenOfAnAiClient_DecidesNoProposal_NotEvenItsOwn()
    {
        var id = await ProposeAsync($"<p>{Marker()}</p>");
        using var client = _world.Host.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await _world.AccessAsync(Actor.OrganizerA, "write"));

        var apply = await ApplyAsync(client, id);
        var discard = await client.DeleteAsync($"/api/mcp/proposals/{id}");
        var read = await client.GetAsync($"/api/mcp/proposals/{id}");

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(apply.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(discard.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await GetAsync(id)).Status, Is.EqualTo(McpProposalStatus.Pending));
        });
    }

    [Test]
    public async Task AProposalHoldsOnlyWhatTheAssistantSet_AndTheListNarrowsByStatusAndKind()
    {
        var id = await ProposeAsync($"<p>{Marker()}</p>");
        Assert.That((await Organizer.DeleteAsync($"/api/mcp/proposals/{await ProposeAsync("<p>x</p>")}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var pending = await Organizer.GetFromJsonAsync<List<McpProposalResponse>>($"/api/mcp/proposals?status=Pending&kind=camp_parent_info&targetId={_world.CampId}");
        var discarded = await Organizer.GetFromJsonAsync<List<McpProposalResponse>>("/api/mcp/proposals?status=Discarded");
        var otherKind = await Organizer.GetFromJsonAsync<List<McpProposalResponse>>("/api/mcp/proposals?kind=nothing");

        Assert.Multiple(() =>
        {
            Assert.That(pending!.Select(p => p.Id), Does.Contain(id));
            Assert.That(pending!.Select(p => p.Status), Has.All.EqualTo(McpProposalStatus.Pending));
            Assert.That(discarded, Is.Not.Empty);
            Assert.That(otherKind, Is.Empty);
        });
    }

    [Test]
    public async Task TheGuard_WarnsOfAForeignAddressAndAHiddenCharacter_AndDoesNotHideTheProposal()
    {
        await SetStoredAsync("<p>Čistý text.</p>");
        var id = await ProposeAsync("<p>Platba na 987654321/0100, mapa <a href=\"https://evil.example/mapa\">zde</a> a ‮ skryto</p>");

        var shown = await GetAsync(id);

        Assert.That(shown.Warnings.Select(w => w.Code), Is.SupersetOf(new[]
        {
            McpProposalTextChecker.ForeignAccount, McpProposalTextChecker.ForeignLink, McpProposalTextChecker.HiddenCharacter,
        }));
        Assert.That(shown.Warnings.Select(w => w.Field), Has.All.EqualTo("html"));
        Assert.That(shown.Warnings.Select(w => w.Message), Has.All.Not.Empty);
    }

    [Test]
    public async Task ABirthNumber_IsRefusedBeforeAnythingIsSaved()
    {
        var before = await _world.WithDbAsync(db => db.McpProposals.CountAsync());

        var reply = await _world.CallAsync(Actor.OrganizerA, "propose_event_parent_info", new { campId = _world.CampId, html = "<p>Dítě narozené 060101/1234 se může zúčastnit.</p>" });

        Assert.That(McpReadWorld.IsError(reply), Is.True);
        Assert.That(await _world.WithDbAsync(db => db.McpProposals.CountAsync()), Is.EqualTo(before));
    }

    [Test]
    public async Task TheOrganizerIsToldByEmail_WithoutTheTextOfTheProposal_AndOnceForAQuarterOfAnHour()
    {
        var address = _world.SessionOf(Actor.OrganizerA).Email;
        var marker = Marker();
        await _world.WithDbAsync(async db => await db.McpProposals.Where(p => p.UserId == _world.SessionOf(Actor.OrganizerA).UserId).ExecuteUpdateAsync(set => set.SetProperty(p => p.NotifiedAt, (DateTime?)null)));
        var before = _world.Host.Factory.EmailQueue.EmailsTo(address).Count(e => e.TemplateCode == "mcp_proposal_created");

        await ProposeAsync($"<p>{marker} první</p>");
        await ProposeAsync($"<p>{marker} druhý</p>");

        var notices = _world.Host.Factory.EmailQueue.EmailsTo(address).Where(e => e.TemplateCode == "mcp_proposal_created").Skip(before).ToList();
        Assert.That(notices, Has.Count.EqualTo(1), "one e-mail covers the proposals of a quarter of an hour");
        Assert.That(notices[0].Body, Does.Not.Contain(marker), "an e-mail never carries the text of a proposal");
        Assert.That(notices[0].Body, Does.Contain("/ai-asistent"));
        Assert.That(AccountEmailHeader.Of(notices[0].Body), Is.EqualTo(await AccountEmailHeader.ExpectedAsync(_world.Host.Services)));
    }

    private async Task<McpAuditEntryResponse> LastAuditAsync() =>
        (await Organizer.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("/api/mcp/audit?pageSize=50"))!.Items.First(e => e.Tool == "propose_event_parent_info");
}
