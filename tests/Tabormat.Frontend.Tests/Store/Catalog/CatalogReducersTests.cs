using Tabormat.Frontend.Store.Catalog;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.Catalog;

[TestFixture]
public class CatalogReducersTests
{
    // D-092: before the answer comes the catalog is named "akce"; the answer (or its failure) settles the word.
    [Test]
    public void NothingYet_IsUnresolved_AndTheCatalogIsNamedAkce()
    {
        var state = new CatalogState();

        Assert.Multiple(() =>
        {
            Assert.That(state.IsResolved, Is.False);
            Assert.That(state.CatalogEventTypes, Is.Null);
            Assert.That(state.CatalogEventType, Is.EqualTo(EventTypeLabelService.Neutral));
        });
    }

    [Test]
    public void CatalogLoaded_ResolvesTheCatalogByTheTypesItOffers()
    {
        var result = CatalogReducers.ReduceCatalogLoadedAction(new CatalogState(),
            new CatalogLoadedAction([EventType.Training, EventType.Training]));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsResolved, Is.True);
            Assert.That(result.CatalogEventType, Is.EqualTo(EventType.Training));
        });
    }

    [TestCase(new[] { EventType.Camp, EventType.Training }, EventType.Other)]
    [TestCase(new[] { EventType.Camp }, EventType.Camp)]
    public void CatalogLoaded_CatalogOfOneTypeKeepsItsWord_MixedOneIsAkce(EventType[] offered, EventType expected)
    {
        var result = CatalogReducers.ReduceCatalogLoadedAction(new CatalogState(), new CatalogLoadedAction(offered));

        Assert.That(result.CatalogEventType, Is.EqualTo(expected));
    }

    [Test]
    public void CatalogLoaded_EmptyCatalog_ReadsAsCamps()
    {
        var result = CatalogReducers.ReduceCatalogLoadedAction(new CatalogState(), new CatalogLoadedAction([]));

        Assert.That(result.CatalogEventType, Is.EqualTo(EventType.Camp));
    }

    [Test]
    public void CatalogLoaded_AnAnswerWithoutTheTypes_StaysAkce()
    {
        var result = CatalogReducers.ReduceCatalogLoadedAction(new CatalogState(), new CatalogLoadedAction());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsResolved, Is.True);
            Assert.That(result.CatalogEventType, Is.EqualTo(EventTypeLabelService.Neutral));
        });
    }

    [Test]
    public void CatalogFailed_ResolvesWithoutTypes()
    {
        var result = CatalogReducers.ReduceCatalogFailedAction(new CatalogState());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsResolved, Is.True);
            Assert.That(result.CatalogEventType, Is.EqualTo(EventTypeLabelService.Neutral));
        });
    }
}
