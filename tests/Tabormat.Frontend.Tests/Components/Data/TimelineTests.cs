using Bunit;
using Tabormat.Frontend.Components.Data;
using static Tabormat.Frontend.Components.Data.Timeline;

namespace Tabormat.Frontend.Tests.Components.Data;

[TestFixture]
public class TimelineTests : BunitContext
{
    // A fixed "now" (Timeline takes it as a parameter), so relative times never depend on the clock.
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    private IRenderedComponent<Timeline> RenderTimeline(IReadOnlyList<TimelineItem> items, string? maxHeight = null) =>
        Render<Timeline>(p => p
            .Add(x => x.Items, items)
            .Add(x => x.Now, Now)
            .Add(x => x.MaxHeight, maxHeight));

    private static TimelineItem Item(string title, string? description = null, TimelineIconColor color = TimelineIconColor.Primary,
        TimeSpan? age = null, string icon = "description") =>
        new() { Title = title, Description = description, IconColor = color, Icon = icon, Timestamp = Now - (age ?? TimeSpan.FromMinutes(5)) };

    [Test]
    public void Items_RenderAsAListInOrder_WithTitleDescriptionAndDecorativeIcon()
    {
        var cut = RenderTimeline(new[]
        {
            Item("Přihláška odeslána", "Rodič odeslal přihlášku.", icon: "send"),
            Item("Faktura vystavena", icon: "receipt")
        });

        var items = cut.FindAll("[role=list] > [role=listitem]");
        Assert.Multiple(() =>
        {
            Assert.That(items.Select(i => i.QuerySelector("[data-timeline-title]")!.TextContent), Is.EqualTo(new[] { "Přihláška odeslána", "Faktura vystavena" }));
            Assert.That(items[0].QuerySelector("[data-timeline-description]")!.TextContent, Is.EqualTo("Rodič odeslal přihlášku."));
            Assert.That(items[1].QuerySelector("[data-timeline-description]"), Is.Null, "no empty description paragraph");
            Assert.That(cut.FindAll("[data-timeline-icon] span").Select(s => (s.TextContent, s.GetAttribute("aria-hidden"))),
                Is.EqualTo(new[] { ("send", "true"), ("receipt", "true") }));
        });
    }

    [TestCase("")]
    [TestCase(null)]
    public void BlankDescription_RendersNoParagraph(string? description)
    {
        Assert.That(RenderTimeline(new[] { Item("Událost", description) }).FindAll("[data-timeline-description]"), Is.Empty);
    }

    [TestCase(0, 0)]
    [TestCase(1, 0)]
    [TestCase(2, 1)]
    [TestCase(4, 3)]
    public void Connector_LinksEachItemToTheNext_NotAfterTheLast(int count, int expectedConnectors)
    {
        var items = Enumerable.Range(1, count).Select(i => Item($"Událost {i}")).ToList();

        var cut = RenderTimeline(items);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=listitem]"), Has.Count.EqualTo(count));
            Assert.That(cut.FindAll("[data-timeline-connector]"), Has.Count.EqualTo(expectedConnectors));
        });
    }

    // Czech relative time with its buckets and edges; from 30 days on the date itself.
    [TestCase(0, "právě teď")]
    [TestCase(59, "právě teď")]
    [TestCase(60, "před 1 minutou")]
    [TestCase(2 * 60, "před 2 minutami")]
    [TestCase(45 * 60, "před 45 minutami")]
    [TestCase(59 * 60 + 59, "před 59 minutami")]
    [TestCase(60 * 60, "před 1 hodinou")]
    [TestCase(5 * 3600, "před 5 hodinami")]
    [TestCase(23 * 3600 + 59 * 60, "před 23 hodinami")]
    [TestCase(24 * 3600, "včera")]
    [TestCase(47 * 3600, "včera")]
    [TestCase(48 * 3600, "před 2 dny")]
    [TestCase(6 * 86400, "před 6 dny")]
    [TestCase(7 * 86400, "před 1 týdnem")]
    [TestCase(21 * 86400, "před 3 týdny")]
    [TestCase(29 * 86400, "před 4 týdny")]
    [TestCase(30 * 86400, "16.05.2026")]
    public void Timestamp_IsRelativeToNow(int secondsAgo, string expected)
    {
        var cut = RenderTimeline(new[] { Item("Událost", age: TimeSpan.FromSeconds(secondsAgo)) });

        Assert.That(cut.Find("[data-timestamp]").TextContent, Is.EqualTo(expected));
    }

    [TestCase(TimelineIconColor.Primary, "text-primary-strong")]
    [TestCase(TimelineIconColor.Success, "bg-status-success-bg")]
    [TestCase(TimelineIconColor.Warning, "bg-status-warning-bg")]
    [TestCase(TimelineIconColor.Error, "bg-status-error-bg")]
    [TestCase(TimelineIconColor.Info, "bg-status-info-bg")]
    [TestCase(TimelineIconColor.Neutral, "bg-status-neutral-bg")]
    public void IconColor_UsesItsToken(TimelineIconColor color, string expectedClass)
    {
        Assert.That(RenderTimeline(new[] { Item("Událost", color: color) }).Find("[data-timeline-icon]").ClassList, Does.Contain(expectedClass));
    }

    [TestCase(null, "")]
    [TestCase("320px", "max-height: 320px")]
    public void MaxHeight_LimitsTheList(string? maxHeight, string expectedStyle)
    {
        Assert.That(RenderTimeline(new[] { Item("Událost") }, maxHeight).Find("[role=list]").GetAttribute("style"), Is.EqualTo(expectedStyle));
    }
}
