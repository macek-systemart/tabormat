using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>
/// Historie změn (ApplicationChangeHistoryTab, D-144): what a parent and the organizer changed in the application after it was sent,
/// loaded when the tab is opened; a sensitive field says only that it changed.
/// </summary>
[TestFixture]
public class ApplicationChangeHistoryTabTests : ApplicationDetailTestBase
{
    private IRenderedComponent<ApplicationDetailPage> RenderHistoryTab()
    {
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Historie změn")).Click();
        return cut;
    }

    private static ApplicationChangeLogItemResponse Item(string label, ChangeActor actor, string? oldValue, string? newValue, bool hidden = false) => new()
    {
        Id = Guid.NewGuid(),
        ChangedAt = new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc),
        Actor = actor,
        FieldLabel = label,
        OldValue = oldValue,
        NewValue = newValue,
        ValuesHidden = hidden
    };

    [Test]
    public void TheTab_LoadsOnlyWhenOpened()
    {
        var cut = Render();

        Assert.That(_apiClient.ChangeLogCallCount, Is.EqualTo(0));

        cut.FindAll("button").First(b => b.TextContent.Contains("Historie změn")).Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.ChangeLogCallCount, Is.EqualTo(1)));
    }

    [Test]
    public void WithoutAnyChange_TheTabSaysSo()
    {
        var cut = RenderHistoryTab();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Zatím žádné změny")));
    }

    [Test]
    public void TheChanges_AreListedWithTheActorAndTheValues()
    {
        _apiClient.ChangeLogResult =
        [
            Item("Telefon: Marie Nováková", ChangeActor.Parent, "111222333", "777888999"),
            Item("Poznámka", ChangeActor.Organizer, null, "vyřízeno")
        ];

        var cut = RenderHistoryTab();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-change-history-item]"), Has.Count.EqualTo(2)));
        var text = cut.Find("[data-change-history]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Telefon: Marie Nováková").And.Contain("Rodič").And.Contain("777888999"));
            Assert.That(text, Does.Contain("Pořadatel").And.Contain("(prázdné)"));
        });
    }

    [Test]
    public void ASensitiveField_ShowsNoValue_EvenIfTheRowCarriesOne()
    {
        const string leaked = "hodnota-citliveho-pole";
        _apiClient.ChangeLogResult = [Item("Pojišťovna", ChangeActor.Correction, leaked, leaked, hidden: true)];

        var cut = RenderHistoryTab();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-change-hidden]").TextContent, Is.EqualTo("změněno")));
        Assert.That(cut.Markup, Does.Not.Contain(leaked));
    }

    [Test]
    public void AFailedLoad_ShowsTheErrorOfTheTab()
    {
        _apiClient.ChangeLogFailure = ApiErrorResponses.ServiceError(500, "Server selhal.");

        var cut = RenderHistoryTab();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Historie změn se nepodařilo načíst.")));
        Assert.That(cut.FindAll("[data-change-history-item]"), Is.Empty);
    }
}
