using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The parent confirms the organizer's own consent texts (Tabormat ships no wording): the wizard reads them with the policy, the consent keeps
/// the version and the wording it was given to, and a changed text must be confirmed again before the application is sent.
/// </summary>
public class ConsentSnapshotsTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static UpdateOrganizerConsentTextsRequest ChangedDataProcessing(string text) => new()
    {
        DataProcessingText = text,
        PrivacyPolicyConsentText = CampFlow.ConsentTexts.PrivacyPolicyConsentText,
        SelfDepartureText = CampFlow.ConsentTexts.SelfDepartureText,
    };

    [Test]
    public async Task TheCampPrivacyInformation_CarriesTheOrganizersConsentTextsAndVersions()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();

        var privacy = await _factory.CreateClient().GetFromJsonAsync<CampPrivacyInfoResponse>($"/api/camps/{campId}/privacy-policy");

        Assert.Multiple(() =>
        {
            Assert.That(privacy!.DataProcessingText, Is.EqualTo(CampFlow.ConsentTexts.DataProcessingText));
            Assert.That(privacy.DataProcessingVersion, Is.EqualTo(1));
            Assert.That(privacy.PrivacyPolicyConsentText, Is.EqualTo(CampFlow.ConsentTexts.PrivacyPolicyConsentText));
            Assert.That(privacy.PrivacyPolicyConsentTextVersion, Is.EqualTo(1));
        });
    }

    // The key promise: a later change of the organizer's text does not rewrite what the parent agreed to.
    [Test]
    public async Task ASentApplication_KeepsTheWordingItWasSentWith_WhenTheOrganizerChangesItsText()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        await organizer.SetConsentTextsAsync(ChangedDataProcessing("Ukázkový text souhlasu se zpracováním, nové znění (IT) – není právní vzor."));
        var consents = await organizer.Client.GetFromJsonAsync<GetConsentsResponse>($"/api/applications/{applicationId}/consents");

        Assert.Multiple(() =>
        {
            Assert.That(consents!.DataProcessingConsentVersion, Is.EqualTo(1));
            Assert.That(consents.DataProcessingConsentText, Is.EqualTo(CampFlow.ConsentTexts.DataProcessingText));
            Assert.That(consents.OrganizerPrivacyPolicyConsentTextVersion, Is.EqualTo(1));
            Assert.That(consents.OrganizerPrivacyPolicyConsentText, Is.EqualTo(CampFlow.ConsentTexts.PrivacyPolicyConsentText));
        });
    }

    [Test]
    public async Task AChangedText_MustBeConfirmedAgain_BeforeTheApplicationIsSent()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var previous = await parent.Client.ConsentRequestAsync(campId);
        const string newWording = "Ukázkový text souhlasu se zpracováním, verze 2 (IT) – není právní vzor.";
        await organizer.SetConsentTextsAsync(ChangedDataProcessing(newWording));

        var stale = await parent.SubmitResponseAsync(applicationId);
        var staleConsent = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/consents", new UpsertConsentsRequest
        {
            ConsentFingerprint = previous.ConsentFingerprint, DataProcessingConsent = true, OrganizerPrivacyPolicyConsent = true,
            OrganizerPrivacyPolicyVersion = 1, DataProcessingVersion = 1, PrivacyPolicyConsentTextVersion = 1,
        });

        const string changed = "Texty souhlasů pořadatele se mezitím změnily. Načtěte stránku znovu a potvrďte souhlasy v aktuálním znění.";
        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await stale.ErrorAsync(), Is.EqualTo(changed));
        Assert.That(staleConsent.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await staleConsent.ErrorAsync(), Is.EqualTo(changed));

        var current = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/consents", new UpsertConsentsRequest
        {
            ConsentFingerprint = (await parent.Client.ConsentRequestAsync(campId)).ConsentFingerprint,
            DataProcessingConsent = true, OrganizerPrivacyPolicyConsent = true,
            OrganizerPrivacyPolicyVersion = 1, DataProcessingVersion = 2, PrivacyPolicyConsentTextVersion = 1,
        });
        await CampFlow.EnsureAsync(current, HttpStatusCode.OK, "consents to the current texts");
        var given = (await current.Content.ReadFromJsonAsync<UpsertConsentsResponse>())!;
        Assert.That((given.DataProcessingConsentVersion, given.DataProcessingConsentText), Is.EqualTo((2, newWording)));
        var resubmit = await parent.SubmitResponseAsync(applicationId);
        Assert.That(resubmit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resubmit.Content.ReadAsStringAsync());
    }

    // A registration opened before the consent texts existed (an upgraded instance): nobody can consent or send until the organizer writes them.
    [Test]
    public async Task WithoutTheOrganizersTexts_TheParentCannotConsentNorSend()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        await _factory.WithDbAsync(async db =>
        {
            db.OrganizerConsentTexts.RemoveRange(db.OrganizerConsentTexts.Where(t => t.OrganizerId == organizer.OrganizerId));
            await db.SaveChangesAsync();
        });

        var privacy = await _factory.CreateClient().GetFromJsonAsync<CampPrivacyInfoResponse>($"/api/camps/{campId}/privacy-policy");
        var consent = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/consents", new UpsertConsentsRequest
        {
            DataProcessingConsent = true, CampTermsConsent = true, OrganizerPrivacyPolicyConsent = true, OrganizerPrivacyPolicyVersion = 1,
        });
        var submit = await parent.SubmitResponseAsync(applicationId);

        const string missing = "Pořadatel zatím nevyplnil texty souhlasů, přihlášku proto nelze odeslat.";
        var (consentError, submitError) = (await consent.ErrorAsync(), await submit.ErrorAsync());
        Assert.Multiple(() =>
        {
            Assert.That(privacy!.DataProcessingText, Is.Null);
            Assert.That((consent.StatusCode, consentError), Is.EqualTo((HttpStatusCode.BadRequest, missing)));
            Assert.That((submit.StatusCode, submitError), Is.EqualTo((HttpStatusCode.BadRequest, missing)));
        });
    }
}
