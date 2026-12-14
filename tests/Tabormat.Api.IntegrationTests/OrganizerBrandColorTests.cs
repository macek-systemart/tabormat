using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The brand color of an organizer (<c>#RRGGBB</c>) through the real API: it is stored upper-case, read back with the profile, kept by a save of the
/// profile that does not carry it (the form overwrites every other field, so it must not wipe the color), cleared by an empty text and refused when it
/// is not a hex color.
/// </summary>
public class OrganizerBrandColorTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string Url(ApiSession organizer) => $"/api/organizers/{organizer.OrganizerId}";

    private static UpdateOrganizerRequest Profile(string? brandColor) => new()
    {
        OrganizationName = "IT Tábory z.s.",
        ContactEmail = "info@it-tabory.test",
        BrandColor = brandColor
    };

    private static async Task<string?> StoredColorAsync(TabormatApiFactory factory, ApiSession organizer) =>
        await factory.WithDbAsync(db => db.Organizers.Where(o => o.Id == organizer.OrganizerId).Select(o => o.BrandColor).SingleAsync());

    [Test]
    public async Task ANewOrganizer_HasNoColor()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var profile = await organizer.Client.GetFromJsonAsync<OrganizerProfileResponse>(Url(organizer));

        Assert.That(profile!.BrandColor, Is.Null);
    }

    [Test]
    public async Task AColor_IsStoredUpperCase_AndReadWithTheProfile()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PutAsJsonAsync(Url(organizer), Profile("#1a7f4b"));
        var profile = await organizer.Client.GetFromJsonAsync<OrganizerProfileResponse>(Url(organizer));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await response.Content.ReadFromJsonAsync<UpdateOrganizerResponse>())!.BrandColor, Is.EqualTo("#1A7F4B"));
            Assert.That(profile!.BrandColor, Is.EqualTo("#1A7F4B"));
            Assert.That(await StoredColorAsync(_factory, organizer), Is.EqualTo("#1A7F4B"));
        });
    }

    // The form of the profile does not know the color and sends none: that must not wipe it.
    [Test]
    public async Task ASaveOfTheProfileThatDoesNotCarryTheColor_KeepsIt()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.Client.PutAsJsonAsync(Url(organizer), Profile("#1A7F4B"));

        var response = await organizer.Client.PutAsJsonAsync(Url(organizer), Profile(null));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await StoredColorAsync(_factory, organizer), Is.EqualTo("#1A7F4B"));
        });
    }

    [Test]
    public async Task AnEmptyColor_ClearsIt()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.Client.PutAsJsonAsync(Url(organizer), Profile("#1A7F4B"));

        var response = await organizer.Client.PutAsJsonAsync(Url(organizer), Profile(""));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await StoredColorAsync(_factory, organizer), Is.Null);
        });
    }

    [TestCase("1A7F4B")]
    [TestCase("#1A7F4")]
    [TestCase("#GGGGGG")]
    [TestCase("red")]
    [TestCase("#1A7F4B; background:url(x)")]
    public async Task ANotHexColor_IsRefused_AndTheStoredOneStays(string color)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.Client.PutAsJsonAsync(Url(organizer), Profile("#1A7F4B"));

        var response = await organizer.Client.PutAsJsonAsync(Url(organizer), Profile(color));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(BrandColor.InvalidMessage));
            Assert.That(await StoredColorAsync(_factory, organizer), Is.EqualTo("#1A7F4B"));
        });
    }

    [Test]
    public async Task AnotherOrganizer_CannotSetTheColor()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var other = await _factory.RegisterOrganizerAsync();

        var response = await other.Client.PutAsJsonAsync(Url(owner), Profile("#FF0000"));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await StoredColorAsync(_factory, owner), Is.Null);
        });
    }
}
