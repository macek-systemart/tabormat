using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

/// <summary>The consent texts of the organizer over HTTP: an empty default, versions per text, validation and who may read and write them.</summary>
public class OrganizerConsentTextsTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string Url(ApiSession organizer) => $"/api/organizers/{organizer.OrganizerId}/consent-texts";

    [Test]
    public async Task Get_NewOrganizer_HasNoTextsAndIsNotComplete()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var texts = await organizer.Client.GetFromJsonAsync<OrganizerConsentTextsResponse>(Url(organizer));

        Assert.Multiple(() =>
        {
            Assert.That(texts!.DataProcessingText + texts.PrivacyPolicyConsentText + texts.SelfDepartureText, Is.Empty);
            Assert.That(texts.DataProcessingVersion + texts.PrivacyPolicyConsentVersion + texts.SelfDepartureVersion, Is.Zero);
            Assert.That(texts.UpdatedAt, Is.Null);
            Assert.That(texts.IsComplete, Is.False);
        });
    }

    [Test]
    public async Task Put_SavesTheTexts_AndAChangedTextAloneGetsTheNextVersion()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.SetConsentTextsAsync();

        var changed = await organizer.Client.PutAsJsonAsync(Url(organizer), new UpdateOrganizerConsentTextsRequest
        {
            DataProcessingText = CampFlow.ConsentTexts.DataProcessingText,
            PrivacyPolicyConsentText = "Ukázkový text potvrzení zásad, nové znění (IT).",
            SelfDepartureText = CampFlow.ConsentTexts.SelfDepartureText,
        });
        var texts = (await changed.Content.ReadFromJsonAsync<OrganizerConsentTextsResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((texts.DataProcessingVersion, texts.PrivacyPolicyConsentVersion, texts.SelfDepartureVersion), Is.EqualTo((1, 2, 1)));
            Assert.That(texts.PrivacyPolicyConsentText, Is.EqualTo("Ukázkový text potvrzení zásad, nové znění (IT)."));
            Assert.That(texts.IsComplete, Is.True);
        });
    }

    [Test]
    public async Task Put_ShortText_Is400WithTheReason()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PutAsJsonAsync(Url(organizer), new UpdateOrganizerConsentTextsRequest
        {
            DataProcessingText = "krátký",
            PrivacyPolicyConsentText = CampFlow.ConsentTexts.PrivacyPolicyConsentText,
            SelfDepartureText = CampFlow.ConsentTexts.SelfDepartureText,
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Text souhlasu se zpracováním osobních údajů musí mít alespoň 10 znaků."));
    }

    [Test]
    public async Task ForeignOrganizer_IsRefused_AnonymousIs401_AdminReadsButDoesNotWrite()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var foreign = await _factory.RegisterOrganizerAsync();
        var admin = await _factory.LoginAdminAsync();
        using var anonymous = _factory.CreateClient();

        var foreignGet = await foreign.Client.GetAsync(Url(owner));
        var foreignPut = await foreign.Client.PutAsJsonAsync(Url(owner), CampFlow.ConsentTexts);
        var anonymousGet = await anonymous.GetAsync(Url(owner));
        var adminGet = await admin.Client.GetAsync(Url(owner));
        var adminPut = await admin.Client.PutAsJsonAsync(Url(owner), CampFlow.ConsentTexts);

        Assert.That(
            (foreignGet.StatusCode, foreignPut.StatusCode, anonymousGet.StatusCode, adminGet.StatusCode, adminPut.StatusCode),
            Is.EqualTo((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized, HttpStatusCode.OK, HttpStatusCode.Forbidden)));
        var texts = await owner.Client.GetFromJsonAsync<OrganizerConsentTextsResponse>(Url(owner));
        Assert.That(texts!.IsComplete, Is.False, "nobody but the owner saved anything");
    }
}
