using NUnit.Framework;
using Tabormat.Frontend.Store.ApplicationNavigation;

namespace Tabormat.Frontend.Tests.Store.ApplicationNavigation;

[TestFixture]
public class ApplicationNavigationReducersTests
{
    private static readonly Guid CampId = Guid.NewGuid();

    // A list of documents names an application once per document: the detail steps over each application once, in the
    // order of its first row.
    [Test]
    public void Set_KeepsTheOrder_WithEachApplicationOnce_AndReplacesThePreviousList()
    {
        var (first, second) = (new ApplicationNavigationItem(CampId, Guid.NewGuid()), new ApplicationNavigationItem(CampId, Guid.NewGuid()));
        var previous = new ApplicationNavigationState
        {
            Items = [new ApplicationNavigationItem(Guid.NewGuid(), Guid.NewGuid())], SourceLabel = "Účastníci", SourceUrl = "/x",
        };

        var state = ApplicationNavigationReducers.ReduceSetApplicationNavigationAction(previous,
            new SetApplicationNavigationAction([second, first, second], "Dokumenty ke kontrole", "/organizer/documents?sort=camp"));

        Assert.Multiple(() =>
        {
            Assert.That(state.Items, Is.EqualTo(new[] { second, first }));
            Assert.That(state.SourceLabel, Is.EqualTo("Dokumenty ke kontrole"));
            Assert.That(state.SourceUrl, Is.EqualTo("/organizer/documents?sort=camp"));
        });
    }
}
