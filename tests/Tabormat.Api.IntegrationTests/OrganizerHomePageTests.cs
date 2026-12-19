using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// The settings of the home page of an organizer (GET and PUT api/organizers/{id}/home-page): the switch of the single event mode and the text for the time there is
// no event. Who may call it is in the authorization matrix and the demo refusal in DemoGuardTests; here the behaviour of the endpoint: the round trip, the text
// that is trimmed and may be empty, the limit of its length, and that a refused or an ordinary save leaves the profile as it was.
public class OrganizerHomePageTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string Url(ApiSession organizer) => $"/api/organizers/{organizer.OrganizerId}/home-page";

    private static Task<HttpResponseMessage> PutAsync(ApiSession organizer, bool mode, string? text) =>
        organizer.Client.PutAsJsonAsync(Url(organizer), new HomePageSettingsRequest { SingleEventMode = mode, NoEventText = text });

    private static async Task<HomePageSettingsResponse> GetAsync(ApiSession organizer) =>
        (await organizer.Client.GetFromJsonAsync<HomePageSettingsResponse>(Url(organizer)))!;

    [Test]
    public async Task ANewOrganizer_HasTheModeOff_AndNoText()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var settings = await GetAsync(organizer);

        Assert.That((settings.SingleEventMode, settings.NoEventText), Is.EqualTo((false, (string?)null)));
    }

    [Test]
    public async Task TheSettings_AreSavedAndReadBack()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var saved = await PutAsync(organizer, true, "Přihlášky otevřeme v lednu.");
        var settings = await GetAsync(organizer);

        Assert.Multiple(async () =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await saved.Content.ReadAsStringAsync());
            Assert.That((await saved.Content.ReadFromJsonAsync<HomePageSettingsResponse>())!.NoEventText, Is.EqualTo("Přihlášky otevřeme v lednu."));
            Assert.That((settings.SingleEventMode, settings.NoEventText), Is.EqualTo((true, (string?)"Přihlášky otevřeme v lednu.")));
        });
    }

    [Test]
    public async Task TheText_IsTrimmed_AnEmptyOneIsNone_AndTheModeCanBeSwitchedOffAgain()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        await PutAsync(organizer, true, "  Odstavec jedna.\n\nOdstavec dvě.  \n");
        var trimmed = await GetAsync(organizer);
        await PutAsync(organizer, true, " \n ");
        var empty = await GetAsync(organizer);
        await PutAsync(organizer, false, null);
        var off = await GetAsync(organizer);

        Assert.Multiple(() =>
        {
            Assert.That(trimmed.NoEventText, Is.EqualTo("Odstavec jedna.\n\nOdstavec dvě."));
            Assert.That((empty.SingleEventMode, empty.NoEventText), Is.EqualTo((true, (string?)null)));
            Assert.That((off.SingleEventMode, off.NoEventText), Is.EqualTo((false, (string?)null)));
        });
    }

    [Test]
    public async Task ATextOfTheLimit_IsSaved_ALongerOneIsRefusedInCzech_AndNothingChanges()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var atTheLimit = new string('a', SingleEventHome.NoEventTextMaxLength);

        var accepted = await PutAsync(organizer, true, atTheLimit);
        var refused = await PutAsync(organizer, false, atTheLimit + "b");
        var settings = await GetAsync(organizer);

        Assert.Multiple(async () =>
        {
            Assert.That(accepted.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await refused.ErrorAsync(), Is.EqualTo("Text je příliš dlouhý, nejvýš 2 000 znaků."));
            Assert.That((settings.SingleEventMode, settings.NoEventText), Is.EqualTo((true, (string?)atTheLimit)), "the refused save changed nothing");
        });
    }

    [Test]
    public async Task TheSettings_AreNotPartOfTheProfile_AndTheSaveLeavesTheProfileAlone()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var before = (await organizer.Client.GetFromJsonAsync<OrganizerProfileResponse>($"/api/organizers/{organizer.OrganizerId}"))!;

        await PutAsync(organizer, true, "Text.");
        var after = (await organizer.Client.GetFromJsonAsync<OrganizerProfileResponse>($"/api/organizers/{organizer.OrganizerId}"))!;

        Assert.Multiple(() =>
        {
            Assert.That(after.OrganizationName, Is.EqualTo(before.OrganizationName));
            Assert.That(after.Website, Is.EqualTo(before.Website));
            Assert.That(after.ContactEmail, Is.EqualTo(before.ContactEmail));
            Assert.That(after.BrandColor, Is.EqualTo(before.BrandColor));
        });
    }

    [Test]
    public async Task AProfileSave_KeepsTheSettingsOfTheHomePage()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await PutAsync(organizer, true, "Text.");
        var profile = (await organizer.Client.GetFromJsonAsync<OrganizerProfileResponse>($"/api/organizers/{organizer.OrganizerId}"))!;

        var saved = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizer.OrganizerId}", new UpdateOrganizerRequest
        {
            OrganizationName = "Přejmenovaná organizace z.s.",
            ShortName = profile.ShortName,
            Website = "https://orlici.example/",
            ContactEmail = profile.ContactEmail,
            ContactPhone = profile.ContactPhone,
            BrandColor = profile.BrandColor,
        });
        var settings = await GetAsync(organizer);

        Assert.Multiple(async () =>
        {
            Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await saved.Content.ReadAsStringAsync());
            Assert.That((settings.SingleEventMode, settings.NoEventText), Is.EqualTo((true, (string?)"Text.")));
        });
    }

    [Test]
    public async Task AnUnknownOrganizer_IsNotFound()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync($"/api/organizers/{Guid.NewGuid()}/home-page");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task AnotherOrganizer_CannotReadOrChangeTheSettings()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var stranger = await _factory.RegisterOrganizerAsync();

        var read = await stranger.Client.GetAsync(Url(owner));
        var write = await stranger.Client.PutAsJsonAsync(Url(owner), new HomePageSettingsRequest { SingleEventMode = true });

        Assert.Multiple(async () =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(write.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await GetAsync(owner)).SingleEventMode, Is.False);
        });
    }
}
