using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The waitlist of a full event through an AI client (D-128, D-129): the organizer reads the line and offers a free place (the parent is mailed the fixed template, the validity is the event's
/// setting and no argument), the parent sees the position and the offer and answers it, and an application sent to a full event says that it waits. The matrices of the tools are in
/// <see cref="McpWriteToolMatrixTests"/> and <see cref="McpReadToolMatrixTests"/>; this is the flow that stands in for a person.
/// </summary>
[TestFixture]
public class McpWaitlistFlowTests
{
    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;
    private ApiSession _stranger = null!;
    private string _organizerToken = null!;
    private string _strangerToken = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "500", ["Mcp:WritePermitLimit"] = "500", ["Mcp:EmailEffectsPerUserPerHour"] = "500" });
        _organizer = await _host.Factory.RegisterReadyOrganizerAsync();
        _stranger = await _host.Factory.RegisterReadyOrganizerAsync();
        var oauth = new OAuthClientHelper(_host);
        _organizerToken = (await oauth.ObtainTokensAsync(_organizer, "write", "Organizer assistant")).Access;
        _strangerToken = (await oauth.ObtainTokensAsync(_stranger, "write", "Stranger assistant")).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private Task<RawMcp.Reply> CallAsync(string token, string tool, object arguments) => RawMcp.PostAsync(_host.NoRedirect, token, RawMcp.CallTool(tool, arguments));

    private sealed record Scene(Guid CampId, ApiSession Holder, Guid HolderApplicationId, ApiSession Waiting, Guid WaitingApplicationId, string WaitingToken);

    /// <summary>A full event of the organizer (one place, held by a parent) with one parent who waits; the holder cancels when <paramref name="freeThePlace"/> is set.</summary>
    private async Task<Scene> SceneAsync(bool freeThePlace)
    {
        var campId = await _organizer.CreateOpenCampAsync(c => c.Capacity = 1);
        var holder = await _host.Factory.RegisterParentAsync();
        var holderApplication = await holder.SubmitNewApplicationAsync(campId);
        var waiting = await _host.Factory.RegisterParentAsync();
        var waitingApplication = await waiting.CreateFilledDraftAsync(campId);
        var submit = await waiting.SubmitResponseAsync(waitingApplication);
        Assert.That((await submit.Content.ReadFromJsonAsync<SubmitApplicationResponse>())!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        if (freeThePlace)
        {
            await CampFlow.EnsureAsync(await holder.Client.PostAsync($"/api/applications/{holderApplication}/cancel", null), HttpStatusCode.OK, "free the place");
        }

        var token = (await new OAuthClientHelper(_host).ObtainTokensAsync(waiting, "write", "Parent assistant")).Access;
        return new Scene(campId, holder, holderApplication, waiting, waitingApplication, token);
    }

    [Test]
    public async Task TheOrganizer_ReadsTheLine_AndTheEmailAndThePhoneOfTheParentComeOnlyWithTheFullDetail()
    {
        var scene = await SceneAsync(freeThePlace: true);

        var concise = await CallAsync(_organizerToken, "list_waitlist", new { campId = scene.CampId });
        var full = await CallAsync(_organizerToken, "list_waitlist", new { campId = scene.CampId, detail = "full" });

        Assert.That(McpReadWorld.IsError(concise), Is.False, concise.Body);
        var line = McpReadWorld.StructuredOf(concise)!;
        var entry = line["waiting"]!["items"]!.AsArray().Single()!;
        Assert.Multiple(() =>
        {
            Assert.That(line["capacity"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(line["freePlaces"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(line["offerValidDays"]!.GetValue<int>(), Is.EqualTo(3));
            Assert.That(entry["applicationId"]!.GetValue<Guid>(), Is.EqualTo(scene.WaitingApplicationId));
            Assert.That(entry["position"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(entry["parentEmail"], Is.Null, "the contact of the parent is for detail=full");
            Assert.That(McpReadWorld.StructuredOf(full)!["waiting"]!["items"]![0]!["parentEmail"]!.GetValue<string>(), Is.EqualTo(scene.Waiting.Email));
        });
    }

    [Test]
    public async Task OfferingAPlace_ReservesIt_MailsTheParentTheTemplate_AndIsAuditedWithTheApplication()
    {
        var scene = await SceneAsync(freeThePlace: true);

        var reply = await CallAsync(_organizerToken, "offer_waitlist_spot", new { applicationId = scene.WaitingApplicationId });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var offer = McpReadWorld.StructuredOf(reply)!;
        var mail = _host.Factory.EmailQueue.EmailsTo(scene.Waiting.Email).Single(m => m.TemplateCode == "waitlist_offer");
        var audit = await _host.Factory.WithDbAsync(db => db.McpAuditEntries.AsNoTracking()
            .Where(e => e.Tool == "offer_waitlist_spot" && e.TargetId == scene.WaitingApplicationId).SingleAsync());
        var line = McpReadWorld.StructuredOf(await CallAsync(_organizerToken, "list_waitlist", new { campId = scene.CampId }))!;
        Assert.Multiple(() =>
        {
            Assert.That(offer["status"]!.GetValue<string>(), Is.EqualTo("Pending"));
            Assert.That(offer["expiresAt"]!.GetValue<DateTime>(), Is.EqualTo(DateTime.UtcNow.AddDays(3)).Within(TimeSpan.FromMinutes(5)));
            Assert.That(mail.Subject, Is.Not.Empty);
            Assert.That(audit.TargetType, Is.EqualTo("Application"));
            Assert.That(line["freePlaces"]!.GetValue<int>(), Is.Zero, "the open offer holds the place");
            Assert.That(line["waiting"]!["items"]![0]!["offer"]!["offerId"]!.GetValue<Guid>(), Is.EqualTo(offer["offerId"]!.GetValue<Guid>()));
        });
    }

    [Test]
    public async Task OfferingAPlace_WhenNoneIsFree_OrTwice_IsRefusedAndMailsNobody()
    {
        var full = await SceneAsync(freeThePlace: false);
        var free = await SceneAsync(freeThePlace: true);
        await CampFlow.EnsureAsync(await _organizer.Client.PostAsync($"/api/applications/{free.WaitingApplicationId}/waitlist-offer", null), HttpStatusCode.Created, "the first offer");

        var noPlace = await CallAsync(_organizerToken, "offer_waitlist_spot", new { applicationId = full.WaitingApplicationId });
        var twice = await CallAsync(_organizerToken, "offer_waitlist_spot", new { applicationId = free.WaitingApplicationId });

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(noPlace), Is.True, noPlace.Body);
            Assert.That(McpReadWorld.TextOf(noPlace), Does.Contain("žádné místo není volné"));
            Assert.That(McpReadWorld.IsError(twice), Is.True, twice.Body);
            Assert.That(_host.Factory.EmailQueue.EmailsTo(full.Waiting.Email).Where(m => m.TemplateCode == "waitlist_offer"), Is.Empty);
            Assert.That(_host.Factory.EmailQueue.EmailsTo(free.Waiting.Email).Count(m => m.TemplateCode == "waitlist_offer"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task TheParent_SeesThePositionAndTheOffer_AndAcceptsIt()
    {
        var scene = await SceneAsync(freeThePlace: true);
        var before = McpReadWorld.StructuredOf(await CallAsync(scene.WaitingToken, "get_application", new { applicationId = scene.WaitingApplicationId }))!;
        await CampFlow.EnsureAsync(await _organizer.Client.PostAsync($"/api/applications/{scene.WaitingApplicationId}/waitlist-offer", null), HttpStatusCode.Created, "offer the place");

        var seen = McpReadWorld.StructuredOf(await CallAsync(scene.WaitingToken, "get_application", new { applicationId = scene.WaitingApplicationId }))!;
        var listed = McpReadWorld.StructuredOf(await CallAsync(scene.WaitingToken, "list_my_applications", new { campId = scene.CampId }))!["items"]!.AsArray().Single()!;
        var accepted = await CallAsync(scene.WaitingToken, "accept_waitlist_offer", new { applicationId = scene.WaitingApplicationId });

        Assert.That(McpReadWorld.IsError(accepted), Is.False, accepted.Body);
        var answer = McpReadWorld.StructuredOf(accepted)!;
        Assert.Multiple(() =>
        {
            Assert.That(before["status"]!.GetValue<string>(), Is.EqualTo("Waitlisted"));
            Assert.That(before["waitlistPosition"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(before["waitlistOffer"], Is.Null, "no offer yet");
            Assert.That(seen["waitlistOffer"]!["status"]!.GetValue<string>(), Is.EqualTo("Pending"));
            Assert.That(listed["waitlistPosition"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That((answer["status"]!.GetValue<string>(), answer["offerStatus"]!.GetValue<string>()), Is.EqualTo(("New", "Accepted")));
        });
    }

    [Test]
    public async Task TheParent_DeclinesTheOffer_ItStaysInTheLine_AndTheOrganizerIsToldByTheApp()
    {
        var scene = await SceneAsync(freeThePlace: true);
        await CampFlow.EnsureAsync(await _organizer.Client.PostAsync($"/api/applications/{scene.WaitingApplicationId}/waitlist-offer", null), HttpStatusCode.Created, "offer the place");
        var before = _host.Factory.EmailQueue.EmailsTo(_organizer.Email).Count(m => m.TemplateCode == "waitlist_organizer");

        var declined = await CallAsync(scene.WaitingToken, "decline_waitlist_offer", new { applicationId = scene.WaitingApplicationId });

        Assert.That(McpReadWorld.IsError(declined), Is.False, declined.Body);
        var answer = McpReadWorld.StructuredOf(declined)!;
        var line = McpReadWorld.StructuredOf(await CallAsync(_organizerToken, "list_waitlist", new { campId = scene.CampId }))!;
        Assert.Multiple(() =>
        {
            Assert.That((answer["status"]!.GetValue<string>(), answer["offerStatus"]!.GetValue<string>()), Is.EqualTo(("Waitlisted", "Declined")));
            Assert.That(line["freePlaces"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(line["waiting"]!["items"]!.AsArray(), Has.Count.EqualTo(1));
            Assert.That(_host.Factory.EmailQueue.EmailsTo(_organizer.Email).Count(m => m.TemplateCode == "waitlist_organizer"), Is.EqualTo(before + 1));
        });
    }

    [Test]
    public async Task AnApplicationSentToAFullEvent_SaysItWaits_AndHoldsNoPlace()
    {
        var campId = await _organizer.CreateOpenCampAsync(c => c.Capacity = 1);
        await (await _host.Factory.RegisterParentAsync()).SubmitNewApplicationAsync(campId);
        var parent = await _host.Factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var token = (await new OAuthClientHelper(_host).ObtainTokensAsync(parent, "write", "Parent assistant")).Access;

        var reply = await CallAsync(token, "submit_application", new { applicationId });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var sent = McpReadWorld.StructuredOf(reply)!;
        Assert.Multiple(() =>
        {
            Assert.That(sent["submitted"]!.GetValue<bool>(), Is.True);
            Assert.That(sent["status"]!.GetValue<string>(), Is.EqualTo("Waitlisted"));
            Assert.That(sent["note"]!.GetValue<string>(), Does.Contain("waitlist").And.Contain("holds no place"));
        });
    }

    // D-133 (N2): an application rejected while it waited never held a place and nobody offered it one, so the assistant cannot approve it over the line - neither one at a time nor in a bulk
    // preview - but it can put it back to the line (the place it had), one at a time and in a bulk change.
    [Test]
    public async Task ARejectedSubstitute_CannotBeApprovedByTheAssistant_ButGoesBackToTheLine_OneAtATimeAndInBulk()
    {
        var scene = await SceneAsync(freeThePlace: false);
        var ids = new[] { scene.WaitingApplicationId };
        var rejected = await CallAsync(_organizerToken, "update_application_status", new { applicationId = scene.WaitingApplicationId, newStatus = "Rejected", rejectionReason = "CapacityFull" });
        Assert.That(McpReadWorld.IsError(rejected), Is.False, rejected.Body);

        var approval = await CallAsync(_organizerToken, "update_application_status", new { applicationId = scene.WaitingApplicationId, newStatus = "Approved" });
        var bulkApproval = await CallAsync(_organizerToken, "bulk_update_application_status", new { campId = scene.CampId, applicationIds = ids, newStatus = "Approved" });
        var back = await CallAsync(_organizerToken, "update_application_status", new { applicationId = scene.WaitingApplicationId, newStatus = "Waitlisted" });
        var lineAfterBack = McpReadWorld.StructuredOf(await CallAsync(_organizerToken, "list_waitlist", new { campId = scene.CampId }))!["waiting"]!["items"]!.AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(approval), Is.True, "a substitute is not approved over the line");
            Assert.That(McpReadWorld.TextOf(approval), Does.Contain("nelze změnit"));
            Assert.That((McpReadWorld.StructuredOf(bulkApproval)!["wouldApply"]!.GetValue<int>(), McpReadWorld.StructuredOf(bulkApproval)!["failed"]!.GetValue<int>()), Is.EqualTo((0, 1)));
            Assert.That(McpReadWorld.IsError(back), Is.False, back.Body);
            Assert.That(McpReadWorld.StructuredOf(back)!["status"]!.GetValue<string>(), Is.EqualTo("Waitlisted"));
            Assert.That(lineAfterBack.Select(i => (i!["applicationId"]!.GetValue<Guid>(), i["position"]!.GetValue<int>())), Is.EqualTo(new[] { (scene.WaitingApplicationId, 1) }));
        });

        // The same through a bulk change: rejected again, the preview says that it would be put back, and the real run does it.
        var rejectedAgain = await CallAsync(_organizerToken, "update_application_status", new { applicationId = scene.WaitingApplicationId, newStatus = "Rejected", rejectionReason = "CapacityFull" });
        Assert.That(McpReadWorld.IsError(rejectedAgain), Is.False, rejectedAgain.Body);
        var arguments = new { campId = scene.CampId, applicationIds = ids, newStatus = "Waitlisted" };
        var preview = await CallAsync(_organizerToken, "bulk_update_application_status", arguments);
        var real = await CallAsync(_organizerToken, "bulk_update_application_status", McpTwoStep.Real(arguments, McpTwoStep.TokenOf(preview)));

        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        var lineAfterBulk = McpReadWorld.StructuredOf(await CallAsync(_organizerToken, "list_waitlist", new { campId = scene.CampId }))!["waiting"]!["items"]!.AsArray();
        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.StructuredOf(preview)!["wouldApply"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(McpReadWorld.StructuredOf(real)!["applied"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(lineAfterBulk.Select(i => i!["applicationId"]!.GetValue<Guid>()), Is.EqualTo(ids));
        });
    }

    [Test]
    public async Task TheLine_OfAnotherOrganizer_AndTheOfferToItsApplication_AreNotFound_AndTheRolesAreKept()
    {
        var scene = await SceneAsync(freeThePlace: true);

        var read = await CallAsync(_strangerToken, "list_waitlist", new { campId = scene.CampId });
        var offer = await CallAsync(_strangerToken, "offer_waitlist_spot", new { applicationId = scene.WaitingApplicationId });
        var parentReads = await CallAsync(scene.WaitingToken, "list_waitlist", new { campId = scene.CampId });
        var parentOffers = await CallAsync(scene.WaitingToken, "offer_waitlist_spot", new { applicationId = scene.WaitingApplicationId });
        var organizerAccepts = await CallAsync(_organizerToken, "accept_waitlist_offer", new { applicationId = scene.WaitingApplicationId });

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.TextOf(read), Is.EqualTo(McpToolResult.NotFoundText));
            Assert.That(McpReadWorld.TextOf(offer), Is.EqualTo(McpToolResult.NotFoundText));
            Assert.That(McpReadWorld.IsError(parentReads), Is.True);
            Assert.That(McpReadWorld.IsError(parentOffers), Is.True);
            Assert.That(McpReadWorld.IsError(organizerAccepts), Is.True);
            Assert.That(_host.Factory.EmailQueue.EmailsTo(scene.Waiting.Email).Where(m => m.TemplateCode == "waitlist_offer"), Is.Empty, "no refused call mailed the parent");
        });
    }
}
