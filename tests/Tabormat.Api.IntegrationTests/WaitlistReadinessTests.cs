using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// A substitute and what W7 reads (D-127, the merge of W7 with W3; B-431, B-432, B-456): an application on the waitlist holds no place and lacks nothing, so the readiness does not apply to it, it is
/// in no count of the event and the parent's list shows his place in the line, not a count of missing items; the information for parents of the event is not read by a substitute. When the
/// substitute takes an offered place the application is new again and everything applies to it. A full event is one with capacity 1 whose only place is held by an application.
/// </summary>
public class WaitlistReadinessTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record FullEvent(ApiSession Organizer, Guid CampId, ApiSession Holder, Guid HolderApplicationId, ApiSession Substitute, Guid SubstituteApplicationId);

    /// <summary>An open event of one place, the place held by one parent, a second parent waiting as a substitute and a required document asked for afterwards.</summary>
    private async Task<FullEvent> FullEventWithASubstituteAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c =>
        {
            c.Capacity = 1;
            c.AllowWaitlist = true;
        });
        var holder = await _factory.RegisterParentAsync();
        var holderApplicationId = await holder.SubmitNewApplicationAsync(campId);
        var substitute = await _factory.RegisterParentAsync();
        var substituteApplicationId = await substitute.CreateFilledDraftAsync(campId);
        var submit = await substitute.SubmitResponseAsync(substituteApplicationId);
        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
        Assert.That((await submit.Content.ReadFromJsonAsync<SubmitApplicationResponse>())!.Status, Is.EqualTo(ApplicationStatus.Waitlisted), "the application was to wait");
        // The requirement comes after both submits: a submit refuses a missing required document, so a missing one is what an application submitted earlier lacks.
        await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: true, name: "Posudek lékaře");
        return new FullEvent(organizer, campId, holder, holderApplicationId, substitute, substituteApplicationId);
    }

    private static async Task<T> GetAsync<T>(ApiSession session, string url)
    {
        var response = await session.Client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Test]
    public async Task ASubstitute_LacksNothing_ItsReadinessDoesNotApply_AndItIsInNoCountOfTheEvent()
    {
        var full = await FullEventWithASubstituteAsync();

        var readiness = await GetAsync<ApplicationReadinessResponse>(full.Substitute, $"/api/applications/{full.SubstituteApplicationId}/readiness");
        var ofTheEvent = await GetAsync<CampReadinessResponse>(full.Organizer, $"/api/camps/{full.CampId}/readiness?pageSize=50");

        Assert.Multiple(() =>
        {
            Assert.That(readiness.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(readiness.IsApplicable, Is.False);
            Assert.That(readiness.IsReady, Is.False, "a substitute is not a ready application");
            Assert.That(readiness.MissingCount, Is.Zero, "and not an incomplete one");
            Assert.That(readiness.Items, Is.Empty);
            Assert.That(ofTheEvent.ApplicableCount, Is.EqualTo(1), "only the holder of the place");
            Assert.That(ofTheEvent.ApplicableStatusCounts.Select(c => c.Status), Does.Not.Contain(ApplicationStatus.Waitlisted));
            Assert.That(ofTheEvent.Rows.Items.Select(r => r.ApplicationId), Does.Not.Contain(full.SubstituteApplicationId), "the table of what is missing never lists a substitute");
        });
    }

    [Test]
    public async Task TheListOfASubstitute_SaysHisPlaceInTheLine_AndCountsNothingMissing()
    {
        var full = await FullEventWithASubstituteAsync();

        var list = await GetAsync<PaginatedResponse<ParentApplicationListItemResponse>>(full.Substitute, "/api/parents/me/applications");

        var item = list.Items.Single(i => i.ApplicationId == full.SubstituteApplicationId);
        Assert.Multiple(() =>
        {
            Assert.That(item.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(item.WaitlistPosition, Is.EqualTo(1));
            Assert.That(item.ReadinessMissingCount, Is.Null, "the label never says \"Vše hotovo\" about an application nobody counted");
        });
    }

    [Test]
    public async Task ASubstitute_DoesNotReadTheInformationForParents_UntilHeTakesThePlace_ButTheHolderDoes()
    {
        var full = await FullEventWithASubstituteAsync();
        var text = $"Pláštěnka {Guid.NewGuid():N}";
        var put = await full.Organizer.Client.PutAsJsonAsync($"/api/camps/{full.CampId}/parent-info", new { html = $"<p>{text}</p>" });
        Assert.That(put.StatusCode, Is.EqualTo(HttpStatusCode.OK), await put.Content.ReadAsStringAsync());

        var holder = await full.Holder.Client.GetAsync($"/api/camps/{full.CampId}/parent-info");
        var substitute = await full.Substitute.Client.GetAsync($"/api/camps/{full.CampId}/parent-info");

        Assert.Multiple(async () =>
        {
            Assert.That(holder.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await holder.Content.ReadAsStringAsync(), Does.Contain(text));
            Assert.That(substitute.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the instructions where to come are not for somebody who may not come (B-431)");
        });
    }

    [Test]
    public async Task ASubstituteWhoTakesTheOfferedPlace_IsNewAgain_AndTheReadinessAppliesToHim()
    {
        var full = await FullEventWithASubstituteAsync();
        var gaveUp = await full.Holder.Client.PostAsync($"/api/applications/{full.HolderApplicationId}/cancel", null);
        Assert.That(gaveUp.StatusCode, Is.EqualTo(HttpStatusCode.OK), await gaveUp.Content.ReadAsStringAsync());
        var offer = await full.Organizer.Client.PostAsync($"/api/applications/{full.SubstituteApplicationId}/waitlist-offer", null);
        Assert.That(offer.StatusCode, Is.EqualTo(HttpStatusCode.Created), await offer.Content.ReadAsStringAsync());
        var before = await GetAsync<ApplicationReadinessResponse>(full.Substitute, $"/api/applications/{full.SubstituteApplicationId}/readiness");

        var accepted = await full.Substitute.Client.PostAsync($"/api/applications/{full.SubstituteApplicationId}/waitlist-offer/accept", null);
        Assert.That(accepted.StatusCode, Is.EqualTo(HttpStatusCode.OK), await accepted.Content.ReadAsStringAsync());
        var after = await GetAsync<ApplicationReadinessResponse>(full.Substitute, $"/api/applications/{full.SubstituteApplicationId}/readiness");

        Assert.Multiple(() =>
        {
            Assert.That(before.IsApplicable, Is.False, "an open offer is still not a place he has taken");
            Assert.That(after.Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(after.IsApplicable, Is.True);
            Assert.That(after.Items.Select(i => i.Kind), Does.Contain(ReadinessItemKind.DocumentMissing), "now he lacks the posudek like anybody");
        });
    }
}
