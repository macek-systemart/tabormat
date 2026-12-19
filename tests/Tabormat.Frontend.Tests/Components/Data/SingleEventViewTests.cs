using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Data;

/// <summary>
/// What the home page shows in the single event mode: the card of the one event, or the text of the organizer when there is none, and under either the link to
/// the web of the organization (when it has one). The page has no visible heading; the one for assistive technology names the organization.
/// </summary>
[TestFixture]
public class SingleEventViewTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static PublicCampListItemResponse Camp(bool open = true, DateTime? opensAt = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Letní tábor",
        StartDate = new DateTime(2026, 7, 20),
        EndDate = new DateTime(2026, 7, 27),
        Price = 4500,
        Currency = "CZK",
        OrganizerName = "Orlíci z.s.",
        IsRegistrationOpen = open,
        RegistrationOpensAt = opensAt
    };

    private IRenderedComponent<SingleEventView> Render(SingleEventHomeResponse home) => _ctx.Render<SingleEventView>(p => p.Add(x => x.Home, home));

    [Test]
    public void WithAnEvent_ShowsItsCard_AndNoText()
    {
        var camp = Camp();

        var cut = Render(new SingleEventHomeResponse { Camp = camp, Text = SingleEventHome.DefaultNoEventText, OrganizationName = "Orlíci z.s." });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-single-event-card] [data-camp-id]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-camp-id]").GetAttribute("data-camp-id"), Is.EqualTo(camp.Id.ToString()));
            Assert.That(cut.Find("[data-camp-id] h2").TextContent, Is.EqualTo("Letní tábor"));
            Assert.That(cut.FindAll("[data-single-event-text]"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain(SingleEventHome.DefaultNoEventText));
        });
    }

    [Test]
    public void WithAnEventThatOpensLater_TheCardSaysWhen()
    {
        var cut = Render(new SingleEventHomeResponse
        {
            Camp = Camp(open: false, opensAt: new DateTime(2026, 6, 1, 7, 0, 0, DateTimeKind.Utc)),
            OrganizationName = "Orlíci z.s."
        });

        Assert.That(cut.Find("[data-registration-status][data-registration-opens]").TextContent.Trim(), Is.EqualTo("Registrace se otevře 01.06.2026 09:00"));
    }

    [Test]
    public void WithoutAnEvent_ShowsTheText_WithItsParagraphs_AndNoCard()
    {
        var cut = Render(new SingleEventHomeResponse { Text = "Přihlášky otevřeme v lednu.\n\nSledujte nás.", OrganizationName = "Orlíci z.s." });

        var text = cut.Find("[data-single-event-text]");
        Assert.Multiple(() =>
        {
            Assert.That(text.TextContent, Is.EqualTo("Přihlášky otevřeme v lednu.\n\nSledujte nás."));
            Assert.That(text.ClassList, Does.Contain("whitespace-pre-line"), "the line breaks the organizer typed stay");
            Assert.That(cut.FindAll("[data-camp-id]"), Is.Empty);
            Assert.That(cut.FindAll("[data-single-event-card]"), Is.Empty);
        });
    }

    [Test]
    public void TheText_IsShownAsText_NeverAsMarkup()
    {
        var cut = Render(new SingleEventHomeResponse { Text = "<b>tučně</b> <img src=x onerror=alert(1)>", OrganizationName = "Orlíci z.s." });

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-single-event-text]").TextContent, Is.EqualTo("<b>tučně</b> <img src=x onerror=alert(1)>"));
            Assert.That(cut.FindAll("[data-single-event-text] b, [data-single-event-text] img"), Is.Empty);
        });
    }

    [TestCase(true, TestName = "WithAnEvent_TheWebOfTheOrganizationIsAQuietLinkUnderTheCard")]
    [TestCase(false, TestName = "WithoutAnEvent_TheWebOfTheOrganizationIsALinkUnderTheText")]
    public void TheWebOfTheOrganization_IsALinkThatOpensInANewTab(bool withEvent)
    {
        var cut = Render(new SingleEventHomeResponse
        {
            Camp = withEvent ? Camp() : null,
            Text = SingleEventHome.DefaultNoEventText,
            OrganizationName = "Orlíci z.s.",
            WebsiteUrl = "https://orlici.example/"
        });

        var link = cut.Find("a[data-single-event-website]");
        Assert.Multiple(() =>
        {
            Assert.That(link.GetAttribute("href"), Is.EqualTo("https://orlici.example/"));
            Assert.That(link.GetAttribute("target"), Is.EqualTo("_blank"));
            Assert.That(link.GetAttribute("rel"), Is.EqualTo("noopener noreferrer"));
            Assert.That(link.TextContent, Does.Contain("Web organizace"));
            Assert.That(link.TextContent, Does.Contain("otevře se v nové záložce"), "the new tab is announced");
            Assert.That(cut.FindAll("a[data-single-event-website]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void WithAnEvent_TheLinkToTheWebIsNotInsideTheCard_SoTheCardStaysOneLinkToItsDetail()
    {
        var cut = Render(new SingleEventHomeResponse { Camp = Camp(), OrganizationName = "Orlíci z.s.", WebsiteUrl = "https://orlici.example/" });

        Assert.That(cut.FindAll("article a[data-single-event-website]"), Is.Empty);
    }

    [Test]
    public void WithoutAWeb_ThereIsNoLink_WithOrWithoutAnEvent([Values] bool withEvent)
    {
        var cut = Render(new SingleEventHomeResponse { Camp = withEvent ? Camp() : null, Text = "Text.", OrganizationName = "Orlíci z.s.", WebsiteUrl = null });

        Assert.That(cut.FindAll("[data-single-event-website]"), Is.Empty);
    }

    [TestCase("Orlíci z.s.", "Orlíci z.s.")]
    [TestCase("", "Úvodní stránka")]
    [TestCase("   ", "Úvodní stránka")]
    public void ThePage_HasOneHeadingForAssistiveTechnology_NamingTheOrganization(string organization, string expected)
    {
        var cut = Render(new SingleEventHomeResponse { Text = "Text.", OrganizationName = organization });

        var headings = cut.FindAll("h1");
        Assert.Multiple(() =>
        {
            Assert.That(headings, Has.Count.EqualTo(1));
            Assert.That(headings[0].TextContent, Is.EqualTo(expected));
            Assert.That(headings[0].ClassList, Does.Contain("sr-only"), "the card or the text says what the page is, no visible heading");
            Assert.That(cut.Find("section").GetAttribute("aria-labelledby"), Is.EqualTo(headings[0].Id));
        });
    }
}
