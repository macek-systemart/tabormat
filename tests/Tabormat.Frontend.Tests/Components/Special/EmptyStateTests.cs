using Bunit;
using Tabormat.Frontend.Components.Special;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class EmptyStateTests : BunitContext
{
    private int _actions;

    // NUnit reuses the fixture instance for every test.
    [SetUp]
    public void ResetActions() => _actions = 0;

    private IRenderedComponent<EmptyState> RenderEmpty(string? icon = null, string? title = null, string? description = null,
        string? actionText = null, string? actionHref = null, bool withCallback = false) =>
        Render<EmptyState>(p =>
        {
            p.Add(x => x.Icon, icon).Add(x => x.Title, title).Add(x => x.Description, description)
                .Add(x => x.ActionText, actionText).Add(x => x.ActionHref, actionHref);
            if (withCallback)
            {
                p.Add(x => x.OnAction, () => _actions++);
            }
        });

    /// <summary>Which parts are rendered: icon, title, description, link and button.</summary>
    private static (bool Icon, string? Title, string? Description, string? Link, string? Button) Parts(IRenderedComponent<EmptyState> cut) => (
        cut.FindAll("span[aria-hidden='true']").Count == 1,
        cut.FindAll("h3").SingleOrDefault()?.TextContent,
        cut.FindAll("p").SingleOrDefault()?.TextContent,
        cut.FindAll("a").SingleOrDefault()?.TextContent.Trim(),
        cut.FindAll("button").SingleOrDefault()?.TextContent.Trim());

    // B-074: right under a page's h1 (a catalog) the title is an h2; the default h3 sits in a card or a section.
    [TestCase(2, "h2")]
    [TestCase(3, "h3")]
    [TestCase(4, "h4")]
    public void Title_HasTheRequestedHeadingLevel(int level, string element)
    {
        var cut = Render<EmptyState>(p => p.Add(x => x.Title, "Žádné tábory").Add(x => x.TitleLevel, level));

        Assert.That(cut.FindAll("h1, h2, h3, h4, h5, h6").Select(h => h.TagName.ToLowerInvariant()), Is.EqualTo(new[] { element }));
    }

    private static IEnumerable<TestCaseData> Combinations()
    {
        yield return Case("nothing", null, null, null, (false, null, null, null, null));
        yield return Case("empty strings", "", "", "", (false, null, null, null, null));
        yield return Case("icon only", "camping", null, null, (true, null, null, null, null));
        yield return Case("title only", null, "Zatím žádné tábory", null, (false, "Zatím žádné tábory", null, null, null));
        yield return Case("title and description", null, "Žádné přihlášky", "Zkuste změnit filtry.", (false, "Žádné přihlášky", "Zkuste změnit filtry.", null, null));
        yield return Case("all texts", "receipt_long", "Žádné faktury", "Faktury se vytvoří po schválení přihlášky.",
            (true, "Žádné faktury", "Faktury se vytvoří po schválení přihlášky.", null, null));
    }

    private static TestCaseData Case(string name, string? icon, string? title, string? description,
        (bool, string?, string?, string?, string?) expected) =>
        new TestCaseData(icon, title, description, expected).SetArgDisplayNames(name);

    [TestCaseSource(nameof(Combinations))]
    public void RendersOnlyTheGivenParts(string? icon, string? title, string? description, (bool, string?, string?, string?, string?) expected)
    {
        Assert.That(Parts(RenderEmpty(icon, title, description)), Is.EqualTo(expected));
    }

    [Test]
    public void Icon_IsDecorative_AndShowsTheGivenSymbol()
    {
        var icon = RenderEmpty(icon: "camping", title: "Zatím žádné tábory").Find("span");

        Assert.Multiple(() =>
        {
            Assert.That(icon.TextContent, Is.EqualTo("camping"));
            Assert.That(icon.GetAttribute("aria-hidden"), Is.EqualTo("true"));
        });
    }

    // The action is a link when it has a target page (it wins over a callback), a button when it only has a callback,
    // and nothing without either.
    [TestCase("/organizer/camps/create", false, "link")]
    [TestCase("/organizer/camps/create", true, "link")]
    [TestCase(null, true, "button")]
    [TestCase(null, false, "none")]
    public void Action_IsALinkOrAButton(string? href, bool withCallback, string expected)
    {
        var parts = Parts(RenderEmpty(title: "Zatím žádné tábory", actionText: "Vytvořit tábor", actionHref: href, withCallback: withCallback));

        var actual = parts.Link is not null ? "link" : parts.Button is not null ? "button" : "none";
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void ActionLink_LeadsToItsPage()
    {
        var link = RenderEmpty(actionText: "Vytvořit tábor", actionHref: "/organizer/camps/create").Find("a");

        Assert.Multiple(() =>
        {
            Assert.That(link.GetAttribute("href"), Is.EqualTo("/organizer/camps/create"));
            Assert.That(link.TextContent.Trim(), Is.EqualTo("Vytvořit tábor"));
        });
    }

    [Test]
    public void ActionButton_RaisesTheCallbackOnEveryClick()
    {
        var button = RenderEmpty(actionText: "Vystavit fakturu", withCallback: true).Find("button");

        Assert.That(button.GetAttribute("type"), Is.EqualTo("button"));
        button.Click();
        button.Click();

        Assert.That(_actions, Is.EqualTo(2));
    }
}
