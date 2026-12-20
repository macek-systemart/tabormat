using Tabormat.Frontend.Store.Catalog;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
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

    // The single event mode: the answer carries the event (or the text) the home page shows instead of the catalog.
    [Test]
    public void CatalogLoaded_KeepsTheSingleEventOfTheInstance()
    {
        var home = new SingleEventHomeResponse { Text = "Teď nic nevypisujeme.", OrganizationName = "Orlíci z.s." };

        var result = CatalogReducers.ReduceCatalogLoadedAction(new CatalogState(), new CatalogLoadedAction([EventType.Camp], home));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsResolved, Is.True);
            Assert.That(result.SingleEvent, Is.SameAs(home));
            Assert.That(result.CatalogEventType, Is.EqualTo(EventType.Camp), "the word of the catalog stays what it was");
        });
    }

    [Test]
    public void CatalogLoaded_WithoutTheMode_HasNoSingleEvent()
    {
        var result = CatalogReducers.ReduceCatalogLoadedAction(new CatalogState(), new CatalogLoadedAction([EventType.Camp]));

        Assert.That(result.SingleEvent, Is.Null);
    }

    [Test]
    public void CatalogFailed_ResolvesWithoutTypes()
    {
        var result = CatalogReducers.ReduceCatalogFailedAction(new CatalogState());

        Assert.Multiple(() =>
        {
            Assert.That(result.IsResolved, Is.True);
            Assert.That(result.SingleEvent, Is.Null, "a failed answer shows the catalog");
            Assert.That(result.CatalogEventType, Is.EqualTo(EventTypeLabelService.Neutral));
        });
    }

    // A failed read of a page that asks again leaves what the store already holds: the old event is better than none.
    [Test]
    public void CatalogFailed_KeepsTheSingleEventAndTheTypesTheStoreHeld()
    {
        var home = new SingleEventHomeResponse { Text = "Teď nic nevypisujeme.", OrganizationName = "Orlíci z.s." };
        var held = CatalogReducers.ReduceCatalogLoadedAction(new CatalogState(), new CatalogLoadedAction([EventType.Camp], home));

        var result = CatalogReducers.ReduceCatalogFailedAction(held);

        Assert.Multiple(() =>
        {
            Assert.That(result.SingleEvent, Is.SameAs(home));
            Assert.That(result.CatalogEventType, Is.EqualTo(EventType.Camp));
            Assert.That(result.IsResolved, Is.True);
        });
    }
}
