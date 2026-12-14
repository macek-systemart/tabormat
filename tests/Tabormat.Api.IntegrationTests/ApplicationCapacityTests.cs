using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#1): kapacita počítala všechny řádky přihlášek — drafty, zrušené i zamítnuté — a mezi „count“ a
// „insert“ nebyl zámek. Místo drží jen odeslaná přihláška ve stavu New/PendingCompletion/Approved a kapacita se
// atomicky ověřuje při odeslání.
public class ApplicationCapacityTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Drafts_DoNotOccupyCapacity()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 1);

        var squatter = await _factory.RegisterParentAsync();
        await squatter.CreateDraftAsync(campId);

        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var submit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task CancelledApplication_FreesItsPlace()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 1);

        var first = await _factory.RegisterParentAsync();
        var firstApplication = await first.SubmitNewApplicationAsync(campId);
        var cancel = await first.Client.PostAsync($"/api/applications/{firstApplication}/cancel", null);
        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var second = await _factory.RegisterParentAsync();
        var applicationId = await second.CreateFilledDraftAsync(campId);
        var submit = await second.SubmitResponseAsync(applicationId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task FullCamp_WithoutWaitlist_RejectsSubmit_AndNewDraft()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => { c.Capacity = 1; c.AllowWaitlist = false; });

        var waiting = await _factory.RegisterParentAsync();
        var waitingDraft = await waiting.CreateFilledDraftAsync(campId);

        var first = await _factory.RegisterParentAsync();
        await first.SubmitNewApplicationAsync(campId);

        var lateSubmit = await waiting.SubmitResponseAsync(waitingDraft);
        Assert.That(lateSubmit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await lateSubmit.ErrorAsync(), Does.Contain("Kapacita"));

        var lateDraft = await (await _factory.RegisterParentAsync()).CreateDraftResponseAsync(campId);
        Assert.That(lateDraft.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // Audit P5: the public detail must tell a parent the camp is full (the catalog already did), without exposing counts.
    [Test]
    public async Task PublicCampDetail_ReportsIsFull_WhenEveryPlaceIsHeldBySubmittedApplication()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 1);
        var anonymous = _factory.CreateClient();

        var before = await anonymous.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}");
        Assert.That(before!.IsFull, Is.False);

        var parent = await _factory.RegisterParentAsync();
        await parent.SubmitNewApplicationAsync(campId);

        var after = await anonymous.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}");
        Assert.That(after!.IsFull, Is.True);
        Assert.That(after.IsRegistrationOpen, Is.True, "registration stays open, the camp is just full");
        Assert.That(after.TotalApplications, Is.Null);
    }

    [Test]
    public async Task ConcurrentSubmits_WithoutWaitlist_NeverOverfillTheCamp()
    {
        const int capacity = 2;
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => { c.Capacity = capacity; c.AllowWaitlist = false; });

        var drafts = new List<(ApiSession Parent, Guid ApplicationId)>();
        for (var i = 0; i < 6; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            drafts.Add((parent, await parent.CreateFilledDraftAsync(campId)));
        }

        var responses = await Task.WhenAll(drafts.Select(d => d.Parent.SubmitResponseAsync(d.ApplicationId)));

        Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.OK), Is.EqualTo(capacity));
        Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest), Is.EqualTo(drafts.Count - capacity));
    }

    // D-128: the same race with the waitlist on. The last place still goes to exactly one submission (the camp lock decides, as before) and every
    // other one is taken as a waiting application, none is lost and none overfills the camp.
    [Test]
    public async Task ConcurrentSubmits_ForTheLastPlace_OnlyOneGetsItAndTheOthersWait()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 1);

        var drafts = new List<(ApiSession Parent, Guid ApplicationId)>();
        for (var i = 0; i < 6; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            drafts.Add((parent, await parent.CreateFilledDraftAsync(campId)));
        }

        var responses = await Task.WhenAll(drafts.Select(d => d.Parent.SubmitResponseAsync(d.ApplicationId)));

        Assert.That(responses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.OK));
        var statuses = new List<ApplicationStatus>();
        foreach (var response in responses)
        {
            statuses.Add((await response.Content.ReadFromJsonAsync<SubmitApplicationResponse>())!.Status);
        }
        Assert.That(statuses.Count(s => s == ApplicationStatus.New), Is.EqualTo(1), "one place, one application that holds it");
        Assert.That(statuses.Count(s => s == ApplicationStatus.Waitlisted), Is.EqualTo(drafts.Count - 1));

        var detail = await organizer.Client.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}");
        Assert.That(detail!.TotalApplications, Is.EqualTo(1), "a waiting application holds no place");
        Assert.That(detail.WaitlistCount, Is.EqualTo(drafts.Count - 1));
        Assert.That(detail.IsFull, Is.True);
    }

    // D-128: waiting applications take no place, so they never block a place that frees up and the camp is never full of them.
    [Test]
    public async Task WaitlistedApplication_HoldsNoPlace_AndTheCampStaysFullForNewcomers()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 1);
        await (await _factory.RegisterParentAsync()).SubmitNewApplicationAsync(campId);

        var waiting = await _factory.RegisterParentAsync();
        var waitingId = await waiting.CreateFilledDraftAsync(campId);
        var submit = await waiting.SubmitResponseAsync(waitingId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
        var body = await submit.Content.ReadFromJsonAsync<SubmitApplicationResponse>();
        Assert.That(body!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        var anonymous = _factory.CreateClient();
        var detail = await anonymous.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}");
        Assert.That(detail!.IsFull, Is.True);
        Assert.That(detail.AllowWaitlist, Is.True);
    }

    [Test]
    public async Task OpenDraftsPerParentAndCamp_AreLimited()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 100);
        var parent = await _factory.RegisterParentAsync();

        for (var i = 0; i < 10; i++)
        {
            await parent.CreateDraftAsync(campId);
        }
        var overLimit = await parent.CreateDraftResponseAsync(campId);

        Assert.That(overLimit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await overLimit.ErrorAsync(), Does.Contain("rozpracovaných"));
    }

    [Test]
    public async Task CampWithOnlyDrafts_CanBeDeleted_AndOrphanedDraftCannotBeSubmitted()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var draftId = await parent.CreateFilledDraftAsync(campId);

        var delete = await organizer.Client.DeleteAsync($"/api/camps/{campId}");
        Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await delete.Content.ReadAsStringAsync());

        var submit = await parent.SubmitResponseAsync(draftId);
        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task CampWithSubmittedApplication_CannotBeDeleted()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        await (await _factory.RegisterParentAsync()).SubmitNewApplicationAsync(campId);

        var delete = await organizer.Client.DeleteAsync($"/api/camps/{campId}");

        Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }
}
