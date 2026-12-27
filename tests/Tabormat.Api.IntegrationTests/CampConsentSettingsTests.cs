using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Shared.Enums.ApplicationFieldMode;

namespace Tabormat.Api.IntegrationTests;

public class CampConsentSettingsTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string Library(ApiSession organizer) => $"/api/organizers/{organizer.OrganizerId}/consent-library";
    private static string Consents(Guid id) => $"/api/applications/{id}/consents";
    private static CreateConsentRevisionRequest Revision(string wording, Guid? previous = null) => new()
    {
        PreviousRevisionId = previous, Name = "Storno", Description = "Souhlasím se stornem.", Text = wording,
    };

    private static async Task<ConsentRevisionResponse> PublishAsync(ApiSession organizer, string wording, Guid? previous = null)
    {
        var response = await organizer.Client.PostAsJsonAsync(Library(organizer), Revision(wording, previous));
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "publish consent");
        return (await response.Content.ReadFromJsonAsync<ConsentRevisionResponse>())!;
    }

    private static CampConsentSettings OnlyCustom(Guid id, ApplicationFieldMode mode) => new()
    {
        DataProcessing = Hidden, PrivacyPolicy = Hidden, Terms = Hidden, Custom = [new(id, mode)],
    };

    private static async Task<HttpResponseMessage> UpdateAsync(ApiSession organizer, Guid campId, CampConsentSettings? patch,
        string? text = null, bool? legacyToggle = null)
    {
        var camp = (await organizer.Client.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}"))!;
        return await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", new UpdateCampRequest
        {
            Name = "Upravená akce", StartDate = camp.StartDate, EndDate = camp.EndDate, Capacity = camp.Capacity, Price = camp.Price,
            ConsentSettings = patch, TermsText = text, TermsEnabled = legacyToggle,
        });
    }

    private static async Task<CampPrivacyInfoResponse> InfoAsync(ApiSession session, Guid camp) =>
        (await session.Client.GetFromJsonAsync<CampPrivacyInfoResponse>($"/api/camps/{camp}/privacy-policy"))!;

    [Test]
    public async Task RevisionsArePinnedPerEventAndCannotBeForkedOrSelectedAcrossOrganizations()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var other = await _factory.RegisterReadyOrganizerAsync();
        var first = await PublishAsync(owner, "První ukázkové znění.");
        var a = await owner.CreateOpenCampAsync(c => c.ConsentSettings = OnlyCustom(first.RevisionId, Required));
        var second = await PublishAsync(owner, "Druhé ukázkové znění.", first.RevisionId);
        var b = await owner.CreateOpenCampAsync(c => c.ConsentSettings = OnlyCustom(second.RevisionId, Optional));
        var library = await owner.Client.GetFromJsonAsync<List<ConsentRevisionResponse>>(Library(owner));
        Assert.That(library, Is.EquivalentTo(new[] { first, second }));
        Assert.That((second.TemplateId, second.Version), Is.EqualTo((first.TemplateId, 2)));
        Assert.That((await owner.Client.PostAsJsonAsync(Library(owner), Revision("Souběžná změna.", first.RevisionId))).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await other.Client.PostAsJsonAsync(Library(other), Revision("Cizí předloha.", first.RevisionId))).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        var foreignCamp = await other.CreateOpenCampAsync();
        Assert.That((await UpdateAsync(other, foreignCamp, OnlyCustom(first.RevisionId, Required))).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await UpdateAsync(owner, a, new() { Custom = [new(first.RevisionId, Required), new(second.RevisionId, Optional)] })).StatusCode,
            Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await InfoAsync(owner, a)).Definitions.Single().Text, Is.EqualTo(first.Text));
        Assert.That((await InfoAsync(owner, b)).Definitions.Single().Text, Is.EqualTo(second.Text));

        var parent = await _factory.RegisterParentAsync();
        var draft = await parent.CreateDraftAsync(a);
        var request = await parent.Client.ConsentRequestAsync(a);
        request.CustomAnswers.Clear();
        Assert.That((await parent.Client.PutAsJsonAsync(Consents(draft), request)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        request.CustomAnswers[second.RevisionId.ToString()] = true;
        Assert.That((await parent.Client.PutAsJsonAsync(Consents(draft), request)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.Client.GetFromJsonAsync<GetConsentsResponse>(Consents(draft)))!.Answers, Is.Empty);
    }

    [Test]
    public async Task CompletionKeepsRefusalsAndWordingOfEachSubmissionAndApprovalIgnoresLaterChanges()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var first = await PublishAsync(owner, "První ukázkové znění.");
        var camp = await owner.CreateOpenCampAsync(c => c.ConsentSettings = OnlyCustom(first.RevisionId, Optional));
        var id = await parent.CreateFilledDraftAsync(camp);
        var refusal = await parent.Client.ConsentRequestAsync(camp);
        refusal.CustomAnswers[first.RevisionId.ToString()] = false;
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync(Consents(id), refusal), HttpStatusCode.OK, "optional refusal");
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(id), HttpStatusCode.OK, "submit");
        await CampFlow.EnsureAsync(await owner.SetStatusResponseAsync(id, ApplicationStatus.PendingCompletion), HttpStatusCode.OK, "completion");
        var second = await PublishAsync(owner, "Druhé ukázkové znění.", first.RevisionId);
        await CampFlow.EnsureAsync(await UpdateAsync(owner, camp, OnlyCustom(second.RevisionId, Required)), HttpStatusCode.OK, "change selection");
        Assert.That((await parent.SubmitResponseAsync(id)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.Client.PutAsJsonAsync(Consents(id), refusal)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var current = await parent.Client.ConsentRequestAsync(camp);
        current.CustomAnswers[second.RevisionId.ToString()] = false;
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync(Consents(id), current), HttpStatusCode.OK, "save draft");
        Assert.That((await parent.SubmitResponseAsync(id)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        await parent.PutConsentsAsync(id);
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(id), HttpStatusCode.OK, "resubmit");
        await CampFlow.EnsureAsync(await UpdateAsync(owner, camp, new() { Terms = Required }, "Nové podmínky."), HttpStatusCode.OK, "new terms");
        await CampFlow.EnsureAsync(await owner.SetStatusResponseAsync(id, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        foreach (var actor in new[] { parent, owner })
        {
            var history = (await actor.Client.GetFromJsonAsync<GetConsentsResponse>(Consents(id)))!.Submissions;
            Assert.That(history, Has.Count.EqualTo(2));
            Assert.That(history.Select(s => s.SubmittedBy), Is.All.EqualTo(parent.UserId));
            Assert.That(history.Select(s => s.Answers.Single().Definition.Text), Is.EqualTo(new[] { first.Text, second.Text }));
            Assert.That(history.Select(s => s.Answers.Single().Accepted), Is.EqualTo(new[] { false, true }));
            Assert.That(history[0].Answers.Single().AcceptedAt, Is.Null);
            Assert.That(history[1].Answers.Single().AcceptedAt, Is.Not.Null);
        }
        var form = await parent.Client.GetFromJsonAsync<ParentApplicationFormResponse>($"/api/applications/{id}/parent-form");
        Assert.That(form!.Sections.SelectMany(s => s.Fields).Select(f => f.Value), Is.SupersetOf(new[] { first.Text, second.Text }));
        var csv = await owner.Client.GetStringAsync($"/api/camps/{camp}/participants/export");
        Assert.That(csv, Does.Contain("Storno: Ano").And.Contain("verze 2").And.Not.Contain("Nové podmínky"));
    }

    [Test]
    public async Task APartialUpdateKeepsSelectionsAndAStaleClientCannotAcceptUnseenTermsOrModes()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var first = await PublishAsync(owner, "První ukázkové znění.");
        var camp = await owner.CreateOpenCampAsync(c =>
        {
            c.ConsentSettings = OnlyCustom(first.RevisionId, Required);
            c.ConsentSettings.Terms = Optional;
            c.TermsText = "Podmínky A";
        });
        var draft = await parent.CreateFilledDraftAsync(camp);
        var before = await parent.Client.ConsentRequestAsync(camp);
        await CampFlow.EnsureAsync(await UpdateAsync(owner, camp, null, legacyToggle: false), HttpStatusCode.OK, "old PUT");
        Assert.That((await InfoAsync(parent, camp)).ConsentFingerprint, Is.EqualTo(before.ConsentFingerprint));
        await CampFlow.EnsureAsync(await UpdateAsync(owner, camp, new() { Terms = Required }), HttpStatusCode.OK, "new mode");
        Assert.That((await parent.Client.PutAsJsonAsync(Consents(draft), before)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.SubmitResponseAsync(draft)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        await parent.PutConsentsAsync(draft);
        var seen = await parent.Client.ConsentRequestAsync(camp);
        await CampFlow.EnsureAsync(await UpdateAsync(owner, camp, new() { Terms = Required }, "Podmínky B"), HttpStatusCode.OK, "new wording");
        Assert.That((await parent.Client.PutAsJsonAsync(Consents(draft), seen)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.SubmitResponseAsync(draft)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var saved = await parent.Client.GetFromJsonAsync<GetConsentsResponse>(Consents(draft));
        Assert.That(saved!.CampTermsSnapshot, Is.EqualTo("Podmínky A"));
        Assert.That(saved.Answers.Select(a => a.Definition.Key), Is.EquivalentTo(new[] { ConsentKeys.Terms, first.RevisionId.ToString() }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task EmptyConsentSetDoesNotBypassTheRequiredParentNoteOrRequireUnrelatedWording(bool noteRequired)
    {
        var owner = await _factory.RegisterOrganizerAsync();
        await owner.SetPrivacyPolicyAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await owner.CreateOpenCampAsync(c =>
        {
            c.FieldSettings = new() { [ApplicationFieldCatalog.ParentNote] = noteRequired ? Required : Hidden };
            c.ConsentSettings = new() { DataProcessing = Hidden, PrivacyPolicy = Hidden, Terms = Hidden };
        });
        Assert.That((await UpdateAsync(owner, camp, new() { DataProcessing = Optional })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var info = await InfoAsync(parent, camp);
        Assert.That(info.ConsentFingerprint, Is.Not.Empty);
        Assert.That(info.Definitions, Is.Empty);
        var draft = await parent.CreateDraftAsync(camp);
        await parent.PutChildAsync(draft);
        await parent.PutGuardianAsync(draft);
        if (noteRequired)
        {
            Assert.That((await parent.SubmitResponseAsync(draft)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var note = new UpsertConsentsRequest { ConsentFingerprint = info.ConsentFingerprint, ParentNote = "Dorazíme o něco později." };
            await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync(Consents(draft), note), HttpStatusCode.OK, "note");
        }
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(draft), HttpStatusCode.OK, "submit without consents");
        await owner.SetConsentTextsAsync(new() { DataProcessingText = "Ukázkové potvrzení zpracování." });
        await CampFlow.EnsureAsync(await UpdateAsync(owner, camp, new() { DataProcessing = Required }), HttpStatusCode.OK, "only one active text");
        await CampFlow.EnsureAsync(await owner.SetStatusResponseAsync(draft, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        var given = await parent.Client.GetFromJsonAsync<GetConsentsResponse>(Consents(draft));
        Assert.That(given!.Submissions.Single().Answers, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AConcurrentChangeIsCheckedAfterTheWriterCommits(bool submit)
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await owner.CreateOpenCampAsync(c => { c.TermsEnabled = true; c.TermsText = "Podmínky A"; });
        var draft = await parent.CreateFilledDraftAsync(camp);
        var shown = await parent.Client.ConsentRequestAsync(camp);
        await _factory.WithDbAsync(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            if (submit)
                await db.Camps.Where(c => c.Id == camp).ExecuteUpdateAsync(set => set.SetProperty(c => c.TermsText, "Podmínky B"));
            else
                await db.OrganizerConsentTexts.Where(t => t.OrganizerId == owner.OrganizerId)
                    .ExecuteUpdateAsync(set => set.SetProperty(t => t.DataProcessingText, "Souběžně změněné znění."));
            var pending = submit ? parent.SubmitResponseAsync(draft) : parent.Client.PutAsJsonAsync(Consents(draft), shown);
            var blocked = await db.IsBlockingRequestAsync(pending);
            await tx.CommitAsync();
            var response = await pending;
            Assert.That(blocked, Is.True, "the parent must wait for the wording under edit");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
        var saved = await parent.Client.GetFromJsonAsync<GetConsentsResponse>(Consents(draft));
        Assert.That(saved!.ConsentFingerprint, Is.EqualTo(shown.ConsentFingerprint));
        Assert.That(saved.Submissions, Is.Empty);
    }

    [Test]
    public async Task APreUpgradeSubmissionNeverInheritsTodaysTerms()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await owner.CreateOpenCampAsync();
        var id = await parent.SubmitNewApplicationAsync(camp);
        await _factory.WithDbAsync(async db =>
        {
            var old = await db.ApplicationConsents.SingleAsync(c => c.ApplicationId == id);
            old.Evidence = null;
            await db.SaveChangesAsync();
        });
        var originalPolicy = (await InfoAsync(parent, camp)).OrganizerPrivacyPolicyContent;
        await CampFlow.EnsureAsync(await owner.Client.PutAsJsonAsync($"/api/organizers/{owner.OrganizerId}/privacy-policy",
            new UpdateOrganizerPrivacyPolicyRequest { Content = new string('B', 150) }), HttpStatusCode.OK, "new policy");
        await CampFlow.EnsureAsync(await UpdateAsync(owner, camp, new() { Terms = Required }, "Podmínky až dnes."), HttpStatusCode.OK, "new terms");
        await CampFlow.EnsureAsync(await owner.SetStatusResponseAsync(id, ApplicationStatus.Approved), HttpStatusCode.OK, "legacy approval");
        var history = (await parent.Client.GetFromJsonAsync<GetConsentsResponse>(Consents(id)))!.Submissions.Single();
        Assert.That(history.IsLegacy, Is.True);
        Assert.That(history.SubmittedBy, Is.Null);
        Assert.That(history.Answers.Select(a => a.Definition.Key), Does.Not.Contain(ConsentKeys.Terms));
        Assert.That(history.Answers.Single(a => a.Definition.Key == ConsentKeys.PrivacyPolicy).Definition.Text, Is.EqualTo(originalPolicy));
        var form = await parent.Client.GetFromJsonAsync<ParentApplicationFormResponse>($"/api/applications/{id}/parent-form");
        Assert.That(form!.Sections.SelectMany(s => s.Fields).Select(f => f.Value), Does.Contain(originalPolicy));
    }
}
