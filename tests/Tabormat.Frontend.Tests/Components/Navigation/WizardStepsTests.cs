using Bunit;
using Tabormat.Frontend.Components.Navigation;
using static Tabormat.Frontend.Components.Navigation.WizardSteps;

namespace Tabormat.Frontend.Tests.Components.Navigation;

[TestFixture]
public class WizardStepsTests : BunitContext
{
    private readonly List<int> _clickedSteps = new();

    // NUnit reuses the fixture instance for every test.
    [SetUp]
    public void ResetClicks() => _clickedSteps.Clear();

    private static IReadOnlyList<WizardStep> Steps(int count) =>
        Enumerable.Range(1, count).Select(i => new WizardStep($"icon{i}", $"Krok {i}", i % 2 == 1 ? $"Popis {i}" : null)).ToList();

    private IRenderedComponent<WizardSteps> RenderSteps(int count, int current) =>
        Render<WizardSteps>(p => p
            .Add(x => x.Steps, Steps(count))
            .Add(x => x.CurrentStep, current)
            .Add(x => x.OnStepClick, step => _clickedSteps.Add(step)));

    /// <summary>"done", "current" or "future" for every step, read from what the user can do with it.</summary>
    private static IEnumerable<string> States(IRenderedComponent<WizardSteps> cut) =>
        cut.Find("nav").Children.Skip(1).Select(e =>
            e.TagName == "BUTTON" ? "done" : e.GetAttribute("aria-current") == "step" ? "current" : "future");

    [Test]
    public void IsANamedNavigation()
    {
        Assert.That(RenderSteps(3, 0).Find("nav").GetAttribute("aria-label"), Is.EqualTo("Průvodce kroky"));
    }

    [TestCase(1, 0, 0)]
    [TestCase(2, 1, 50)]
    [TestCase(3, 2, 67)]
    [TestCase(4, 2, 50)]
    [TestCase(5, 3, 60)]
    [TestCase(3, 3, 100)]
    [TestCase(0, 0, 0)]
    public void Completion_IsTheShareOfFinishedSteps(int count, int current, int expectedPercent)
    {
        var cut = RenderSteps(count, current);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("nav p").TextContent, Is.EqualTo($"Dokončeno {expectedPercent} %"));
            Assert.That(cut.Find("[style^='width']").GetAttribute("style"), Is.EqualTo($"width: {expectedPercent}%"));
            Assert.That(cut.Instance.CompletionPercentage, Is.EqualTo(expectedPercent));
        });
    }

    [TestCase(3, 0, new[] { "current", "future", "future" })]
    [TestCase(3, 1, new[] { "done", "current", "future" })]
    [TestCase(4, 3, new[] { "done", "done", "done", "current" })]
    [TestCase(3, 3, new[] { "done", "done", "done" })]
    [TestCase(1, 0, new[] { "current" })]
    public void StepsBeforeTheCurrentAreDone_AfterItFuture(int count, int current, string[] expected)
    {
        Assert.That(States(RenderSteps(count, current)), Is.EqualTo(expected));
    }

    [Test]
    public void DoneStep_IsANamedButton_WithACheckInsteadOfItsIcon()
    {
        var done = RenderSteps(3, 1).Find("nav > button");

        Assert.Multiple(() =>
        {
            Assert.That(done.GetAttribute("type"), Is.EqualTo("button"));
            Assert.That(done.GetAttribute("aria-label"), Is.EqualTo("Krok 1 (dokončeno)"));
            Assert.That(done.QuerySelector("span")!.TextContent, Is.EqualTo("check_circle"));
        });
    }

    [Test]
    public void CurrentAndFutureSteps_ShowTheirIconTitleAndDescription()
    {
        var cut = RenderSteps(3, 1);

        var current = cut.Find("[aria-current='step']");
        var future = cut.Find("nav").Children[3];
        Assert.Multiple(() =>
        {
            Assert.That(current.QuerySelector("span")!.TextContent, Is.EqualTo("icon2"));
            Assert.That(current.QuerySelectorAll("p").Select(p => p.TextContent), Is.EqualTo(new[] { "Krok 2" }), "no empty description");
            Assert.That(future.QuerySelector("span")!.TextContent, Is.EqualTo("icon3"));
            Assert.That(future.QuerySelectorAll("p").Select(p => p.TextContent), Is.EqualTo(new[] { "Krok 3", "Popis 3" }));
        });
    }

    [Test]
    public void ClickingADoneStep_RequestsThatStep()
    {
        var cut = RenderSteps(4, 3);

        cut.FindAll("nav > button")[1].Click();

        Assert.That(_clickedSteps, Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void DoneStep_WithoutCallback_DoesNotThrow()
    {
        var cut = Render<WizardSteps>(p => p.Add(x => x.Steps, Steps(2)).Add(x => x.CurrentStep, 1));

        Assert.DoesNotThrow(() => cut.Find("nav > button").Click());
    }
}
