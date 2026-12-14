using Bunit;
using Tabormat.Frontend.Components.Parent;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Parent;

/// <summary>
/// "Co ještě chybí" of a parent (D-124): what he is missing first, with the place where he resolves it, then what waits for the organizer, then what is done; the label of the list says how many
/// items are missing or that everything is done, and says nothing where nothing was counted. The server counts; the card only shows it.
/// </summary>
[TestFixture]
public class ParentReadinessCardTests
{
    private static readonly Guid ApplicationId = Guid.NewGuid();

    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static ReadinessItemResponse Item(ReadinessItemKind kind, ReadinessSeverity severity, string label, string? detail = null, string? actionUrl = null) =>
        new() { Kind = kind, Severity = severity, Label = label, Detail = detail, ActionUrl = actionUrl };

    private static ApplicationReadinessResponse Readiness(bool applicable = true, params ReadinessItemResponse[] items) => new()
    {
        ApplicationId = ApplicationId,
        IsApplicable = applicable,
        MissingCount = items.Count(i => i.Severity == ReadinessSeverity.Missing),
        WaitingCount = items.Count(i => i.Severity == ReadinessSeverity.Waiting),
        IsReady = applicable && items.All(i => i.Severity == ReadinessSeverity.Done),
        Items = [.. items],
    };

    private IRenderedComponent<ParentReadinessCard> Render(ApplicationReadinessResponse? readiness, Action<string>? onOpenTab = null) =>
        _ctx.Render<ParentReadinessCard>(p => p
            .Add(x => x.Readiness, readiness)
            .Add(x => x.OnOpenTab, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<string>(this, onOpenTab ?? (_ => { }))));

    [Test]
    public void WhatIsMissing_IsListedFirst_ThenWhatWaitsForTheOrganizer_ThenWhatIsDone()
    {
        var cut = Render(Readiness(true,
            Item(ReadinessItemKind.DocumentMissing, ReadinessSeverity.Missing, "Chybí dokument „Posudek“", actionUrl: $"/parent/applications/{ApplicationId}?tab=documents"),
            Item(ReadinessItemKind.DocumentPendingReview, ReadinessSeverity.Waiting, "Posudek čeká na kontrolu"),
            Item(ReadinessItemKind.CompletionRequested, ReadinessSeverity.Done, "Přihláška je doplněná")));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-readiness-card]").GetAttribute("data-readiness-state"), Is.EqualTo("missing"));
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Co ještě chybí"));
            Assert.That(cut.Find("[data-readiness-summary]").TextContent, Does.Contain("1 položka"));
            Assert.That(cut.FindAll("[data-readiness-group]").Select(g => g.GetAttribute("data-readiness-group")), Is.EqualTo(new[] { "missing", "waiting", "done" }));
            Assert.That(cut.FindAll("[data-readiness-item]").Select(i => i.GetAttribute("data-severity")), Is.EqualTo(new[] { "Missing", "Waiting", "Done" }));
            Assert.That(cut.FindAll("[data-readiness-action]"), Has.Count.EqualTo(1), "only the item that is the parent's turn has an action");
        });
    }

    [Test]
    public void AnActionOfTheSameApplication_OpensTheTabOnThePage_AndAnotherPageIsALink()
    {
        string? opened = null;
        var cut = Render(Readiness(true,
            Item(ReadinessItemKind.DocumentMissing, ReadinessSeverity.Missing, "Chybí dokument", actionUrl: $"/parent/applications/{ApplicationId}?tab=documents"),
            Item(ReadinessItemKind.CompletionRequested, ReadinessSeverity.Missing, "Doplňte přihlášku", actionUrl: $"/parent/applications/{ApplicationId}/edit")),
            tab => opened = tab);

        var actions = cut.FindAll("[data-readiness-action]");
        Assert.That(actions.Select(a => a.TagName), Is.EqualTo(new[] { "BUTTON", "A" }));
        actions[0].Click();

        Assert.Multiple(() =>
        {
            Assert.That(opened, Is.EqualTo("documents"));
            Assert.That(actions[1].GetAttribute("href"), Is.EqualTo($"/parent/applications/{ApplicationId}/edit"));
        });
    }

    [Test]
    public void WhenNothingIsMissing_TheCardSaysEverythingIsInOrder_WithoutAHeadingOfTheDoneGroup()
    {
        var cut = Render(Readiness(true, Item(ReadinessItemKind.InvoiceUnpaid, ReadinessSeverity.Done, "Faktura je uhrazená")));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-readiness-card]").GetAttribute("data-readiness-state"), Is.EqualTo("ready"));
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Vše je v pořádku"));
            Assert.That(cut.Find("[data-readiness-summary]").TextContent, Does.Contain("Nic dalšího"));
            Assert.That(cut.FindAll("[data-readiness-group] h3"), Is.Empty);
        });
    }

    [Test]
    public void WhenOnlyTheOrganizersTurnIsLeft_TheCardSaysSo()
    {
        var cut = Render(Readiness(true, Item(ReadinessItemKind.DocumentPendingReview, ReadinessSeverity.Waiting, "Posudek čeká na kontrolu")));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-readiness-card]").GetAttribute("data-readiness-state"), Is.EqualTo("waiting"));
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Co ještě chybí"));
            Assert.That(cut.Find("[data-readiness-summary]").TextContent, Does.Contain("pořadatel"));
        });
    }

    [Test]
    public void TheDetailIsShownAsPlainText_NotAsMarkup()
    {
        var cut = Render(Readiness(true, Item(ReadinessItemKind.DocumentRejected, ReadinessSeverity.Missing, "Posudek byl odmítnut", "<b>Nečitelný</b> sken")));

        var detail = cut.Find("[data-readiness-detail]");
        Assert.Multiple(() =>
        {
            Assert.That(detail.TextContent, Is.EqualTo("<b>Nečitelný</b> sken"));
            Assert.That(detail.QuerySelector("b"), Is.Null);
        });
    }

    [Test]
    public void AnItemOfAKindThisVersionDoesNotKnow_IsShownAsItIs()
    {
        var cut = Render(Readiness(true, Item((ReadinessItemKind)999, ReadinessSeverity.Missing, "Něco nového")));

        Assert.That(cut.Find("[data-readiness-item]").TextContent, Does.Contain("Něco nového"));
    }

    [Test]
    public void AnApplicationTheReadinessDoesNotApplyTo_ShowsNoCard_AndAMissingAnswerShowsNone()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Render(Readiness(false)).FindAll("[data-readiness-card]"), Is.Empty);
            Assert.That(Render(null).FindAll("[data-readiness-card]"), Is.Empty);
        });
    }

    [TestCase(0, "done", "Vše hotovo")]
    [TestCase(1, "missing", "Chybí 1 položka")]
    [TestCase(3, "missing", "Chybí 3 položky")]
    [TestCase(5, "missing", "Chybí 5 položek")]
    public void TheLabelOfTheList_SaysHowManyItemsAreMissing_OrThatEverythingIsDone(int count, string state, string text)
    {
        var cut = _ctx.Render<ReadinessBadge>(p => p.Add(x => x.MissingCount, count));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-readiness-badge]").GetAttribute("data-readiness-badge"), Is.EqualTo(state));
            Assert.That(cut.Find("[data-readiness-badge]").TextContent.Trim(), Is.EqualTo(text));
        });
    }

    [Test]
    public void TheLabelOfTheList_SaysNothing_WhereNothingWasCounted()
    {
        var cut = _ctx.Render<ReadinessBadge>(p => p.Add(x => x.MissingCount, (int?)null));

        Assert.That(cut.FindAll("[data-readiness-badge]"), Is.Empty, "it never says \"Vše hotovo\" about what it did not count");
    }

    [TestCase("/parent/applications/{0}?tab=documents", "documents")]
    [TestCase("/parent/applications/{0}?tab=Invoices", "invoices")]
    [TestCase("/parent/applications/{0}/edit", null)]
    [TestCase("/parent/applications/{0}?tab=", null)]
    [TestCase("/parent/applications/{0}?tab=documents&x=1", null)]
    [TestCase("/organizer/applications/{0}?tab=documents", null)]
    [TestCase(null, null)]
    public void TheTabOfTheSameApplication_IsReadOnlyFromThePathOfThisApplication(string? pattern, string? expected)
    {
        var url = pattern is null ? null : string.Format(pattern, ApplicationId);

        Assert.That(ReadinessLinks.SameApplicationTab(url, ApplicationId), Is.EqualTo(expected));
        Assert.That(ReadinessLinks.SameApplicationTab(url, Guid.NewGuid()), Is.Null, "an item of another application is never opened here");
    }
}
