using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.UI;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using AngleSharp.Dom;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Layout;

[TestFixture]
public class PublicLayoutTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<UIState> _uiState = null!;
    private FakeState<CatalogState> _platformState = null!;
    private RecordingDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _uiState = new FakeState<UIState>();
        _platformState = new FakeState<CatalogState>();
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IState<UIState>>(_uiState);
        _ctx.Services.AddSingleton<IState<CatalogState>>(_platformState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<IThemeService>(new FakeThemeService());
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [Test]
    public void RendersLogo_WithCampingIcon()
    {
        var cut = RenderPublicLayout();

        var icon = cut.Find("[data-auth-logo] span.material-symbols-outlined");
        Assert.That(icon.TextContent, Is.EqualTo("camping"));
    }

    // Regression: the logo was a dead h1 – the sign-in pages had no way home and the brand, not the card title,
    // was the page heading.
    [Test]
    public void Logo_IsALinkHome_AndNotTheHeading()
    {
        var cut = RenderPublicLayout();

        var logo = cut.Find("a[data-auth-logo]");
        Assert.That(logo.GetAttribute("href"), Is.EqualTo("/"));
        Assert.That(logo.TextContent, Does.Contain("Tabormat"), "without a brand, the name of the software");
        Assert.That(cut.FindAll("h1"), Is.Empty, "the page's card title is the h1");
    }

    [Test]
    public void WithTheBrandOfTheInstance_TheSignInPagesShowTheOrganization()
    {
        _ctx.Services.AddCascadingValue<InstanceInfoResponse?>(_ =>
            FakeInstanceApiClient.Instance("Orlíci Brno z.s.", "Orlíci") with { LogoUrl = "/api/organizers/1/logo?v=1" });

        var logo = RenderPublicLayout().Find("a[data-auth-logo]");

        Assert.Multiple(() =>
        {
            Assert.That(logo.QuerySelector("[data-brand-name]")!.TextContent, Is.EqualTo("Orlíci Brno z.s."));
            Assert.That(logo.QuerySelector("img[data-brand-logo]"), Is.Not.Null);
            Assert.That(logo.QuerySelector("[data-brand-icon]"), Is.Null, "the logo of the organization instead of the tent");
        });
    }

    [Test]
    public void RendersThemeToggle()
    {
        var cut = RenderPublicLayout();

        var toggle = cut.Find("button[data-theme-toggle]");
        Assert.That(toggle.GetAttribute("aria-label"), Is.EqualTo("Přepnout na tmavý režim"));
        Assert.That(toggle.ClassList, Does.Contain("h-11"));
    }

    [Test]
    public void ThemeToggle_Click_StoresTheOppositeOfTheAppliedTheme()
    {
        _uiState.SetState(new UIState { Theme = ThemeMode.System, SystemPrefersDark = true });
        var cut = RenderPublicLayout();

        cut.Find("button[data-theme-toggle]").Click();

        Assert.That(_dispatcher.Actions.OfType<SetThemeAction>().Single().Theme, Is.EqualTo(ThemeMode.Light));
    }

    // The privacy policy of the organization, under it the facts of the software (without the facts of the instance: no version, no support link).
    [Test]
    public void RendersTheLinkToThePrivacyPolicyOfTheOrganization_AndTheFactsOfTheSoftware()
    {
        var cut = RenderPublicLayout();

        var hrefs = cut.FindAll("footer[data-legal-footer] a").Select(a => a.GetAttribute("href")).ToList();
        Assert.That(hrefs, Is.EqualTo(new[] { "/zasady-ochrany-osobnich-udaju", "/o-aplikaci", "/o-aplikaci#licence" }));
        Assert.That(System.Text.RegularExpressions.Regex.Replace(cut.Find("footer[data-legal-footer] [data-app-info-footer]").TextContent, @"\s+", " ").Trim(),
            Is.EqualTo("Tabormat · MIT"));
    }

    [Test]
    public void BodyContent_RenderedInsideCard()
    {
        var cut = RenderPublicLayout("<p>Login form content</p>");

        var card = cut.Find("[data-auth-card]");
        var paragraph = card.QuerySelector("p");
        Assert.That(paragraph, Is.Not.Null);
        Assert.That(paragraph!.TextContent, Is.EqualTo("Login form content"));
    }

    [Test]
    public void BodyContent_RendersArbitraryHtml()
    {
        var cut = RenderPublicLayout("<form><input type=\"email\" /><button>Submit</button></form>");

        var card = cut.Find("[data-auth-card]");
        var form = card.QuerySelector("form");
        Assert.That(form, Is.Not.Null);
        var button = card.QuerySelector("button");
        Assert.That(button!.TextContent, Is.EqualTo("Submit"));
    }

    [Test]
    public void Logo_IsAboveCard()
    {
        var cut = RenderPublicLayout();

        // The logo block (the logo link) is the sibling right before the card.
        var children = cut.Find("[data-auth-card]").ParentElement!.Children.ToList();
        var logoIndex = children.FindIndex(c => c.QuerySelector("[data-auth-logo]") is not null);
        var cardIndex = children.FindIndex(c => c.HasAttribute("data-auth-card"));

        Assert.That(logoIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(cardIndex, Is.EqualTo(logoIndex + 1));
    }

    // Phase 6: the frame of the sign-in pages carries the strip of the public demo above the logo; an ordinary instance has none.
    [TestCase(true)]
    [TestCase(false)]
    public void TheFrame_CarriesTheDemoStrip_OnlyOnTheDemo(bool demo)
    {
        _features.Demo = demo ? new Tabormat.Shared.DTOs.DemoInfoResponse() : null;

        var cut = RenderPublicLayout();

        Assert.That(cut.FindAll("[data-demo-banner]"), demo ? Has.Count.EqualTo(1) : Is.Empty);
    }

    private IRenderedComponent<PublicLayout> RenderPublicLayout(string bodyContent = "<div>Body</div>")
    {
        return _ctx.Render<PublicLayout>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, bodyContent);
            })));
    }
}
