using Bunit;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>The Náhradníci tab of the camp detail (D-128, D-129), rendered on its own: it loads the waitlist itself and offers a place from it.</summary>
[TestFixture]
public class CampWaitlistTabTests : CampDetailTestBase
{
    private static readonly Guid FirstId = Guid.NewGuid();
    private static readonly Guid SecondId = Guid.NewGuid();

    private static WaitlistEntryResponse Entry(Guid id, int position, string firstName, WaitlistOfferResponse? offer = null) => new()
    {
        ApplicationId = id,
        Position = position,
        ChildFirstName = firstName,
        ChildLastName = "Novák",
        Age = 9,
        GuardianName = "Jana Nováková",
        ParentEmail = "jana@example.test",
        SubmittedAt = new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc).AddHours(position),
        Offer = offer
    };

    private void GivenWaitlist(int freePlaces, params WaitlistEntryResponse[] entries) =>
        _apiClient.WaitlistResult = new WaitlistResponse
        {
            CampId = TestCampId,
            Capacity = 30,
            OccupiedPlaces = 30 - freePlaces,
            FreePlaces = freePlaces,
            AllowWaitlist = true,
            WaitlistOfferDays = 3,
            Items = entries.ToList(),
            Page = 1,
            PageSize = 20,
            TotalCount = entries.Length
        };

    private IRenderedComponent<CampWaitlistTab> RenderTab() =>
        _ctx.Render<CampWaitlistTab>(p => p.Add(x => x.CampId, TestCampId));

    [Test]
    public void ListsTheWaitingApplications_InTheOrderOfTheLine_WithTheFreePlacesAndTheOfferDays()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"), Entry(SecondId, 2, "Boris"));

        var cut = RenderTab();

        var rows = cut.FindAll("[data-waitlist-row]");
        Assert.That(rows.Select(r => r.GetAttribute("data-waitlist-position")), Is.EqualTo(new[] { "1", "2" }));
        Assert.That(rows[0].TextContent, Does.Contain("Anna Novák"));
        Assert.That(cut.Find("[data-waitlist-free-places]").TextContent, Does.Contain("1 z 30"));
        Assert.That(cut.Find("[data-waitlist-count]").TextContent, Is.EqualTo("2"));
        Assert.That(cut.Find("[data-waitlist-offer-days]").TextContent, Does.Contain("3 dny"));
    }

    // UX review W3: on a phone the table ran out of the screen; the place in the line moves before the name and the button keeps its icon and its accessible name.
    [Test]
    public void OnAPhone_ThePlaceStandsBeforeTheName_AndTheButtonKeepsItsName()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"), Entry(SecondId, 2, "Boris"));

        var cut = RenderTab();

        var second = cut.FindAll("[data-waitlist-row]")[1];
        var button = cut.Find($"[data-offer-place='{SecondId}']");
        Assert.Multiple(() =>
        {
            Assert.That(second.QuerySelector("[data-waitlist-position-inline]")!.TextContent.Trim(), Is.EqualTo("2."));
            Assert.That(second.QuerySelector("[data-waitlist-position-inline]")!.ClassList, Does.Contain("sm:hidden"));
            Assert.That(cut.FindAll("thead th")[0].ClassList, Does.Contain("hidden").And.Contain("sm:table-cell"), "the column of the place is for wider screens");
            Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Nabídnout místo: Boris Novák"));
            Assert.That(button.QuerySelector("span.hidden.sm\\:inline")!.TextContent, Is.EqualTo("Nabídnout místo"));
        });
    }

    [Test]
    public void TheHelp_SaysThatSkippingTheOrderIsAllowed_AndThatNoOfferIsSentOnItsOwn()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"));

        var help = RenderTab().Find("[data-waitlist-help]").TextContent;

        Assert.That(help, Does.Contain("mimo pořadí"));
        Assert.That(help, Does.Contain("sama se neposílá"));
    }

    [Test]
    public void AnEmptyLine_SaysNobodyWaits()
    {
        GivenWaitlist(0);

        var cut = RenderTab();

        Assert.That(cut.FindAll("[data-waitlist-table]"), Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Nikdo nečeká na místo"));
    }

    [Test]
    public void ALoadFailure_ShowsTheError_NotAnEmptyLine()
    {
        _apiClient.WaitlistException = ApiErrorResponses.ServiceError(403, "Nemáte oprávnění.");

        var cut = RenderTab();

        Assert.That(cut.Markup, Does.Contain("Nemáte oprávnění."));
        Assert.That(cut.FindAll("[data-waitlist-row]"), Is.Empty);
    }

    [Test]
    public void WithoutAFreePlace_NoOfferCanBeMade_AndTheButtonSaysWhy()
    {
        GivenWaitlist(0, Entry(FirstId, 1, "Anna"));

        var cut = RenderTab();

        Assert.That(cut.Find($"[data-offer-place='{FirstId}']").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("[data-offer-blocked]").TextContent, Does.Contain("Není volné místo"));
    }

    [Test]
    public void AnOpenOffer_ShowsItsDeadline_AndBlocksASecondOffer()
    {
        var open = new WaitlistOfferResponse { Status = WaitlistOfferStatus.Pending, ExpiresAt = _clock.GetUtcNow().UtcDateTime.AddDays(2) };
        GivenWaitlist(1, Entry(FirstId, 1, "Anna", open));

        var cut = RenderTab();

        Assert.That(cut.Find("[data-waitlist-offer]").TextContent, Does.Contain("Čeká na odpověď"));
        Assert.That(cut.Find($"[data-offer-place='{FirstId}']").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("[data-offer-blocked]").TextContent, Does.Contain("už byla odeslána"));
    }

    [Test]
    public void ALapsedOffer_ReadsAsExpired_AndTheOrganizerMayOfferAgain()
    {
        var lapsed = new WaitlistOfferResponse { Status = WaitlistOfferStatus.Pending, ExpiresAt = _clock.GetUtcNow().UtcDateTime.AddHours(-1) };
        GivenWaitlist(1, Entry(FirstId, 1, "Anna", lapsed));

        var cut = RenderTab();

        Assert.That(cut.Find("[data-waitlist-offer]").TextContent, Does.Contain("Vypršelo"));
        Assert.That(cut.Find($"[data-offer-place='{FirstId}']").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void OfferingToTheFirstInLine_AsksFirst_AndSendsTheOfferOnConfirmation()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"), Entry(SecondId, 2, "Boris"));
        var cut = RenderTab();

        cut.Find($"[data-offer-place='{FirstId}']").Click();

        var dialog = cut.Find("[role=dialog]");
        Assert.That(dialog.TextContent, Does.Contain("Anna Novák"));
        Assert.That(dialog.TextContent, Does.Contain("3 dny"));
        Assert.That(dialog.TextContent, Does.Not.Contain("mimo pořadí"));
        Assert.That(_apiClient.OfferedApplicationIds, Is.Empty, "nothing is sent before the confirmation");

        cut.Find("[role=dialog] [data-confirm]").Click();

        Assert.That(_apiClient.OfferedApplicationIds, Is.EqualTo(new[] { FirstId }));
        Assert.That(_notificationService.LastSuccessMessage, Does.Contain("Nabídka místa byla odeslána"));
    }

    [Test]
    public void OfferingOutOfTheOrder_SaysSo_AndOffersToTheChosenOne()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"), Entry(SecondId, 2, "Boris"));
        var cut = RenderTab();

        cut.Find($"[data-offer-place='{SecondId}']").Click();

        Assert.That(cut.Find("[role=dialog]").TextContent, Does.Contain("mimo pořadí").And.Contain("v pořadí 2"));

        cut.Find("[role=dialog] [data-confirm]").Click();

        Assert.That(_apiClient.OfferedApplicationIds, Is.EqualTo(new[] { SecondId }));
    }

    [Test]
    public void CancellingTheDialog_SendsNothing()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"));
        var cut = RenderTab();
        cut.Find($"[data-offer-place='{FirstId}']").Click();

        cut.Find("[role=dialog] [data-cancel]").Click();

        Assert.That(_apiClient.OfferedApplicationIds, Is.Empty);
    }

    [Test]
    public void ARefusedOffer_ShowsTheServerMessage_AndReloadsTheList()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"));
        _apiClient.OfferWaitlistException = ApiErrorResponses.ServiceError(400, "Není volné místo.");
        var cut = RenderTab();
        var loads = _apiClient.WaitlistCallCount;

        cut.Find($"[data-offer-place='{FirstId}']").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Není volné místo."));
        Assert.That(_apiClient.WaitlistCallCount, Is.EqualTo(loads + 1), "the fresh list shows what is true now");
    }

    [Test]
    public void AWaitlistThatIsSwitchedOff_SaysSo_AndKeepsTheWaitingOnesListed()
    {
        GivenWaitlist(1, Entry(FirstId, 1, "Anna"));
        _apiClient.WaitlistResult.AllowWaitlist = false;

        var cut = RenderTab();

        Assert.That(cut.Find("[data-waitlist-disabled]").TextContent, Does.Contain("vypnutá"));
        Assert.That(cut.FindAll("[data-waitlist-row]"), Has.Count.EqualTo(1));
    }

    [TestCase(null, false)]
    [TestCase(9, true)]
    public void TheAgeOfAnEventWithoutTheDateOfBirth_HasAColumnOnlyWithAValue(int? age, bool shown)
    {
        var entry = Entry(FirstId, 1, "Anna");
        entry.Age = age;
        GivenWaitlist(1, entry);

        var cut = _ctx.Render<CampWaitlistTab>(p => p.Add(x => x.CampId, TestCampId)
            .Add(x => x.Fields, ApplicationFieldModes.FromResponse(ApplicationWizardTestData.AllFields(ApplicationFieldMode.Hidden))));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("thead th").Any(h => h.TextContent.Trim() == "Věk"), Is.EqualTo(shown));
            Assert.That(cut.FindAll("thead th").Select(h => h.TextContent.Trim()), Does.Contain("Účet rodiče").And.Not.Contain("Zákonný zástupce"), "the contact is the one of the account");
            Assert.That(cut.Find("[data-waitlist-row]").Children.Length, Is.EqualTo(cut.FindAll("thead th").Count));
        });
    }
}
