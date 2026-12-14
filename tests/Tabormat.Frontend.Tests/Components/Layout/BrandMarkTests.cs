using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Layout;

/// <summary>
/// The brand of the instance in the logo of the layouts: the logo of the organization or the tent on the brand colour, and its name; without a brand (no
/// cascade, an instance without one) the tent and the name of the software. Decorative image, the name names the link of the layout.
/// </summary>
[TestFixture]
public class BrandMarkTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<BrandMark> Render(InstanceInfoResponse instance, BrandMark.BrandMarkSize size = BrandMark.BrandMarkSize.Md, bool logoOnlyOnPhone = false) =>
        _ctx.Render<BrandMark>(p => p.Add(x => x.Size, size).Add(x => x.LogoOnlyOnPhone, logoOnlyOnPhone).AddCascadingValue(instance));

    private static InstanceInfoResponse WithLogo(string name = "Orlíci Brno z.s.") =>
        FakeInstanceApiClient.Instance(name, "Orlíci") with { LogoUrl = "/api/organizers/1/logo?v=1" };

    [Test]
    public void WithoutTheCascade_TheTentAndTheNameOfTheSoftware()
    {
        var cut = _ctx.Render<BrandMark>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-brand-name]").TextContent, Is.EqualTo("Tabormat"));
            Assert.That(cut.Find("[data-brand-icon] .material-symbols-outlined").GetAttribute("aria-hidden"), Is.EqualTo("true"));
            Assert.That(cut.FindAll("img"), Is.Empty);
        });
    }

    [Test]
    public void AnInstanceWithoutABrand_NamesTheSoftware() =>
        Assert.That(Render(FakeInstanceApiClient.Instance()).Find("[data-brand-name]").TextContent, Is.EqualTo("Tabormat"));

    // The tent stands on the brand colour with the text colour of the brand, which the palette keeps readable for any colour.
    [Test]
    public void WithoutALogo_TheTentIsOnTheBrandColour()
    {
        var cut = Render(FakeInstanceApiClient.Instance("Orlíci Brno z.s."));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-brand-name]").TextContent, Is.EqualTo("Orlíci Brno z.s."));
            Assert.That(cut.Find("[data-brand-icon]").ClassList, Does.Contain("bg-primary").And.Contain("text-on-primary"));
        });
    }

    // The name next to the logo names the link, the logo is decorative.
    [Test]
    public void TheLogo_IsDecorative_AndTheNameStandsNextToIt()
    {
        var cut = Render(WithLogo());

        var logo = cut.Find("img[data-brand-logo]");
        Assert.Multiple(() =>
        {
            Assert.That(logo.GetAttribute("src"), Is.EqualTo("/api/organizers/1/logo?v=1"));
            Assert.That(logo.GetAttribute("alt"), Is.Empty);
            Assert.That(cut.FindAll("[data-brand-icon]"), Is.Empty);
            Assert.That(cut.Find("[data-brand-name]").TextContent, Is.EqualTo("Orlíci Brno z.s."));
        });
    }

    // A logo whose file is gone leaves the tent instead of a broken image; a new logo (a new address) is tried again.
    [Test]
    public async Task ALogoThatDoesNotLoad_LeavesTheTent_UntilTheLogoChanges()
    {
        // The cascade of the application: a source the facts of the instance notify when they are read again.
        var source = new CascadingValueSource<InstanceInfoResponse?>(WithLogo(), isFixed: false);
        _ctx.Services.AddCascadingValue(_ => source);
        var cut = _ctx.Render<BrandMark>();

        cut.Find("img[data-brand-logo]").TriggerEvent("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("img"), Is.Empty);
            Assert.That(cut.FindAll("[data-brand-icon]"), Has.Count.EqualTo(1));
        });

        await cut.InvokeAsync(() => source.NotifyChangedAsync(WithLogo() with { LogoUrl = "/api/organizers/1/logo?v=2" }));
        Assert.That(cut.Find("img[data-brand-logo]").GetAttribute("src"), Is.EqualTo("/api/organizers/1/logo?v=2"));
    }

    // One line in the headers (a long name is cut), wrapped on the sign-in pages where there is room.
    [Test]
    public void ALongName_IsCutInTheHeaders_AndWrapsOnTheSignInPages()
    {
        const string longName = "Junák – český skaut, středisko Orlíci Brno, z. s.";

        var header = Render(FakeInstanceApiClient.Instance(longName)).Find("[data-brand-name]");
        var signIn = Render(FakeInstanceApiClient.Instance(longName), size: BrandMark.BrandMarkSize.Lg).Find("[data-brand-name]");

        Assert.Multiple(() =>
        {
            Assert.That(header.TextContent, Is.EqualTo(longName), "the whole name is the name of the link");
            Assert.That(header.ClassList, Does.Contain("truncate").And.Contain("min-w-0"));
            Assert.That(signIn.ClassList, Does.Contain("break-words").And.Not.Contain("truncate"));
        });
    }

    // The public header shares a phone width with the theme toggle and the sign-in: next to a logo the logo stands alone there and the name stays the name
    // of the link. Without a logo, in the sidebar (its own width) and on the sign-in pages the name is always seen.
    [Test]
    public void LogoOnlyOnPhone_HidesTheNameNextToALogoOnAPhone_ForScreenReadersOnly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Render(WithLogo(), logoOnlyOnPhone: true).Find("[data-brand-name]").ClassList, Does.Contain("max-sm:sr-only"));
            Assert.That(Render(FakeInstanceApiClient.Instance("Orlíci Brno z.s."), logoOnlyOnPhone: true).Find("[data-brand-name]").ClassList, Does.Not.Contain("max-sm:sr-only"));
            Assert.That(Render(WithLogo()).Find("[data-brand-name]").ClassList, Does.Not.Contain("max-sm:sr-only"), "the sidebar");
        });
    }

    [Test]
    public void TheName_IsTrimmed() =>
        Assert.That(BrandMark.NameOf(FakeInstanceApiClient.Instance("  Orlíci z.s.  ")), Is.EqualTo("Orlíci z.s."));
}
