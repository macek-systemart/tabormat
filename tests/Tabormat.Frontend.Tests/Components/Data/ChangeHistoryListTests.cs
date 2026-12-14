using Bunit;
using Tabormat.Frontend.Components.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Data;

/// <summary>
/// The history of the changes of a sent application (D-144): who, when and which field; the values only where the field is not
/// sensitive. A sensitive field says only "změněno", whatever the row carries.
/// </summary>
[TestFixture]
public class ChangeHistoryListTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static ApplicationChangeLogItemResponse Item(string label, ChangeActor actor = ChangeActor.Parent, string? oldValue = "stará", string? newValue = "nová", bool hidden = false) => new()
    {
        Id = Guid.NewGuid(),
        ChangedAt = new DateTime(2026, 7, 1, 10, 30, 0, DateTimeKind.Utc),
        Actor = actor,
        FieldLabel = label,
        OldValue = oldValue,
        NewValue = newValue,
        ValuesHidden = hidden
    };

    private IRenderedComponent<ChangeHistoryList> Render(params ApplicationChangeLogItemResponse[] items) =>
        _ctx.Render<ChangeHistoryList>(p => p.Add(x => x.Items, items));

    [Test]
    public void AChange_ShowsTheFieldTheActorAndFromWhatToWhat()
    {
        var cut = Render(Item("Telefon: Jana Nováková", ChangeActor.Parent, "111 222 333", "444 555 666"));

        var row = cut.Find("[data-change-history-item]");
        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-change-field]")!.TextContent, Is.EqualTo("Telefon: Jana Nováková"));
            Assert.That(row.TextContent, Does.Contain("Rodič"));
            Assert.That(row.QuerySelector("[data-change-values]")!.TextContent, Does.Contain("111 222 333").And.Contain("444 555 666"));
            Assert.That(row.QuerySelector("[data-change-hidden]"), Is.Null);
            Assert.That(cut.Find("ol").GetAttribute("aria-label"), Is.EqualTo("Historie změn přihlášky"));
        });
    }

    [Test]
    public void TheTimeIsShownInPragueTime()
    {
        var cut = Render(Item("Telefon"));

        Assert.That(cut.Find("[data-change-time]").TextContent, Does.Contain("12:30"), "10:30 UTC in the summer is 12:30 in Prague");
    }

    [Test]
    public void ASensitiveField_SaysOnlyThatItChanged_AndShowsNoValue()
    {
        const string leaked = "tohle-se-nesmi-ukazat";
        var cut = Render(Item("Rodné číslo", ChangeActor.Correction, leaked, leaked, hidden: true));

        var row = cut.Find("[data-change-history-item]");
        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-change-hidden]")!.TextContent, Is.EqualTo("změněno"));
            Assert.That(row.QuerySelector("[data-change-values]"), Is.Null);
            Assert.That(cut.Markup, Does.Not.Contain(leaked), "a row that carries a value for a hidden field still shows none");
        });
    }

    [TestCase(ChangeActor.Parent, "Rodič")]
    [TestCase(ChangeActor.Organizer, "Pořadatel")]
    [TestCase(ChangeActor.Correction, "Schválená oprava")]
    public void TheActor_IsNamedInCzech(ChangeActor actor, string expected)
    {
        var cut = Render(Item("Pole", actor));

        Assert.That(cut.Find("[data-change-history-item]").TextContent, Does.Contain(expected));
    }

    [Test]
    public void AnEmptyValue_IsSaidInWords()
    {
        var cut = Render(Item("Poznámka", oldValue: null, newValue: "nová"));

        Assert.That(cut.Find("[data-change-values]").TextContent, Does.Contain("(prázdné)"));
    }

    [Test]
    public void TheRowsKeepTheOrderTheyCameIn()
    {
        var cut = Render(Item("První"), Item("Druhá"), Item("Třetí"));

        Assert.That(cut.FindAll("[data-change-field]").Select(e => e.TextContent), Is.EqualTo(new[] { "První", "Druhá", "Třetí" }));
    }
}
