using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>"Předchozí / Další" of the organizer's application detail along the list it was opened from (B-032).</summary>
[TestFixture]
public class ApplicationNavigatorTests
{
    private static readonly Guid SummerCamp = Guid.NewGuid();
    private static readonly Guid AutumnCamp = Guid.NewGuid();
    private static readonly ApplicationNavigationItem First = new(SummerCamp, Guid.NewGuid());
    private static readonly ApplicationNavigationItem Second = new(AutumnCamp, Guid.NewGuid());
    private static readonly ApplicationNavigationItem Third = new(SummerCamp, Guid.NewGuid());

    private BunitContext _ctx = null!;
    private FakeState<ApplicationNavigationState> _state = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _state = new FakeState<ApplicationNavigationState>(new ApplicationNavigationState
        {
            Items = [First, Second, Third], SourceLabel = "Přihlášky", SourceUrl = "/organizer/applications?status=New",
        });
        _ctx.Services.AddSingleton<IState<ApplicationNavigationState>>(_state);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ApplicationNavigator> Render(ApplicationNavigationItem current, string? tab = "child") =>
        _ctx.Render<ApplicationNavigator>(p => p
            .Add(x => x.CampId, current.CampId)
            .Add(x => x.ApplicationId, current.ApplicationId)
            .Add(x => x.ActiveTab, tab));

    [Test]
    public void Middle_LinksBothNeighbours_InTheirCamps_AndTheListBack()
    {
        var cut = Render(Second);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("a[data-navigator-previous]").GetAttribute("href"),
                Is.EqualTo($"/organizer/camps/{SummerCamp}/participants/{First.ApplicationId}"));
            Assert.That(cut.Find("a[data-navigator-next]").GetAttribute("href"),
                Is.EqualTo($"/organizer/camps/{SummerCamp}/participants/{Third.ApplicationId}"));
            Assert.That(cut.Find("[data-navigator-position]").TextContent, Does.Contain("2 z 3"));
            Assert.That(cut.Find("a[data-navigator-source]").GetAttribute("href"), Is.EqualTo("/organizer/applications?status=New"));
            Assert.That(cut.Find("a[data-navigator-source]").TextContent, Is.EqualTo("Přihlášky"));
            Assert.That(cut.Find("nav").GetAttribute("aria-label"), Is.EqualTo("Procházení přihlášek"));
        });
    }

    [Test]
    public void Ends_HaveNoLinkBeyondTheList()
    {
        var first = Render(First);
        Assert.That(first.FindAll("a[data-navigator-previous]"), Is.Empty);
        Assert.That(first.Find("button[data-navigator-previous]").HasAttribute("disabled"), Is.True);
        Assert.That(first.FindAll("a[data-navigator-next]"), Has.Count.EqualTo(1));

        var last = Render(Third);
        Assert.That(last.FindAll("a[data-navigator-next]"), Is.Empty);
        Assert.That(last.Find("button[data-navigator-next]").HasAttribute("disabled"), Is.True);
        Assert.That(last.FindAll("a[data-navigator-previous]"), Has.Count.EqualTo(1));
    }

    // A review of documents goes on with the next application's documents.
    [Test]
    public void TheNeighbourOpensOnTheSameTab()
    {
        var cut = Render(First, tab: "documents");

        Assert.That(cut.Find("a[data-navigator-next]").GetAttribute("href"),
            Is.EqualTo($"/organizer/camps/{AutumnCamp}/participants/{Second.ApplicationId}?tab=documents"));
    }

    // A reload, a shared link or an application the list does not contain (also the same id under another camp).
    [Test]
    public void ApplicationOutsideTheList_ShowsNothing()
    {
        Assert.That(Render(new ApplicationNavigationItem(SummerCamp, Guid.NewGuid())).Markup.Trim(), Is.Empty);
        Assert.That(Render(new ApplicationNavigationItem(AutumnCamp, First.ApplicationId)).Markup.Trim(), Is.Empty);

        _state.Value = new ApplicationNavigationState();
        Assert.That(Render(First).Markup.Trim(), Is.Empty);
    }
}
