using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Vymazání nepovinné URL (web tábora, Web pořadatele) pošle prázdný řetězec. Znamená „bez URL“, ne neplatnou adresu:
/// dřív ho odmítl [Url] a pořadatel nešel odstranit web. Těla se posílají jako surové JSON — typovaný DTO by prázdnou
/// hodnotu normalizoval už v testu a server by se vůbec netestoval.
/// </summary>
public class OptionalUrlTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static object CampBody(string? websiteUrl) => new
    {
        name = $"IT tábor {Guid.NewGuid():N}",
        startDate = DateTime.UtcNow.Date.AddMonths(3),
        endDate = DateTime.UtcNow.Date.AddMonths(3).AddDays(7),
        capacity = 30,
        price = 3000,
        websiteUrl,
    };

    private Task<string?> StoredCampWebsiteAsync(Guid campId) =>
        _factory.WithDbAsync(db => db.Camps.AsNoTracking().Where(c => c.Id == campId).Select(c => c.WebsiteUrl).SingleAsync());

    [TestCase("")]
    [TestCase("   ")]
    public async Task CreateCamp_ClearedWebsite_Succeeds_AndStoresNoUrl(string cleared)
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsJsonAsync("/api/camps", CampBody(cleared));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        var campId = (await response.Content.ReadFromJsonAsync<Tabormat.Shared.DTOs.CreateCampResponse>())!.CampId;
        Assert.That(await StoredCampWebsiteAsync(campId), Is.Null);
    }

    [Test]
    public async Task UpdateCamp_ClearedWebsite_RemovesTheStoredUrl()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync(r => r.WebsiteUrl = "https://example.cz");
        Assert.That(await StoredCampWebsiteAsync(campId), Is.EqualTo("https://example.cz"));

        var response = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", CampBody(""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(await StoredCampWebsiteAsync(campId), Is.Null);
    }

    [Test]
    public async Task UpdateCamp_InvalidWebsite_StaysRejectedWithTheFieldMessage()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", CampBody("to neni adresa"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("URL webu musí být platná URL adresa"));
    }

    [Test]
    public async Task UpdateOrganizerProfile_ClearedWebsite_RemovesTheStoredUrl()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var organizerId = organizer.OrganizerId!.Value;
        var url = $"/api/organizers/{organizerId}";
        var set = await organizer.Client.PutAsJsonAsync(url, new
        {
            organizationName = "IT Tábory z.s.", contactEmail = organizer.Email, website = "https://example.cz",
        });
        Assert.That(set.StatusCode, Is.EqualTo(HttpStatusCode.OK), await set.Content.ReadAsStringAsync());

        var response = await organizer.Client.PutAsJsonAsync(url, new
        {
            organizationName = "IT Tábory z.s.", contactEmail = organizer.Email, website = "",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var stored = await _factory.WithDbAsync(db => db.Organizers.AsNoTracking().SingleAsync(o => o.Id == organizerId));
        Assert.That(stored.Website, Is.Null);
    }
}
