using Bunit;
using Tabormat.Frontend.Components.Data;
using static Tabormat.Frontend.Components.Data.Badge;

namespace Tabormat.Frontend.Tests.Components.Data;

/// <summary>
/// The variant → status design token mapping is the Badge's meaning (contrast is checked on the tokens in
/// Accessibility/DesignTokenContrastTests); size and layout utilities are not asserted.
/// </summary>
[TestFixture]
public class BadgeTests : BunitContext
{
    [Test]
    public void RendersTheTextInOneSpan_WithoutADotByDefault()
    {
        var cut = Render<Badge>(p => p.Add(x => x.Text, "Čeká na schválení"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("span").TextContent.Trim(), Is.EqualTo("Čeká na schválení"));
            Assert.That(cut.FindAll("span"), Has.Count.EqualTo(1));
        });
    }

    [TestCase(BadgeVariant.Success, "bg-status-success-bg", "text-status-success-text", "bg-green-500")]
    [TestCase(BadgeVariant.Warning, "bg-status-warning-bg", "text-status-warning-text", "bg-yellow-500")]
    [TestCase(BadgeVariant.Error, "bg-status-error-bg", "text-status-error-text", "bg-red-500")]
    [TestCase(BadgeVariant.Info, "bg-status-info-bg", "text-status-info-text", "bg-blue-500")]
    [TestCase(BadgeVariant.Neutral, "bg-status-neutral-bg", "text-status-neutral-text", "bg-gray-500")]
    [TestCase(BadgeVariant.Partial, "bg-status-partial-bg", "text-status-partial-text", "bg-teal-500")]
    public void Variant_UsesItsStatusTokens_ForBadgeAndDot(BadgeVariant variant, string background, string text, string dot)
    {
        var cut = Render<Badge>(p => p.Add(x => x.Text, "Stav").Add(x => x.Variant, variant).Add(x => x.DotIndicator, true));

        var badge = cut.Find("span");
        Assert.Multiple(() =>
        {
            Assert.That(badge.ClassList, Does.Contain(background).And.Contain(text));
            Assert.That(cut.Find("span > span").ClassList, Does.Contain(dot));
        });
    }

    [Test]
    public void Default_IsTheNeutralVariant()
    {
        var cut = Render<Badge>(p => p.Add(x => x.Text, "Stav"));

        Assert.That(cut.Find("span").ClassList, Does.Contain("bg-status-neutral-bg"));
    }

    // The dot repeats the colour of the badge; screen readers get the text only.
    [Test]
    public void DotIndicator_IsADecorativeSpanBeforeTheText()
    {
        var cut = Render<Badge>(p => p.Add(x => x.Text, "Aktivní").Add(x => x.DotIndicator, true));

        var badge = cut.Find("span");
        var dot = badge.FirstElementChild!;
        Assert.Multiple(() =>
        {
            Assert.That(dot.GetAttribute("aria-hidden"), Is.EqualTo("true"));
            Assert.That(dot.TextContent, Is.Empty);
            Assert.That(badge.TextContent.Trim(), Is.EqualTo("Aktivní"));
        });
    }
}
