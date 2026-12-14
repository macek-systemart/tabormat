using Bunit;
using Tabormat.Frontend.Components.Data;
using static Tabormat.Frontend.Components.Data.StatCard;

namespace Tabormat.Frontend.Tests.Components.Data;

[TestFixture]
public class StatCardTests : BunitContext
{
    private IRenderedComponent<StatCard> RenderCard(StatCardColor iconColor = StatCardColor.Primary, string? badge = null,
        StatCardColor badgeColor = StatCardColor.Primary) =>
        Render<StatCard>(p => p
            .Add(x => x.Title, "Přihlášky")
            .Add(x => x.Value, "1 240")
            .Add(x => x.Icon, "description")
            .Add(x => x.IconColor, iconColor)
            .Add(x => x.Badge, badge)
            .Add(x => x.BadgeColor, badgeColor));

    [Test]
    public void RendersValueTitleAndDecorativeIcon()
    {
        var cut = RenderCard();

        var icon = cut.Find("[data-stat-icon] span");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-stat-value]").TextContent, Is.EqualTo("1 240"));
            Assert.That(cut.Find("[data-stat-title]").TextContent, Is.EqualTo("Přihlášky"));
            Assert.That(icon.TextContent, Is.EqualTo("description"));
            Assert.That(icon.GetAttribute("aria-hidden"), Is.EqualTo("true"));
        });
    }

    // A tile wrapped in a link shows a decorative arrow (phones have no hover ring); a plain tile does not.
    [TestCase(true)]
    [TestCase(false)]
    public void ShowsLinkArrow_RendersADecorativeArrowOnlyForLinkTiles(bool showsLinkArrow)
    {
        var cut = Render<StatCard>(p => p
            .Add(x => x.Title, "Nové přihlášky")
            .Add(x => x.Value, "4")
            .Add(x => x.Icon, "person_add")
            .Add(x => x.ShowsLinkArrow, showsLinkArrow));

        var arrows = cut.FindAll("[data-stat-link-arrow]");
        Assert.That(arrows, Has.Count.EqualTo(showsLinkArrow ? 1 : 0));
        if (showsLinkArrow)
        {
            Assert.That(arrows[0].GetAttribute("aria-hidden"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-stat-value]").TextContent, Is.EqualTo("4"), "the arrow stays outside the value");
        }
    }

    [TestCase(null)]
    [TestCase("")]
    public void NoBadgeText_RendersNoBadge(string? badge)
    {
        Assert.That(RenderCard(badge: badge).FindAll("[data-stat-badge]"), Is.Empty);
    }

    [Test]
    public void BadgeText_RendersTheBadge()
    {
        Assert.That(RenderCard(badge: "+12 %").Find("[data-stat-badge]").TextContent, Is.EqualTo("+12 %"));
    }

    [TestCase(StatCardColor.Primary, "text-primary-strong")]
    [TestCase(StatCardColor.Orange, "text-orange-600")]
    [TestCase(StatCardColor.Red, "text-red-600")]
    [TestCase(StatCardColor.Blue, "text-blue-600")]
    public void IconColor_ColorsTheIcon(StatCardColor color, string expectedClass)
    {
        Assert.That(RenderCard(iconColor: color).Find("[data-stat-icon]").ClassList, Does.Contain(expectedClass));
    }

    [TestCase(StatCardColor.Primary, "bg-status-success-bg")]
    [TestCase(StatCardColor.Orange, "bg-status-warning-bg")]
    [TestCase(StatCardColor.Red, "bg-status-error-bg")]
    [TestCase(StatCardColor.Blue, "bg-status-info-bg")]
    public void BadgeColor_UsesTheStatusToken(StatCardColor color, string expectedClass)
    {
        Assert.That(RenderCard(badge: "Nové", badgeColor: color).Find("[data-stat-badge]").ClassList, Does.Contain(expectedClass));
    }

    // Below sm the card is a compact row (no fixed height, no circle, smaller number); from sm up the 160 px tile with
    // the number in text-4xl.
    [Test]
    public void CompactRowBelowSm_TileFromSm_ValueIsLargerOnTheTile()
    {
        var cut = RenderCard(badge: "Nové");
        var card = cut.Find("div");
        var value = cut.Find("[data-stat-value]");

        Assert.Multiple(() =>
        {
            Assert.That(card.ClassList, Does.Contain("sm:h-40").And.Not.Contain("h-40"));
            Assert.That(card.ClassList, Does.Contain("sm:flex-col"));
            Assert.That(cut.Find("div[aria-hidden=true]").ClassList, Does.Contain("hidden").And.Contain("sm:block"), "the decorative circle only on the tile");
            Assert.That(value.ClassList, Does.Contain("text-4xl").And.Contain("max-sm:text-2xl"));
            Assert.That(value.ParentElement!.QuerySelector("[data-stat-title]"), Is.Not.Null);
            Assert.That(cut.Find("[data-stat-badge]").ClassList, Does.Contain("order-last"), "the badge ends the compact row");
        });
    }
}
