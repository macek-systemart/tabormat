using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>Where an e-mail belongs: the panel of the detail and the dialog that changes it (D-101, D-098).</summary>
[TestFixture]
public class InboxAssignmentTests
{
    private static readonly Guid AutumnCampId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private BunitContext _ctx = null!;
    private InboxDetailApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private List<InboxMessageDetailResponse> _assigned = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxDetailApiClient();
        _notifications = new FakeNotificationService();
        _assigned = new();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<TimeProvider>(TimeProvider.System);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxAssignmentPanel> Render(Action<InboxMessageDetailResponse>? customize = null) =>
        _ctx.Render<InboxAssignmentPanel>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.Message, InboxDetail.Message(customize))
            .Add(x => x.OnAssigned, EventCallback.Factory.Create<InboxMessageDetailResponse>(this, d => _assigned.Add(d))));

    private static void Unassign(InboxMessageDetailResponse m)
    {
        m.ApplicationId = null;
        m.CampId = null;
        m.CampName = null;
        m.ApplicationChildName = null;
        m.AssignmentSource = InboundAssignmentSource.None;
    }

    private static void OpenDialog(IRenderedComponent<InboxAssignmentPanel> cut) => cut.Find("[data-inbox-assign-open]").Click();

    private static void Mode(IRenderedComponent<InboxAssignmentPanel> cut, string mode) =>
        cut.Find($"[data-inbox-assign-mode='{mode}'] input").Change(true);

    private static void Save(IRenderedComponent<InboxAssignmentPanel> cut) => cut.Find("[data-inbox-dialog-save]").Click();

    // ===== The panel =====

    [Test]
    public void AssignedToAnApplication_LinksToItsDetail_AndSaysHowItGotThere()
    {
        var cut = Render();

        var link = cut.Find("[data-inbox-assignment-link]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assignment-state]").GetAttribute("data-inbox-assignment-state"), Is.EqualTo("application"));
            Assert.That(link.TextContent.Trim(), Is.EqualTo("Ondřej Testový · Letní tábor"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{InboxDetail.CampId}/participants/{InboxDetail.ApplicationId}"));
            Assert.That(cut.Find("[data-inbox-assignment-source]").TextContent, Is.EqualTo("Přiřazeno podle vlákna e-mailů."));
        });
    }

    [TestCase(InboundAssignmentSource.Thread, "Přiřazeno podle vlákna e-mailů.")]
    [TestCase(InboundAssignmentSource.Manual, "Přiřazeno ručně.")]
    public void AssignedToAnApplication_NamesTheWayItGotThere(InboundAssignmentSource source, string expected)
    {
        var cut = Render(m => m.AssignmentSource = source);

        Assert.That(cut.Find("[data-inbox-assignment-source]").TextContent, Is.EqualTo(expected));
    }

    [Test]
    public void AssignedToAnEventOnly_LinksToTheEvent()
    {
        var cut = Render(m =>
        {
            m.ApplicationId = null;
            m.ApplicationChildName = null;
            m.AssignmentSource = InboundAssignmentSource.Manual;
        });

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assignment-state]").GetAttribute("data-inbox-assignment-state"), Is.EqualTo("camp"));
            Assert.That(cut.Find("[data-inbox-assignment-link]").GetAttribute("href"), Is.EqualTo($"/organizer/camps/{InboxDetail.CampId}"));
            Assert.That(cut.Find("[data-inbox-assignment-link]").TextContent.Trim(), Is.EqualTo("Letní tábor"));
            Assert.That(cut.FindAll("[data-inbox-assignment-state='camp']")[0].TextContent, Does.Contain("ne ke konkrétní přihlášce"));
        });
    }

    [Test]
    public void Unassigned_SaysSo_AndPointsToTheApplicationsOfTheSender()
    {
        var cut = Render(Unassign);

        var state = cut.Find("[data-inbox-assignment-state]");
        Assert.Multiple(() =>
        {
            Assert.That(state.GetAttribute("data-inbox-assignment-state"), Is.EqualTo("none"));
            Assert.That(state.TextContent, Does.Contain("Zpráva zatím nepatří k žádné přihlášce ani akci."));
            Assert.That(cut.Find("[data-inbox-assignment-suggested]").TextContent, Does.Contain("jedné přihlášky"));
            // UX review D-121: where the application is, not an order to choose it (the match may be only a guardian's address, which nobody verified).
            Assert.That(cut.Find("[data-inbox-assignment-suggested]").TextContent.Trim(),
                Is.EqualTo("Adresa odesílatele je uvedená u jedné přihlášky, najdete ji ve změně přiřazení."));
        });
    }

    [Test]
    public void Unassigned_WithTwoSuggestions_SaysThemInThePlural()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate(), InboxDetail.Candidate(InboxDetail.OtherApplicationId, match: InboxSenderMatch.SecondaryGuardian)];
        });

        Assert.That(cut.Find("[data-inbox-assignment-suggested]").TextContent.Trim(),
            Is.EqualTo("Adresa odesílatele je uvedená u 2 přihlášek, najdete je ve změně přiřazení."));
    }

    [Test]
    public void Unassigned_WithoutSuggestions_HasNoHint()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [];
        });

        Assert.That(cut.FindAll("[data-inbox-assignment-suggested]"), Is.Empty);
    }

    // ===== The dialog =====

    [Test]
    public void Dialog_IsClosedUntilAsked_AndOpensOnTheApplicationOfTheMessage()
    {
        var cut = Render();
        Assert.That(cut.FindAll("[data-inbox-assign]"), Is.Empty);

        OpenDialog(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assign-mode='Application'] input").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("[data-inbox-picker-option] input").HasAttribute("checked"), Is.True);
            Assert.That(cut.FindAll("[data-inbox-assign-mode]").Select(m => m.TextContent.Trim()),
                Is.EqualTo(new[] { "K přihlášce", "Jen k akci", "Nepřiřazovat" }));
        });
    }

    [Test]
    public void Dialog_OfAnEventOnlyMessage_OpensOnTheEventWithItsEventChosen()
    {
        var cut = Render(m => m.ApplicationId = null);

        OpenDialog(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assign-mode='Camp'] input").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("[data-inbox-assign-camp] select").GetAttribute("value"), Is.EqualTo(InboxDetail.CampId.ToString()));
        });
    }

    [Test]
    public void AssigningToAnApplication_SendsIt_ToastsAndHandsOverTheNewDetail()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.Parent)];
        });
        OpenDialog(cut);
        cut.Find("[data-inbox-picker-option] input").Change(true);

        Save(cut);

        Assert.Multiple(() =>
        {
            var request = _api.Assignments.Single();
            Assert.That(request.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
            Assert.That(request.CampId, Is.Null, "the event follows the application");
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zpráva byla přiřazena k přihlášce."));
            Assert.That(_assigned.Single().ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
            Assert.That(cut.FindAll("[data-inbox-assign]"), Is.Empty, "the dialog closes");
        });
    }

    // B-294 (D-103): with two applications of the sender the organizer chooses, so nothing is ticked for him and saving asks for a choice.
    [Test]
    public void AssigningToAnApplication_WithoutChoosingOne_AsksForIt()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate(), InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Eva Druhá")];
        });
        OpenDialog(cut);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-picker-required]").TextContent, Is.EqualTo("Vyberte přihlášku."));
            Assert.That(_api.Assignments, Is.Empty);
        });
    }

    // ===== What the dialog starts with (B-294, D-103) =====

    private static bool AnythingChosen(IRenderedComponent<InboxAssignmentPanel> cut) =>
        cut.FindAll("[data-inbox-picker-option] input").Any(i => i.HasAttribute("checked"));

    [Test]
    public void Dialog_OfAnUnassignedMessage_StartsWithTheOnlyApplicationOfTheSender()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.Parent)];
        });

        OpenDialog(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assign-mode='Application'] input").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("[data-inbox-picker-option] input").HasAttribute("checked"), Is.True);
            Assert.That(cut.FindAll("[data-inbox-picker-required]"), Is.Empty);
        });
    }

    [Test]
    public void Dialog_WithTheOnlyApplicationChosen_SavesWithoutAnExtraClick()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate()];
        });
        OpenDialog(cut);

        Save(cut);

        Assert.That(_api.Assignments.Single().ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }

    [Test]
    public void Dialog_OfAnUnassignedMessage_WithTwoApplicationsOfTheSender_StartsWithNone()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate(), InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Eva Druhá", match: InboxSenderMatch.Parent)];
        });

        OpenDialog(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-picker-option]"), Has.Count.EqualTo(2), "both are offered");
            Assert.That(AnythingChosen(cut), Is.False);
        });
    }

    [Test]
    public void Dialog_OfAnUnassignedMessage_WithoutSuggestions_StartsWithNone()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [];
        });

        OpenDialog(cut);

        Assert.That(AnythingChosen(cut), Is.False);
    }

    // An application the sender has no address in (found by the organizer's own search, or by thread) is not "the sender's application".
    [Test]
    public void Dialog_OfAnUnassignedMessage_StartsWithNone_WhenTheOnlySuggestionIsNotOfTheSender()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.None)];
        });

        OpenDialog(cut);

        Assert.That(AnythingChosen(cut), Is.False);
    }

    // Two suggestions, but only one of them is of the sender: that one is the start.
    [Test]
    public void Dialog_OfAnUnassignedMessage_CountsOnlyTheSuggestionsOfTheSender()
    {
        var cut = Render(m =>
        {
            Unassign(m);
            m.Suggestions = [InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Eva Druhá", match: InboxSenderMatch.None), InboxDetail.Candidate()];
        });

        OpenDialog(cut);

        var chosen = cut.FindAll("[data-inbox-picker-option]").Where(o => o.QuerySelector("input")!.HasAttribute("checked")).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(chosen, Has.Count.EqualTo(1));
            Assert.That(chosen[0].TextContent, Does.Contain("Ondřej Testový"));
        });
    }

    [Test]
    public void AssigningToAnEventOnly_OffersTheOrganizersEvents_InTheOrderOfTheirStart_AndSendsTheChosenOne()
    {
        var cut = Render(Unassign);
        OpenDialog(cut);

        Mode(cut, "Camp");

        Assert.That(cut.FindAll("[data-inbox-assign-camp] option").Select(o => o.TextContent.Trim()),
            Is.EqualTo(new[] { "Vyberte akci…", "Letní tábor", "Podzimní soustředění" }));

        cut.Find("[data-inbox-assign-camp] select").Change(AutumnCampId.ToString());
        Save(cut);

        Assert.Multiple(() =>
        {
            var request = _api.Assignments.Single();
            Assert.That(request.CampId, Is.EqualTo(AutumnCampId));
            Assert.That(request.ApplicationId, Is.Null);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zpráva byla přiřazena k akci."));
        });
    }

    [Test]
    public void AssigningToAnEventOnly_WithoutChoosingOne_AsksForItAtTheField()
    {
        var cut = Render(Unassign);
        OpenDialog(cut);
        Mode(cut, "Camp");

        Save(cut);

        var select = cut.Find("[data-inbox-assign-camp] select");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assign-camp] [role='alert']").TextContent, Is.EqualTo("Vyberte akci."));
            Assert.That(select.GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(_api.Assignments, Is.Empty);
        });
    }

    [Test]
    public void TheEventsOfTheOrganizer_AreLoadedOnceTheyAreNeeded_AndOnlyOnce()
    {
        var cut = Render(Unassign);
        OpenDialog(cut);
        Mode(cut, "Application");
        Assert.That(cut.FindAll("[data-inbox-assign-camp]"), Is.Empty);

        Mode(cut, "Camp");
        Mode(cut, "None");
        Mode(cut, "Camp");

        Assert.That(cut.FindAll("[data-inbox-assign-camp] option"), Has.Count.EqualTo(3));
    }

    [Test]
    public void TakingTheAssignmentBack_SendsNeitherAnApplicationNorAnEvent()
    {
        var cut = Render();
        OpenDialog(cut);

        Mode(cut, "None");
        Assert.That(cut.Find("[data-inbox-assign-none]").TextContent, Does.Contain("Nepřiřazené"));
        Save(cut);

        Assert.Multiple(() =>
        {
            var request = _api.Assignments.Single();
            Assert.That((request.ApplicationId, request.CampId), Is.EqualTo(((Guid?)null, (Guid?)null)));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Přiřazení zprávy bylo zrušeno."));
        });
    }

    [Test]
    public void Assigning_RefusedByTheServer_ShowsItsReason_AndKeepsTheDialogOpen()
    {
        _api.AssignError = ApiErrorResponses.ServiceError(400, "Přihláška nepatří k této akci.");
        var cut = Render();
        OpenDialog(cut);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assign-error]").TextContent, Does.Contain("Přihláška nepatří k této akci."));
            Assert.That(cut.FindAll("[data-inbox-assign]"), Has.Count.EqualTo(1));
            Assert.That(_assigned, Is.Empty);
            Assert.That(_notifications.SuccessMessages, Is.Empty);
        });
    }

    [Test]
    public void Cancel_ClosesTheDialog_AndTheNextOpeningStartsFromTheMessageAgain()
    {
        var cut = Render();
        OpenDialog(cut);
        Mode(cut, "None");

        cut.Find("[data-inbox-dialog-cancel]").Click();
        Assert.That(cut.FindAll("[data-inbox-assign]"), Is.Empty);
        OpenDialog(cut);

        Assert.That(cut.Find("[data-inbox-assign-mode='Application'] input").HasAttribute("checked"), Is.True);
    }

    [Test]
    public void EventsThatCannotBeLoaded_SayWhy()
    {
        var cut = Render(Unassign);
        _api.CampsError = new HttpRequestException("offline");
        OpenDialog(cut);

        Mode(cut, "Camp");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-assign-camp] [role='alert']").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
            Assert.That(cut.FindAll("[data-inbox-assign-camp] select"), Is.Empty);
        });
    }
}
