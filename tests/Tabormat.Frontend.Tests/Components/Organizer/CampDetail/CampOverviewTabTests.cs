using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>The Přehled tab of the camp detail, rendered on its own from the loaded camp.</summary>
[TestFixture]
public class CampOverviewTabTests : CampDetailTestBase
{
    private IRenderedComponent<CampOverviewTab> RenderOverview(Action<CampDetailResponse>? customizeCamp = null) =>
        _ctx.Render<CampOverviewTab>(p => p
            .Add(x => x.Camp, CreateCamp(customizeCamp))
            .Add(x => x.CampId, TestCampId));

    // ============================================================
    // TAB: OVERVIEW (Přehled)
    // ============================================================

    [Test]
    public void OverviewTab_ShowsDescription()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("Popis"));
        Assert.That(cut.Markup, Does.Contain("Skvělý letní tábor u řeky"));
    }

    [Test]
    public void OverviewTab_HidesDescription_WhenEmpty()
    {
        var cut = RenderOverview(c => c.Description = null);

        var overviewSection = cut.Find("[data-tab='overview']");
        Assert.That(overviewSection.InnerHtml, Does.Not.Contain("Popis"));
    }

    // E3b-1 (D-101): the way from the camp to its mail; the list takes the camp from the query string.
    [Test]
    public void OverviewTab_LinksToTheMailboxOfTheCamp()
    {
        var cut = RenderOverview();

        var link = cut.Find("[data-camp-inbox-link]");
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/inbox?campId={TestCampId}"));
        Assert.That(link.TextContent, Does.Contain("Pošta akce"));
    }

    // ===== The unread e-mails of the event next to the link (B-284, D-103) =====

    // The base signs in without a role; the number is the business of the organizer whose mailbox it is.
    private Guid SignInAs(string role)
    {
        var organizerId = Guid.NewGuid();
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState { OrganizerId = organizerId, Role = role, EventTypes = [EventType.Camp] }));
        return organizerId;
    }

    [Test]
    public void MailboxLink_ShowsTheNumberOfUnreadEmailsOfTheEvent_AndSaysItToAScreenReader()
    {
        var organizerId = SignInAs("Organizer");
        _apiClient.InboxUnreadCount = 3;

        var cut = RenderOverview();

        var link = cut.Find("[data-camp-inbox-link]");
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.InboxUnreadRequests.Single(), Is.EqualTo((organizerId, (Guid?)TestCampId)));
            Assert.That(link.QuerySelector("[data-camp-inbox-unread]")!.TextContent, Is.EqualTo("3"));
            Assert.That(link.QuerySelector("[data-camp-inbox-unread]")!.GetAttribute("aria-hidden"), Is.EqualTo("true"), "the short form is only drawn");
            Assert.That(link.QuerySelector(".sr-only")!.TextContent, Is.EqualTo("3 nepřečtené zprávy"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/inbox?campId={TestCampId}"));
        });
    }

    [Test]
    public void MailboxLink_WithoutUnreadEmails_ShowsNoNumber()
    {
        SignInAs("Organizer");
        _apiClient.InboxUnreadCount = 0;

        var cut = RenderOverview();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.InboxUnreadRequests, Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-camp-inbox-unread]"), Is.Empty);
            Assert.That(cut.Find("[data-camp-inbox-link]").QuerySelector(".sr-only"), Is.Null, "nothing extra for a screen reader either");
        });
    }

    [Test]
    public void MailboxLink_WhenTheNumberCannotBeRead_StillLeadsToTheMailbox()
    {
        SignInAs("Organizer");
        _apiClient.InboxUnreadError = new HttpRequestException("down");

        var cut = RenderOverview();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-camp-inbox-unread]"), Is.Empty);
            Assert.That(cut.Find("[data-camp-inbox-link]").GetAttribute("href"), Is.EqualTo($"/organizer/inbox?campId={TestCampId}"));
        });
    }

    // D-098: the admin never reads a mailbox, and every endpoint of it refuses him: no call, no number.
    [TestCase("Admin")]
    [TestCase("Parent")]
    public void MailboxLink_IsNotAskedForANumber_ByAnyoneButTheOrganizer(string role)
    {
        SignInAs(role);
        _apiClient.InboxUnreadCount = 5;

        var cut = RenderOverview();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.InboxUnreadRequests, Is.Empty);
            Assert.That(cut.FindAll("[data-camp-inbox-unread]"), Is.Empty);
        });
    }

    [Test]
    public void MailboxLink_AsksAgainForAnotherEvent_ButNotOnEveryRender()
    {
        SignInAs("Organizer");
        _apiClient.InboxUnreadCount = 2;
        var cut = RenderOverview();
        var otherCampId = Guid.NewGuid();

        cut.Render(p => p.Add(x => x.Camp, CreateCamp(c => c.Name = "Jiný tábor")).Add(x => x.CampId, TestCampId));
        Assert.That(_apiClient.InboxUnreadRequests, Has.Count.EqualTo(1), "the same event: no new question");

        _apiClient.InboxUnreadCount = 7;
        cut.Render(p => p.Add(x => x.Camp, CreateCamp()).Add(x => x.CampId, otherCampId));

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-camp-inbox-unread]").TextContent, Is.EqualTo("7")));
        Assert.That(_apiClient.InboxUnreadRequests.Select(r => r.CampId), Is.EqualTo(new Guid?[] { TestCampId, otherCampId }));
    }

    [Test]
    public void OverviewTab_ShowsCapacityStat()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("Kapacita"));
        Assert.That(cut.Markup, Does.Contain("30"));
    }

    [Test]
    public void OverviewTab_ShowsPriceStat()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("Cena"));
        // Czech formatted price with the crown symbol, never the ISO code
        Assert.That(cut.Markup, Does.Contain("Kč"));
        Assert.That(cut.Markup, Does.Not.Contain("CZK"));
    }

    [Test]
    public void OverviewTab_ShowsAgeRangeStat()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("Věkový rozsah"));
        Assert.That(cut.Markup, Does.Contain("6–15 let"));
    }

    // B-092: the registration state is in the header (toggle and badge); a third copy as a stat card was noise.
    [TestCase(true)]
    [TestCase(false)]
    public void OverviewTab_HasNoRegistrationStat(bool isOpen)
    {
        var cut = RenderOverview(c => c.IsRegistrationOpen = isOpen);

        Assert.That(cut.FindComponents<StatCard>().Select(s => s.Instance.Title), Does.Not.Contain("Registrace"));
        Assert.That(cut.Markup, Does.Not.Contain("how_to_reg"));
    }

    [Test]
    public void OverviewTab_FreeEvent_PriceStatSaysZdarma()
    {
        var cut = RenderOverview(c => c.Price = 0);

        var card = cut.FindComponents<StatCard>().Single(s => s.Instance.Title == "Cena");
        Assert.That(card.Instance.Value, Is.EqualTo("Zdarma"));
    }

    [TestCase(5)]
    [TestCase(0)]
    public void OverviewTab_StatCards_FillOneRowOfThree(int pending)
    {
        var cut = RenderOverview(c => c.PendingApplicationCount = pending);

        // Regression: new applications were a fifth card, alone on the second row; the registration card is gone (B-092).
        Assert.That(cut.Find("[data-overview-stats]").ClassList, Does.Contain("sm:grid-cols-3"));
        Assert.That(cut.FindComponents<StatCard>(), Has.Count.EqualTo(3));
    }

    [Test]
    public void OverviewTab_ShowsTotalApplicationsBadge()
    {
        var cut = RenderOverview(c => c.TotalApplications = 12);

        Assert.That(cut.Markup, Does.Contain("12 přihlášek"));
    }

    [TestCase(1, "1 přihláška")]
    [TestCase(3, "3 přihlášky")]
    public void OverviewTab_TotalApplicationsBadge_UsesTheCzechPluralForm(int total, string expected)
    {
        var cut = RenderOverview(c => c.TotalApplications = total);

        Assert.That(cut.Markup, Does.Contain(expected));
        Assert.That(cut.Markup, Does.Not.Contain($"{total} přihlášek"));
    }

    [Test]
    public void OverviewTab_ShowsCapacityProgress_WhenTotalApplications()
    {
        var cut = RenderOverview(c => c.TotalApplications = 12);

        Assert.That(cut.Markup, Does.Contain("Obsazenost"));
        Assert.That(cut.Markup, Does.Contain("12 / 30"));
    }

    [Test]
    public void OverviewTab_HidesCapacityProgress_WhenNoApplications()
    {
        var cut = RenderOverview(c => c.TotalApplications = null);

        Assert.That(cut.Markup, Does.Not.Contain("Obsazenost"));
    }

    [Test]
    public void OverviewTab_ShowsGenderBreakdownText_WhenAvailable()
    {
        var cut = RenderOverview(c =>
        {
            c.TotalApplications = 12;
            c.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 7, FemaleCount = 4, OtherCount = 1 };
        });

        var genderText = cut.Find("[data-gender-breakdown]");
        Assert.That(genderText.TextContent, Does.Contain("7 chlapců"));
        Assert.That(genderText.TextContent, Does.Contain("4 dívky"));
        Assert.That(genderText.TextContent, Does.Contain("1 jiné"));
    }

    [Test]
    public void OverviewTab_ShowsSegmentedBar_WhenGenderBreakdownAvailable()
    {
        var cut = RenderOverview(c =>
        {
            c.TotalApplications = 10;
            c.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 2 };
        });

        var segmented = cut.FindAll("[data-segmented='true']");
        Assert.That(segmented.Count, Is.GreaterThan(0));
    }

    [Test]
    public void OverviewTab_HidesGenderBreakdown_WhenNull()
    {
        var cut = RenderOverview(c =>
        {
            c.TotalApplications = 12;
            c.GenderBreakdown = null;
        });

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("[data-gender-breakdown]"));
    }

    // The event does not ask for the gender: one plain bar and no empty row under it.
    [Test]
    public void OverviewTab_WithoutAnyGender_HasAPlainBarAndNoBreakdown()
    {
        var cut = RenderOverview(c =>
        {
            c.TotalApplications = 12;
            c.GenderBreakdown = new GenderBreakdownResponse();
        });

        Assert.That(cut.FindAll("[data-gender-breakdown]"), Is.Empty);
        Assert.That(cut.FindAll("[data-segmented='true']"), Is.Empty);
        Assert.That(cut.Find("[role='progressbar'][aria-label='Obsazenost']").GetAttribute("aria-valuenow"), Is.EqualTo("12"));
    }

    [Test]
    public void OverviewTab_ShowsDetailsGrid()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("Podrobnosti"));
        Assert.That(cut.Markup, Does.Contain("Webové stránky"));
        Assert.That(cut.Markup, Does.Contain("Registrace od"));
        Assert.That(cut.Markup, Does.Contain("Registrace do"));
        Assert.That(cut.Markup, Does.Contain("Vytvořeno"));
        Assert.That(cut.Markup, Does.Contain("Poslední úprava"));
        // The place is in the header line; the details do not repeat it.
        Assert.That(cut.FindAll("dt").Select(dt => dt.TextContent.Trim()), Does.Not.Contain("Místo"));
    }

    [Test]
    public void OverviewTab_ShowsWebsiteLink()
    {
        var cut = RenderOverview();

        var link = cut.Find("a[href='https://tabor.cz']");
        Assert.That(link, Is.Not.Null);
        Assert.That(link.GetAttribute("target"), Is.EqualTo("_blank"));
    }

    [Test]
    public void OverviewTab_HidesWebsiteRow_WhenNoWebsite()
    {
        var cut = RenderOverview(c => c.WebsiteUrl = null);

        Assert.That(cut.FindAll("dt").Select(dt => dt.TextContent.Trim()), Does.Not.Contain("Webové stránky"));
        Assert.That(cut.FindAll("dd").Select(dd => dd.TextContent.Trim()), Does.Not.Contain("—"));
    }

    [Test]
    public void OverviewTab_ShowsRegistrationOpenFrom()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("Registrace od"));
        Assert.That(cut.Markup, Does.Contain("01.05.2025"));
    }

    [Test]
    public void OverviewTab_ShowsRegistrationOpenTo()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("Registrace do"));
        Assert.That(cut.Markup, Does.Contain("30.06.2025"));
    }

    // B-014: the schedule is a time, shown in Prague time. It used to print the UTC date, so an opening at 00:30 Prague
    // time (22:30 UTC the day before) read as the day before.
    [Test]
    public void OverviewTab_ShowsTheScheduleAsPragueDateAndTime()
    {
        var cut = RenderOverview(c =>
        {
            c.RegistrationOpenFrom = new DateTime(2027, 4, 30, 22, 30, 0, DateTimeKind.Utc);
            c.RegistrationOpenTo = new DateTime(2027, 6, 30, 21, 59, 0, DateTimeKind.Utc);
        });

        var values = cut.FindAll("dt").Zip(cut.FindAll("dd"), (dt, dd) => (dt.TextContent.Trim(), dd.TextContent.Trim())).ToList();
        Assert.That(values, Does.Contain(("Registrace od", "01.05.2027 00:30")));
        Assert.That(values, Does.Contain(("Registrace do", "30.06.2027 23:59")));
    }

    [Test]
    public void OverviewTab_HidesRegistrationDates_WhenNotPlanned()
    {
        var cut = RenderOverview(c => { c.RegistrationOpenFrom = null; c.RegistrationOpenTo = null; });

        var labels = cut.FindAll("dt").Select(dt => dt.TextContent.Trim()).ToList();
        Assert.That(labels, Does.Not.Contain("Registrace od"));
        Assert.That(labels, Does.Not.Contain("Registrace do"));
        Assert.That(labels, Does.Contain("Vytvořeno"), "the rest of the details stays");
    }

    [Test]
    public void OverviewTab_ShowsCreatedDate()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("15.01.2025"));
    }

    [Test]
    public void OverviewTab_ShowsUpdatedDate()
    {
        var cut = RenderOverview();

        Assert.That(cut.Markup, Does.Contain("10.03.2025"));
    }

    // ============================================================
    // AGE RANGE FORMATTING
    // ============================================================

    [TestCase(6, 15, "6–15 let")]
    [TestCase(8, null, "od 8 let")]
    [TestCase(null, 16, "do 16 let")]
    [TestCase(null, null, "—")]
    public void AgeRangeStatCard_FormatsTheRange(int? minAge, int? maxAge, string expected)
    {
        var cut = RenderOverview(c => { c.MinAge = minAge; c.MaxAge = maxAge; });

        var card = cut.FindComponents<StatCard>().Single(s => s.Instance.Title == "Věkový rozsah");
        Assert.That(card.Instance.Value, Is.EqualTo(expected));
    }

    // ============================================================
    // PENDING APPLICATION COUNT
    // ============================================================

    [Test]
    public void OverviewTab_WithPendingApplications_ShowsWhatNeedsAttentionFirst()
    {
        var cut = RenderOverview(c => c.PendingApplicationCount = 5);

        var pending = cut.Find("[data-tab='overview'] > *:first-child");
        Assert.That(pending.HasAttribute("data-pending-applications"), Is.True, "the first thing on the overview");
        Assert.That(pending.TextContent, Does.Contain("5 nových přihlášek čeká na posouzení"));
    }

    [TestCase(1, "1 nová přihláška čeká na posouzení")]
    [TestCase(3, "3 nové přihlášky čekají na posouzení")]
    public void OverviewTab_PendingApplications_UseTheCzechPluralForm(int count, string expected)
    {
        var cut = RenderOverview(c => c.PendingApplicationCount = count);

        Assert.That(cut.Find("[data-pending-applications]").TextContent, Does.Contain(expected));
    }

    [Test]
    public void OverviewTab_WithZeroPendingApplications_ShowsNoPendingNotice()
    {
        var cut = RenderOverview(c => c.PendingApplicationCount = 0);

        Assert.That(cut.FindAll("[data-pending-applications]"), Is.Empty);
    }

    // D-128: the shortcut to the Náhradníci tab; with a free place the line says the place can be offered now.
    [TestCase(30, 2, "2 náhradníci čekají", false)]
    [TestCase(29, 1, "Volné místo — 1 náhradník čeká: nabídněte jim ho", true)]
    [TestCase(20, 5, "Volné místo — 5 náhradníků čeká: nabídněte jim ho", true)]
    public void OverviewTab_WithSubstitutes_LinksToTheirTab(int taken, int waiting, string expected, bool warns)
    {
        var cut = RenderOverview(c => { c.Capacity = 30; c.TotalApplications = taken; c.WaitlistCount = waiting; });

        var link = cut.Find("[data-waitlist-summary-link]");
        Assert.That(link.TextContent, Does.Contain(expected));
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{TestCampId}?tab=waitlist"));
        Assert.That(link.ClassList.Contains("bg-status-warning-bg"), Is.EqualTo(warns));
    }

    // D-133: with a free place the number is that of the substitutes who can still be offered it; the ones with an open offer already hold a place of their own.
    [Test]
    public void OverviewTab_FreePlace_CountsOnlyTheSubstitutesWithoutAnOpenOffer()
    {
        var cut = RenderOverview(c => { c.Capacity = 30; c.TotalApplications = 29; c.WaitlistCount = 3; c.WaitlistWithoutOfferCount = 1; });

        var link = cut.Find("[data-waitlist-summary-link]");
        Assert.That(link.TextContent, Does.Contain("Volné místo — 1 náhradník čeká: nabídněte jim ho"));
        Assert.That(link.ClassList.Contains("bg-status-warning-bg"), Is.True);
    }

    [Test]
    public void OverviewTab_FreePlaceButEverySubstituteHasAnOffer_SaysNothingIsToBeOffered()
    {
        var cut = RenderOverview(c => { c.Capacity = 30; c.TotalApplications = 29; c.WaitlistCount = 3; c.WaitlistWithoutOfferCount = 0; });

        var link = cut.Find("[data-waitlist-summary-link]");
        Assert.That(link.TextContent, Does.Contain("3 náhradníci čekají").And.Not.Contain("nabídněte"));
        Assert.That(link.ClassList.Contains("bg-status-warning-bg"), Is.False);
    }

    [TestCase(null)]
    [TestCase(0)]
    public void OverviewTab_WithoutSubstitutes_HasNoWaitlistLink(int? waiting)
    {
        var cut = RenderOverview(c => c.WaitlistCount = waiting);

        Assert.That(cut.FindAll("[data-waitlist-summary-link]"), Is.Empty);
    }

    [Test]
    public void OverviewTab_WaitlistLink_SwitchesTheTabInPlace()
    {
        var switched = false;
        var cut = _ctx.Render<CampOverviewTab>(p => p
            .Add(x => x.Camp, CreateCamp(c => { c.WaitlistCount = 2; }))
            .Add(x => x.CampId, TestCampId)
            .Add(x => x.OnShowWaitlist, () => switched = true));

        cut.Find("[data-waitlist-summary-link]").Click();

        Assert.That(switched, Is.True);
    }

    [Test]
    public void OverviewTab_WithNullPendingApplications_ShowsNoPendingNotice()
    {
        var cut = RenderOverview(c => c.PendingApplicationCount = null);

        Assert.That(cut.FindAll("[data-pending-applications]"), Is.Empty);
    }
}
