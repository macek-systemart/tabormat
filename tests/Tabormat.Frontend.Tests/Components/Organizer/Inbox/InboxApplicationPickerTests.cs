using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>The picker of an application for an e-mail (D-101): the suggestions by the sender, the search, the sender's match.</summary>
[TestFixture]
public class InboxApplicationPickerTests
{
    private static readonly Guid SearchedId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private BunitContext _ctx = null!;
    private InboxDetailApiClient _api = null!;
    private FakeTimeProvider _time = null!;
    private List<InboxApplicationCandidateResponse?> _chosen = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxDetailApiClient();
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        _chosen = new();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<TimeProvider>(_time);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxApplicationPicker> Render(
        IReadOnlyList<InboxApplicationCandidateResponse>? suggestions = null,
        InboxApplicationCandidateResponse? selected = null,
        string? error = null) =>
        _ctx.Render<InboxApplicationPicker>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.EmailId, InboxDetail.EmailId)
            .Add(x => x.Suggestions, suggestions ?? new[] { InboxDetail.Candidate() })
            .Add(x => x.Selected, selected)
            .Add(x => x.ErrorMessage, error)
            .Add(x => x.SelectedChanged, EventCallback.Factory.Create<InboxApplicationCandidateResponse?>(this, c => _chosen.Add(c))));

    private static InboxApplicationCandidateResponse Searched(string child = "Eliška Hledaná", InboxSenderMatch match = InboxSenderMatch.None) =>
        InboxDetail.Candidate(SearchedId, child, "Podzimní soustředění", match);

    private void Search(IRenderedComponent<InboxApplicationPicker> cut, string term)
    {
        cut.Find("input[type=text]").Input(term);
        _time.Advance(SearchInput.DebounceDelay);
    }

    [Test]
    public void ListsTheSuggestions_WithTheChildTheEventTheStatusAndWhoTheSenderIs()
    {
        var cut = Render([
            InboxDetail.Candidate(match: InboxSenderMatch.Parent),
            InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Marie Testová", "Podzimní soustředění", InboxSenderMatch.SecondaryGuardian),
        ]);

        var options = cut.FindAll("[data-inbox-picker-option]");
        Assert.Multiple(() =>
        {
            Assert.That(options, Has.Count.EqualTo(2));
            Assert.That(options[0].TextContent, Does.Contain("Ondřej Testový · Letní tábor"));
            Assert.That(options[0].TextContent, Does.Contain("Schváleno"));
            Assert.That(options[0].QuerySelector("[data-inbox-picker-match]")!.TextContent, Does.Contain("Odesílatel je rodič"));
            Assert.That(options[1].QuerySelector("[data-inbox-picker-match]")!.TextContent, Is.EqualTo("Neověřená adresa zástupce"), "D-121: a guardian's address is no proof of who the sender is; a label, not a sentence (UX review)");
            Assert.That(options[0].QuerySelector("[data-inbox-picker-match] span")!.ClassName, Is.Not.EqualTo(options[1].QuerySelector("[data-inbox-picker-match] span")!.ClassName), "the unverified match does not look like the parent's");
        });
    }

    [Test]
    public void ACandidateTheSenderIsNobodyOf_HasNoMatchBadge()
    {
        var cut = Render([InboxDetail.Candidate(match: InboxSenderMatch.None)]);

        Assert.That(cut.FindAll("[data-inbox-picker-match]"), Is.Empty);
    }

    [Test]
    public void WithoutSuggestions_SaysToSearch()
    {
        var cut = Render([]);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-picker-empty]").TextContent, Does.Contain("Podle odesílatele se žádná přihláška nenašla"));
            Assert.That(cut.FindAll("[data-inbox-picker-list]"), Is.Empty);
        });
    }

    [Test]
    public void Choosing_ReportsTheCandidate_AndTheSelectedOneIsChecked()
    {
        var second = InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Marie Testová");
        var cut = Render([InboxDetail.Candidate(), second], selected: second);
        var radios = cut.FindAll("[data-inbox-picker-option] input[type=radio]");
        Assert.That(radios.Select(r => r.HasAttribute("checked")), Is.EqualTo(new[] { false, true }));

        radios[0].Change(true);

        Assert.That(_chosen.Single()!.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }

    [Test]
    public void Search_LooksForApplicationsOfTheOrganizer_AfterTheTyping_AndShowsWhatItFinds()
    {
        _api.SearchResults["Eliš"] = [Searched()];
        var cut = Render();

        Search(cut, "Eliš");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-inbox-picker-option]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Searches, Is.EqualTo(new[] { "Eliš" }));
            Assert.That(cut.Find("[data-inbox-picker-option]").TextContent, Does.Contain("Eliška Hledaná · Podzimní soustředění"));
            Assert.That(cut.FindAll("[data-inbox-picker-match]"), Is.Empty, "a found application the sender is nobody of says so by saying nothing");
        });
    }

    [Test]
    public void Search_WithoutAResult_SaysSo()
    {
        var cut = Render();

        Search(cut, "nikdo");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-inbox-picker-empty]").TextContent, Does.Contain("Žádná přihláška neodpovídá hledání.")));
    }

    [Test]
    public void ClearingTheSearch_BringsTheSuggestionsBack()
    {
        _api.SearchResults["Eliš"] = [Searched()];
        var cut = Render();
        Search(cut, "Eliš");
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-inbox-picker-option]").TextContent, Does.Contain("Eliška")));

        cut.Find("button[aria-label='Vymazat hledání']").Click();

        Assert.That(cut.Find("[data-inbox-picker-option]").TextContent, Does.Contain("Ondřej Testový"));
    }

    [Test]
    public void Search_WhenItFails_SaysSo()
    {
        _api.SearchError = new HttpRequestException("offline");
        var cut = Render();

        Search(cut, "Eliš");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-inbox-picker-error]").TextContent, Does.Contain("nepodařilo vyhledat")));
    }

    // The chosen one is still the one that will be used: a search that no longer finds it must not hide it.
    [Test]
    public void TheChosenApplication_StaysInTheList_WhenASearchDoesNotFindIt()
    {
        _api.SearchResults["Eliš"] = [Searched()];
        var cut = Render(selected: InboxDetail.Candidate());

        Search(cut, "Eliš");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-inbox-picker-option]"), Has.Count.EqualTo(2)));
        Assert.That(cut.FindAll("[data-inbox-picker-option]")[0].TextContent, Does.Contain("Ondřej Testový"));
    }

    [Test]
    public void ErrorMessage_IsShownAsAnAlert()
    {
        var cut = Render(error: "Vyberte přihlášku.");

        Assert.That(cut.Find("[data-inbox-picker-required][role='alert']").TextContent, Is.EqualTo("Vyberte přihlášku."));
    }
}
