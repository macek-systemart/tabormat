using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer;

/// <summary>
/// The banner of a new version on the Overview: shown when the last check of the server found a newer release, with the way to the guide; closed, it stays
/// closed for that version in this browser, and a newer version shows it again. Without the state (the API failed) there is nothing.
/// </summary>
[TestFixture]
public class UpdateBannerTests
{
    private BunitContext _ctx = null!;
    private FakeUpdateApi _api = null!;
    private FakeBrowserStorage _storage = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeUpdateApi();
        _storage = new FakeBrowserStorage();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IBrowserStorage>(_storage);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    internal static UpdateStatusResponse Status(string current = "1.2.0", string? latest = "1.3.0", bool? available = null) =>
        new(true, current, latest, available ?? latest is not null && latest != current, latest is null ? null : new DateTime(2027, 1, 15, 10, 0, 0, DateTimeKind.Utc),
            latest is null ? null : $"https://github.com/example/tabormat/releases/tag/v{latest}", HostingTarget.Docker, false);

    [Test]
    public void ANewerVersion_IsShown_WithTheWayToTheGuide()
    {
        _api.Status = Status();

        var cut = _ctx.Render<UpdateBanner>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-update-banner-text]").TextContent, Is.EqualTo("Je k dispozici nová verze Tabormatu 1.3.0 (máte 1.2.0)."));
            Assert.That(cut.Find("[data-update-banner-link]").GetAttribute("href"), Is.EqualTo("/o-aplikaci#aktualizace"));
            Assert.That(cut.Find("[data-update-banner-link]").TextContent, Is.EqualTo("Jak aktualizovat"));
            Assert.That(cut.Find("[data-update-banner-dismiss]").GetAttribute("aria-label"), Is.EqualTo("Skrýt upozornění na verzi 1.3.0"));
            Assert.That(cut.Find("[data-update-banner]").GetAttribute("aria-labelledby"), Is.EqualTo("update-banner-title"));
        });
    }

    [Test]
    public void Closed_ItIsRememberedForThatVersion()
    {
        _api.Status = Status();
        var cut = _ctx.Render<UpdateBanner>();

        cut.Find("[data-update-banner-dismiss]").Click();

        Assert.That(cut.FindAll("[data-update-banner]"), Is.Empty);
        Assert.That(_storage.GetAsync(UpdateBanner.DismissedKey).Result, Is.EqualTo("1.3.0"));
        Assert.That(UpdateBanner.DismissedKey, Is.EqualTo("tm-update-dismissed"));

        // The next visit of the Overview in this browser.
        var again = _ctx.Render<UpdateBanner>();
        Assert.That(again.FindAll("[data-update-banner]"), Is.Empty);
    }

    [Test]
    public void ANewerVersionThanTheClosedOne_IsShownAgain()
    {
        _storage.Seed(UpdateBanner.DismissedKey, "1.3.0");
        _api.Status = Status(latest: "1.4.0");

        var cut = _ctx.Render<UpdateBanner>();

        Assert.That(cut.Find("[data-update-banner-text]").TextContent, Does.Contain("1.4.0"));
    }

    [TestCase("1.2.0", "1.2.0", TestName = "TheSameVersion")]
    [TestCase("1.2.0", null, TestName = "NothingKnownYet")]
    public void WithoutANewerVersion_NothingIsShown(string current, string? latest)
    {
        _api.Status = Status(current, latest);

        var cut = _ctx.Render<UpdateBanner>();

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    [Test]
    public void WhenTheStateCannotBeRead_NothingIsShown()
    {
        _api.Failure = ApiErrorResponses.ServiceError(403, "Přístup odepřen.");

        var cut = _ctx.Render<UpdateBanner>();

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    private sealed class FakeUpdateApi : FakeTabormatApiClientBase
    {
        public UpdateStatusResponse? Status { get; set; }
        public Exception? Failure { get; set; }

        public override Task<UpdateStatusResponse> GetUpdateStatusAsync(CancellationToken cancellationToken = default) =>
            Failure is not null ? Task.FromException<UpdateStatusResponse>(Failure) : Task.FromResult(Status!);
    }
}
