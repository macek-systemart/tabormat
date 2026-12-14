using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.Branding;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// The brand of the instance is its one organization (the name, the short name, the logo and the colour the setup and the profile write): GET api/system/instance
// for the SPA, GET api/system/branding.css (the colours, linked by index.html) and GET api/system/manifest.webmanifest for the browser, all anonymous. With no
// organization, or with several (the shared database of these tests, the e2e stack), the brand is the neutral one of the software. The states of one or no
// organization need a database of their own.
public class BrandingTests
{
    private const string BrandingCss = "/api/system/branding.css";
    private const string Manifest = "/api/system/manifest.webmanifest";

    /// <summary>A host on an empty database of its own (the migrations make it), with the registration of organizers of the tests open.</summary>
    private sealed class OwnInstance : IAsyncDisposable
    {
        private readonly IsolatedDatabase _database = new("branding");

        public OwnInstance(TimeProvider? clock = null) =>
            Factory = new TabormatApiFactory(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value }, timeProvider: clock);

        public TabormatApiFactory Factory { get; }

        public HttpClient Anonymous() => Factory.CreateClient();

        public async ValueTask DisposeAsync()
        {
            Factory.Dispose();
            await _database.DisposeAsync();
        }
    }

    private static async Task<InstanceInfoResponse> InstanceAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/system/instance");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<InstanceInfoResponse>())!;
    }

    private static async Task<(string Css, EntityTagHeaderValue ETag)> CssAsync(HttpClient client)
    {
        var response = await client.GetAsync(BrandingCss);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/css"));
            Assert.That(response.Content.Headers.ContentType?.CharSet, Is.EqualTo("utf-8"));
            Assert.That(response.Headers.CacheControl?.NoCache, Is.True, "revalidated on every load, so a changed brand is there with the next page");
            Assert.That(response.Headers.ETag, Is.Not.Null);
        });
        return (await response.Content.ReadAsStringAsync(), response.Headers.ETag!);
    }

    private static async Task<JsonObject> ManifestAsync(HttpClient client)
    {
        var response = await client.GetAsync(Manifest);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/manifest+json"));
        });
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
    }

    /// <summary>Saves the profile of <paramref name="organizer"/> as it is, with <paramref name="shortName"/> and <paramref name="brandColor"/> (null keeps the colour).</summary>
    private static async Task SaveProfileAsync(ApiSession organizer, string? shortName, string? brandColor, string? organizationName = null)
    {
        var profile = (await organizer.Client.GetFromJsonAsync<OrganizerProfileResponse>($"/api/organizers/{organizer.OrganizerId}"))!;
        var response = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizer.OrganizerId}", new UpdateOrganizerRequest
        {
            OrganizationName = organizationName ?? profile.OrganizationName,
            ShortName = shortName,
            Website = profile.Website,
            ContactEmail = profile.ContactEmail,
            ContactPhone = profile.ContactPhone,
            BrandColor = brandColor,
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private static async Task UploadLogoAsync(ApiSession organizer)
    {
        var file = new ByteArrayContent(Tabormat.Tests.TestDoubles.TestImages.Png(2, 2));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var response = await organizer.Client.PostAsync($"/api/organizers/{organizer.OrganizerId}/logo", new MultipartFormDataContent { { file, "file", "logo.png" } });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task AnInstanceWithoutAnOrganization_HasTheNeutralBrand_AnEmptyStylesheetAndTheManifestOfTheSoftware()
    {
        await using var instance = new OwnInstance();
        var client = instance.Anonymous();

        var info = await InstanceAsync(client);
        var (css, _) = await CssAsync(client);
        var manifest = await ManifestAsync(client);

        Assert.Multiple(() =>
        {
            Assert.That((info.OrganizationName, info.ShortName, info.LogoUrl, info.BrandColor), Is.EqualTo(((string?)null, (string?)null, (string?)null, (string?)null)));
            Assert.That(css, Is.Empty, "the default colours of css/app.css stay");
            Assert.That(manifest["name"]!.GetValue<string>(), Is.EqualTo("Tabormat"));
            Assert.That(manifest["short_name"]!.GetValue<string>(), Is.EqualTo("Tabormat"));
            Assert.That(manifest["theme_color"]!.GetValue<string>(), Is.EqualTo("#13ec5b"));
        });
    }

    // The way of the first-run setup: the one organization saves its colour and its logo through its profile, and every visitor gets them without signing in.
    [Test]
    public async Task TheOneOrganization_IsTheBrand_ItsNameLogoAndColourForEveryVisitor()
    {
        await using var instance = new OwnInstance();
        var organizer = await instance.Factory.RegisterOrganizerAsync();
        await UploadLogoAsync(organizer);
        await SaveProfileAsync(organizer, shortName: "Orlíci", brandColor: "#1D4ED8");
        var client = instance.Anonymous();

        var info = await InstanceAsync(client);
        var (css, _) = await CssAsync(client);
        var logo = await client.GetAsync(info.LogoUrl);

        Assert.Multiple(() =>
        {
            Assert.That(info.OrganizationName, Is.EqualTo("IT Tábory z.s."));
            Assert.That(info.ShortName, Is.EqualTo("Orlíci"));
            Assert.That(info.LogoUrl, Does.StartWith($"/api/organizers/{organizer.OrganizerId}/logo?v="));
            Assert.That(info.BrandColor, Is.EqualTo("#1D4ED8"));
            Assert.That(logo.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the logo of the brand is public");
            Assert.That(css, Is.EqualTo(BrandPalette.From("#1D4ED8").ToCss()));
            Assert.That(css, Does.StartWith(":root{--color-primary:#1d4ed8;").And.Contain(":root.dark{"));
        });
    }

    // The logo keeps its address when it is replaced: the version in the address of the brand changes, so a page that shows the old one loads the new one.
    [Test]
    public async Task AReplacedLogo_HasANewAddressInTheBrand()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var instance = new OwnInstance(clock);
        var organizer = await instance.Factory.RegisterOrganizerAsync();
        await UploadLogoAsync(organizer);
        var first = (await InstanceAsync(instance.Anonymous())).LogoUrl;

        clock.Advance(TimeSpan.FromMinutes(1));
        await UploadLogoAsync(organizer);
        var second = (await InstanceAsync(instance.Anonymous())).LogoUrl;

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(second!.Split('?')[0], Is.EqualTo(first!.Split('?')[0]), "the same image endpoint");
        });
    }

    [Test]
    public async Task AChangedColour_ChangesTheStylesheetAndItsETag_AndTheKnownOneIsNotSentAgain()
    {
        await using var instance = new OwnInstance();
        var organizer = await instance.Factory.RegisterOrganizerAsync();
        await SaveProfileAsync(organizer, shortName: null, brandColor: "#1D4ED8");
        var client = instance.Anonymous();
        var (blue, blueTag) = await CssAsync(client);

        var revalidation = new HttpRequestMessage(HttpMethod.Get, BrandingCss);
        revalidation.Headers.IfNoneMatch.Add(blueTag);
        var unchanged = await client.SendAsync(revalidation);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(unchanged.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
            Assert.That(await unchanged.Content.ReadAsStringAsync(), Is.Empty);
            Assert.That(unchanged.Headers.ETag, Is.EqualTo(blueTag));
        });

        await SaveProfileAsync(organizer, shortName: null, brandColor: "#B91C1C");
        var stale = new HttpRequestMessage(HttpMethod.Get, BrandingCss);
        stale.Headers.IfNoneMatch.Add(blueTag);
        var changed = await client.SendAsync(stale);
        var (red, redTag) = await CssAsync(client);

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the browser's copy is old: the new colours come");
            Assert.That(await changed.Content.ReadAsStringAsync(), Is.EqualTo(red));
            Assert.That(red, Is.Not.EqualTo(blue).And.Contain("--color-primary:#b91c1c;"));
            Assert.That(redTag, Is.Not.EqualTo(blueTag));
        });

        // An empty colour clears it: the default colours of the software come back.
        await SaveProfileAsync(organizer, shortName: null, brandColor: "");
        Assert.That((await CssAsync(client)).Css, Is.Empty);
    }

    [Test]
    public async Task TheManifest_NamesTheOrganization_WithItsShortNameOrItsNameShortened()
    {
        await using var instance = new OwnInstance();
        var organizer = await instance.Factory.RegisterOrganizerAsync();
        await SaveProfileAsync(organizer, shortName: "Orlíci", brandColor: "#1D4ED8", organizationName: "Junák Orlíci Brno z.s.");
        var client = instance.Anonymous();

        var withShortName = await ManifestAsync(client);
        await SaveProfileAsync(organizer, shortName: null, brandColor: null);
        var withoutShortName = await ManifestAsync(client);

        Assert.Multiple(() =>
        {
            Assert.That(withShortName["name"]!.GetValue<string>(), Is.EqualTo("Junák Orlíci Brno z.s."));
            Assert.That(withShortName["short_name"]!.GetValue<string>(), Is.EqualTo("Orlíci"));
            Assert.That(withShortName["theme_color"]!.GetValue<string>(), Is.EqualTo("#1d4ed8"));
            Assert.That(withoutShortName["short_name"]!.GetValue<string>(), Is.EqualTo("Junák Orlíci"), "the name cut to 12 characters");
            // The manifest is served from /api/system/: a relative path would be read from there.
            Assert.That(withShortName["start_url"]!.GetValue<string>(), Is.EqualTo("/"));
            Assert.That(withShortName["icons"]!.AsArray().Select(icon => icon!["src"]!.GetValue<string>()),
                Is.EqualTo(new[] { "/android-chrome-192x192.png", "/android-chrome-512x512.png" }));
        });
    }

    // The shared database holds the organizations of every other test: no single one of them is the instance.
    [Test]
    public async Task WithSeveralOrganizations_TheStylesheetIsEmpty_AndTheManifestNamesTheSoftware()
    {
        using var factory = new TabormatApiFactory();
        var first = await factory.RegisterOrganizerAsync();
        await SaveProfileAsync(first, shortName: "Orlíci", brandColor: "#1D4ED8");
        await factory.RegisterOrganizerAsync();
        var client = factory.CreateClient();

        var (css, _) = await CssAsync(client);
        var manifest = await ManifestAsync(client);

        Assert.Multiple(() =>
        {
            Assert.That(css, Is.Empty);
            Assert.That(manifest["name"]!.GetValue<string>(), Is.EqualTo("Tabormat"));
        });
    }
}
