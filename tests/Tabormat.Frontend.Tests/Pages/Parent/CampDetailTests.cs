using System.Security.Claims;
using Bunit;
using Fluxor;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Parent;

[TestFixture]
public class CampDetailTests
{
    private BunitContext _ctx = null!;
    private FakeParentCampDetailApiClient _apiClient = null!;
    private FakeAuthStateProvider _authStateProvider = null!;
    private FakeState<AuthState> _authState = null!;
    private FakeInstanceFeatures _features = null!;
    private static readonly Guid TestCampId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeParentCampDetailApiClient();
        _authStateProvider = new FakeAuthStateProvider();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddPlatformOfEvents();
        _ctx.Services.AddSingleton<AuthenticationStateProvider>(_authStateProvider);
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        // The invitation of the public demo (an ordinary instance unless a test makes it a demo).
        _authState = new FakeState<AuthState>(new AuthState { IsStoreInitialized = true });
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<CampDetail> Render(Guid? campId = null)
    {
        return _ctx.Render<CampDetail>(p => p.Add(x => x.CampId, campId ?? TestCampId));
    }

    private static CampDetailResponse CreateCamp(Action<CampDetailResponse>? customize = null)
    {
        var camp = new CampDetailResponse
        {
            Id = TestCampId,
            Name = "Letní dobrodružství",
            StartDate = new DateTime(2026, 7, 1),
            EndDate = new DateTime(2026, 7, 14),
            Capacity = 30,
            Price = 4500m,
            Currency = "CZK",
            Description = "Dva týdny plné her a výletů.",
            PhotoUrl = "https://example.com/camp.jpg",
            Location = "Sázava",
            MinAge = 7,
            MaxAge = 15,
            IsRegistrationOpen = true,
            ShowCapacity = true,
            TotalApplications = 12
        };
        customize?.Invoke(camp);
        return camp;
    }

    // On the demo a visitor of an event is invited to try it; the parent returns to the event, where the application starts.
    [Test]
    public void OnTheDemo_AVisitorIsInvitedToTryIt_AndTheParentReturnsToTheEvent()
    {
        _features.Demo = DemoTestAccounts.Info();
        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        Assert.That(cut.Find("[data-demo-invitation] [data-demo-try='Parent']").GetAttribute("href"),
            Does.EndWith($"&returnUrl=%2Fparent%2Fcamps%2F{TestCampId}"));
    }

    [Test]
    public void AnOrdinaryInstance_InvitesNobodyToADemo()
    {
        _apiClient.CampDetailResult = CreateCamp();

        Assert.That(Render().FindAll("[data-demo-invitation]"), Is.Empty);
    }

    // D-058: the layout follows who is signed in (CampPageLayout: a parent in the AppShell, anyone else public).
    [Test]
    public void UsesTheCampPageLayout()
    {
        var layoutAttr = typeof(CampDetail).GetCustomAttributes(typeof(LayoutAttribute), false);
        Assert.That(layoutAttr, Has.Length.EqualTo(1));
        var attr = (LayoutAttribute)layoutAttr[0];
        Assert.That(attr.LayoutType, Is.EqualTo(typeof(CampPageLayout)));
    }

    [Test]
    public void CallsCampDetailApiOnLoad()
    {
        _apiClient.CampDetailResult = CreateCamp();
        Render();

        Assert.That(_apiClient.CampsGet2Called, Is.True);
        Assert.That(_apiClient.LastCampDetailCampId, Is.EqualTo(TestCampId));
    }

    [Test]
    public void DoesNotCallRequiredDocumentsOrCustomFieldsApis()
    {
        _apiClient.CampDetailResult = CreateCamp();
        Render();

        Assert.That(_apiClient.RequiredDocumentsCalled, Is.False);
        Assert.That(_apiClient.CustomFieldsCalled, Is.False);
    }

    [Test]
    public void ShowsLoadingSkeletonWhileCampIsLoading()
    {
        _apiClient.CampDetailGate = new TaskCompletionSource();
        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    [Test]
    public void RendersCampHeaderData()
    {
        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        Assert.That(cut.Find("h1").TextContent, Does.Contain("Letní dobrodružství"));
        Assert.That(cut.Markup, Does.Contain("01.07.2026"));
        Assert.That(cut.Markup, Does.Contain("14.07.2026"));
        Assert.That(cut.Markup, Does.Contain("Sázava"));
        Assert.That(cut.Markup, Does.Contain("location_on"));
        Assert.That(cut.Markup.Replace("\u00a0", " "), Does.Contain("4 500 K\u010d"));
        Assert.That(cut.Markup, Does.Not.Contain("CZK"));
    }

    // D-051/D-052 (D-068): one date for a one-day event and "Zdarma" for a free one.
    [Test]
    public void OneDayFreeEvent_ShowsOneDateAndZdarma()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.StartDate = new DateTime(2027, 1, 14);
            c.EndDate = new DateTime(2027, 1, 14);
            c.Price = 0;
        });

        var cut = Render();

        var facts = cut.Find("[data-camp-facts]").TextContent;
        Assert.That(facts, Does.Contain("14.01.2027").And.Not.Contain("14.01.2027 \u2013 14.01.2027"));
        Assert.That(facts, Does.Contain("Zdarma").And.Not.Contain("0 K\u010d"));
    }

    [Test]
    public void ShowsCampPhoto_LazyLoaded()
    {
        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        var img = cut.Find("img");
        Assert.That(img.GetAttribute("src"), Is.EqualTo("https://example.com/camp.jpg"));
        Assert.That(img.GetAttribute("alt"), Is.EqualTo("Letní dobrodružství"));
        Assert.That(img.GetAttribute("loading"), Is.EqualTo("lazy"));
    }

    [Test]
    public void GalleryLoadsLazily_AndImagePosterHasADownloadLink()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.Media = new CampMediaResponse
        {
            Photos = [new CampPhotoResponse { Url = "/first", IsCover = true }, new CampPhotoResponse { Url = "/second" }],
            CustomPosterUrl = "/custom-poster?v=1"
        });
        var cut = Render();
        Assert.That(cut.FindAll("[data-gallery] img[loading='lazy']").Select(i => i.GetAttribute("src")),
            Is.EqualTo(new[] { "http://localhost:5269/first", "http://localhost:5269/second" }));
        Assert.That(cut.Find("[data-public-poster] img").GetAttribute("src"), Does.EndWith("/custom-poster?v=1"));
        Assert.That(cut.Find("[data-public-poster] a[download]").GetAttribute("href"), Does.EndWith("&download=true"));
    }

    [Test]
    public void PdfPoster_LoadsOnlyOnRequest_InAnIsolatedPreview()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _apiClient.CampDetailResult = CreateCamp(c => c.Media = new CampMediaResponse { CustomPosterUrl = "/custom-poster?v=2", IsPdf = true });
        var cut = Render();
        Assert.That(cut.FindAll("[data-public-poster] iframe"), Is.Empty);
        Assert.That(_apiClient.PosterCalls, Is.Zero);
        cut.Find("[data-public-poster] button").Click();
        Assert.That(cut.Find("[data-public-poster] iframe").GetAttribute("src"), Does.StartWith("data:application/pdf;base64,"));
        Assert.That(_apiClient.PosterCalls, Is.EqualTo(1));
    }

    [Test]
    public void ShowsPlaceholderWhenPhotoMissing()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.PhotoUrl = null);

        var cut = Render();

        Assert.That(cut.Find("h1").TextContent, Does.Contain("Letní dobrodružství"));
        Assert.That(cut.FindAll("img"), Is.Empty);
    }

    [Test]
    public void HidesLocationWhenNotProvided()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.Location = null);

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("location_on"));
    }

    // ===== Breadcrumb back to the catalog =====

    // B-085: the camp's terms decide whether to apply, so the detail has them, folded under the description.
    [Test]
    public void Terms_AreAFoldedSectionUnderTheDescription()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TermsEnabled = true;
            c.TermsText = "Storno do 14 dnů před začátkem zdarma.\nS sebou: spacák.";
        });

        var cut = Render();

        var terms = cut.Find("details[data-camp-terms]");
        Assert.That(terms.HasAttribute("open"), Is.False, "folded until the parent opens it");
        Assert.That(terms.QuerySelector("summary h2")!.TextContent, Is.EqualTo("Podmínky tábora"));
        Assert.That(terms.QuerySelector("[data-camp-terms-text]")!.TextContent, Does.Contain("S sebou: spacák."));
    }

    [TestCase(false, "Storno do 14 dnů zdarma.")]
    [TestCase(true, "   ")]
    [TestCase(true, null)]
    public void Terms_NotShownWithoutTerms(bool enabled, string? text)
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TermsEnabled = enabled;
            c.TermsText = text;
        });

        var cut = Render();

        Assert.That(cut.FindAll("[data-camp-terms]"), Is.Empty);
    }

    // /parent/camps admits only parents and admins: a visitor following the breadcrumb was bounced to the login
    // page, so they go back to the public catalog "/".
    [TestCase(null, "/")]
    [TestCase("Admin", "/parent/camps")]
    public void CatalogBreadcrumb_LeadsToTheCatalogTheUserMayOpen(string? role, string expectedHref)
    {
        if (role is not null)
        {
            _authStateProvider.SetRole(role);
        }

        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        Assert.That(cut.Find("a[data-catalog-link]").GetAttribute("href"), Is.EqualTo(expectedHref));
    }

    // D-092: the catalog link is named after the events the catalog offers, the sentences about this event after its own
    // type (here a training in a catalog that offers camps and trainings).
    [Test]
    public void CatalogLink_IsNamedAfterTheCatalog_AndTheSentencesAfterTheEventsOwnType()
    {
        _ctx.Services.AddPlatformOfEvents(EventType.Camp, EventType.Training);
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.EventType = EventType.Training;
            c.Description = null;
            c.TermsEnabled = true;
            c.TermsText = "Storno do 14 dnů zdarma.";
        });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("a[data-catalog-link]").TextContent, Does.Contain("Katalog akcí"));
            Assert.That(cut.Markup, Does.Contain("Pořadatel zatím nepřidal popis soustředění."));
            Assert.That(cut.Find("details[data-camp-terms] summary h2").TextContent, Is.EqualTo("Podmínky soustředění"));
        });
    }

    // The single event mode: the page the trail leads back to is the home page of the organization, not a catalog (there is none to see).
    [TestCase(null, "/")]
    [TestCase("Admin", "/parent/camps")]
    public void InTheSingleEventMode_TheFirstCrumbIsTheHomePage_NotTheCatalog(string? role, string expectedHref)
    {
        _ctx.Services.AddSingleton<IState<CatalogState>>(new FakeState<CatalogState>(new CatalogState
        {
            IsResolved = true,
            CatalogEventTypes = [EventType.Camp],
            SingleEvent = new SingleEventHomeResponse { Text = "Text.", OrganizationName = "Orlíci z.s." }
        }));
        if (role is not null)
        {
            _authStateProvider.SetRole(role);
        }

        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        var link = cut.Find("a[data-catalog-link]");
        Assert.Multiple(() =>
        {
            Assert.That(link.TextContent, Does.Contain("Úvodní stránka"));
            Assert.That(link.TextContent, Does.Not.Contain("Katalog"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo(expectedHref));
        });
    }

    // D-058: the parent has the detail in the AppShell, whose header trail ("Tábory / Detail tábora") and menu lead to
    // the catalog; a second trail in the page would repeat it.
    [Test]
    public void Parent_HasNoSecondTrailInThePage()
    {
        _authStateProvider.SetRole("Parent");
        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        Assert.That(cut.FindAll("a[data-catalog-link]"), Is.Empty);
        Assert.That(cut.FindAll("[data-apply-link]"), Has.Count.EqualTo(1));
    }

    // An organizer has no catalog: "/" redirects them to their dashboard, so a "Katalog táborů" link would lie.
    [Test]
    public void Organizer_SeesNoCatalogBreadcrumb()
    {
        _authStateProvider.SetRole("Organizer");
        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        Assert.That(cut.FindAll("a[data-catalog-link]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Katalog"));
        Assert.That(cut.FindAll("[data-organizer-notice]"), Has.Count.EqualTo(1));
    }

    // ===== Role-aware CTA tests =====

    [Test]
    public void Anonymous_ShowsApplyCtaWhenRegistrationOpen()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = true);

        var cut = Render();

        var link = cut.FindAll("a[data-apply-link]").FirstOrDefault();
        Assert.That(link, Is.Not.Null);
        Assert.That(link!.TextContent, Does.Contain("Přihlásit dítě"));
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}/apply"));
        Assert.That(cut.Markup, Does.Contain("Registrace otevřena"));
    }

    // The card of the single event mode says "Registrace se otevře …"; the detail it leads to must not say "uzavřená".
    [Test]
    public void Anonymous_ScheduledOpening_SaysWhenTheRegistrationOpens()
    {
        var opens = DateTime.UtcNow.AddDays(10);
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsRegistrationOpen = false; c.RegistrationOpenFrom = opens; });

        var cut = Render();

        Assert.That(cut.Find("[data-registration-opens]").TextContent, Does.Contain(PragueTime.FormatDateTime(opens)));
        Assert.That(cut.Find("[data-cta-section]").TextContent, Does.Not.Contain("uzavřen"));
        Assert.That(cut.FindAll("a[data-apply-link]"), Is.Empty);
    }

    // A past opening of a registration that is closed again is just closed.
    [Test]
    public void Anonymous_PastOpeningOfAClosedRegistration_SaysClosed()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsRegistrationOpen = false; c.RegistrationOpenFrom = DateTime.UtcNow.AddDays(-10); });

        var cut = Render();

        Assert.That(cut.FindAll("[data-registration-opens]"), Is.Empty);
        Assert.That(cut.Find("[data-camp-unavailable]").TextContent, Does.Contain("Přihlášky jsou uzavřené"));
    }

    // UX review 2026-11: a closed camp said it twice (badge + a grey disabled button); one calm statement, nothing
    // that looks pressable.
    [Test]
    public void Anonymous_ClosedRegistration_SaysItOnceWithoutADisabledButton()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);

        var cut = Render();

        Assert.That(cut.Find("[data-cta-section]").TextContent, Does.Contain("Registrace uzavřena"));
        Assert.That(cut.Find("[data-camp-unavailable]").TextContent, Does.Contain("Přihlášky jsou uzavřené"));
        Assert.That(cut.FindAll("button[disabled]"), Is.Empty);
        Assert.That(cut.FindAll("a[data-apply-link]").Count, Is.EqualTo(0));
    }

    // Audit P5: the detail said "Registrace otevřena" and offered "Přihlásit dítě" for a camp with every place taken,
    // while the catalog showed "Registrace uzavřena".
    [TestCase(null)]
    [TestCase("Parent")]
    public void FullCamp_ShowsObsazenoInsteadOfTheApplyCta(string? role)
    {
        if (role is not null) _authStateProvider.SetRole(role);
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsRegistrationOpen = true; c.IsFull = true; });

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Obsazeno"));
        Assert.That(cut.Markup, Does.Not.Contain("Registrace otevřena"));
        Assert.That(cut.FindAll("a[data-apply-link]"), Is.Empty);
        Assert.That(cut.Find("[data-camp-unavailable]").TextContent, Does.Contain("Všechna místa jsou obsazená"));
        Assert.That(cut.FindAll("button[disabled]"), Is.Empty);
    }

    // D-128: a full camp with a waitlist still takes the application, as a waiting one that holds no place.
    [Test]
    public void FullCampWithAWaitlist_OffersApplyingAsASubstitute_AndSaysWhatThatMeans()
    {
        _authStateProvider.SetRole("Parent");
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsRegistrationOpen = true; c.IsFull = true; c.AllowWaitlist = true; });

        var cut = Render();

        var link = cut.Find("a[data-apply-link]");
        Assert.That(link.TextContent.Trim(), Does.EndWith("Obsazeno — přihlásit jako náhradník"));
        Assert.That(link.GetAttribute("data-camp-waitlist"), Is.EqualTo("true"));
        Assert.That(cut.Find("[data-camp-waitlist-note]").TextContent, Does.Contain("čekací listinu").And.Contain("místo nedrží")
            .And.Contain("dřívější náhradníci"), "the note also covers a free place that the substitutes are first in line for (D-133)");
        Assert.That(cut.FindAll("[data-camp-unavailable]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Registrace otevřena"));
    }

    [Test]
    public void FullCampWithAWaitlist_ButClosedRegistration_SaysClosed()
    {
        _authStateProvider.SetRole("Parent");
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsRegistrationOpen = false; c.IsFull = true; c.AllowWaitlist = true; });

        var cut = Render();

        Assert.That(cut.FindAll("a[data-apply-link]"), Is.Empty);
        Assert.That(cut.Find("[data-camp-unavailable]").TextContent, Does.Contain("Přihlášky jsou uzavřené"));
    }

    [Test]
    public void Parent_ShowsApplyCtaWhenRegistrationOpen()
    {
        _authStateProvider.SetRole("Parent");
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = true);

        var cut = Render();

        var link = cut.FindAll("a[data-apply-link]").FirstOrDefault();
        Assert.That(link, Is.Not.Null);
        Assert.That(link!.TextContent, Does.Contain("Přihlásit dítě"));
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}/apply"));
    }

    [Test]
    public void Parent_ClosedRegistration_SaysItOnceWithoutADisabledButton()
    {
        _authStateProvider.SetRole("Parent");
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);

        var cut = Render();

        Assert.That(cut.Find("[data-camp-unavailable]").TextContent, Does.Contain("Přihlášky jsou uzavřené"));
        Assert.That(cut.FindAll("button[disabled]"), Is.Empty);
        Assert.That(cut.FindAll("a[data-apply-link]").Count, Is.EqualTo(0));
    }

    // The camp's website and the last day to apply were in the API but never shown.
    [Test]
    public void ShowsWebsiteLinkAndRegistrationDeadline()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.IsRegistrationOpen = true;
            c.WebsiteUrl = "https://tabor.example.cz/leto";
            c.RegistrationOpenTo = DateTime.UtcNow.AddDays(10);
        });

        var cut = Render();

        var website = cut.Find("a[data-camp-website]");
        Assert.That(website.GetAttribute("href"), Is.EqualTo("https://tabor.example.cz/leto"));
        Assert.That(website.GetAttribute("rel"), Does.Contain("noopener"));
        Assert.That(cut.Find("[data-registration-deadline]").TextContent, Does.Contain("Přihlášky do"));
    }

    [TestCase("javascript:alert(1)")]
    [TestCase("/relativni")]
    public void WebsiteThatIsNotAWebAddress_IsNotALink(string url)
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.WebsiteUrl = url);

        var cut = Render();

        Assert.That(cut.FindAll("a[data-camp-website]"), Is.Empty);
    }

    [Test]
    public void Organizer_ShowsNoticeInsteadOfCta()
    {
        _authStateProvider.SetRole("Organizer");
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = true);

        var cut = Render();

        var notice = cut.FindAll("[data-organizer-notice]").FirstOrDefault();
        Assert.That(notice, Is.Not.Null);
        Assert.That(notice!.TextContent, Does.Contain("Toto je náhled stránky pro rodiče"));
        Assert.That(cut.FindAll("a[data-apply-link]").Count, Is.EqualTo(0));
        Assert.That(cut.Markup, Does.Not.Contain("Přihlásit dítě"));
    }

    [Test]
    public void Organizer_ShowsNoticeEvenWhenRegistrationClosed()
    {
        _authStateProvider.SetRole("Organizer");
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);

        var cut = Render();

        var notice = cut.FindAll("[data-organizer-notice]").FirstOrDefault();
        Assert.That(notice, Is.Not.Null);
        Assert.That(cut.Markup, Does.Not.Contain("Přihlášky jsou uzavřené"));
    }

    [Test]
    public void Admin_ShowsNoCtaAndNoNotice()
    {
        _authStateProvider.SetRole("Admin");
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = true);

        var cut = Render();

        Assert.That(cut.FindAll("a[data-apply-link]").Count, Is.EqualTo(0));
        Assert.That(cut.FindAll("[data-organizer-notice]").Count, Is.EqualTo(0));
        Assert.That(cut.Markup, Does.Not.Contain("Přihlásit dítě"));
        Assert.That(cut.Markup, Does.Not.Contain("Toto je náhled stránky pro rodiče"));
    }

    [Test]
    public void Admin_ShowsNoCtaWhenRegistrationClosed()
    {
        _authStateProvider.SetRole("Admin");
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);

        var cut = Render();

        Assert.That(cut.FindAll("a[data-apply-link]").Count, Is.EqualTo(0));
        Assert.That(cut.Markup, Does.Not.Contain("Přihlášky jsou uzavřené"));
    }

    [Test]
    public void RendersDescriptionAndFallback()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.Description = "Popis test.");
        var withDescription = Render();
        Assert.That(withDescription.Markup, Does.Contain("Popis test."));

        _ctx.Dispose();
        SetUp();
        _apiClient.CampDetailResult = CreateCamp(c => c.Description = null);
        var withoutDescription = Render();
        Assert.That(withoutDescription.Markup, Does.Contain("Pořadatel zatím nepřidal popis tábora."));
    }

    // Audit P8: "Věkový rozsah 3–4 let"
    [TestCase(3, 4, "3–4 roky")]
    [TestCase(1, 2, "1–2 roky")]
    [TestCase(6, 12, "6–12 let")]
    public void AgeRange_NounAgreesWithTheUpperLimit(int minAge, int maxAge, string expected)
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.MinAge = minAge; c.MaxAge = maxAge; });

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    [Test]
    public void RendersAgeRangeVariants()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.MinAge = 6; c.MaxAge = 12; });
        var both = Render();
        Assert.That(both.Markup, Does.Contain("6–12 let"));

        _ctx.Dispose();
        SetUp();
        _apiClient.CampDetailResult = CreateCamp(c => { c.MinAge = 8; c.MaxAge = null; });
        var minOnly = Render();
        Assert.That(minOnly.Markup, Does.Contain("od 8 let"));

        _ctx.Dispose();
        SetUp();
        _apiClient.CampDetailResult = CreateCamp(c => { c.MinAge = null; c.MaxAge = null; });
        var none = Render();
        Assert.That(none.Markup, Does.Contain("Bez omezení"));
    }

    [Test]
    public void RendersCapacityWithAndWithoutApplicationCount()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TotalApplications = 12; c.Capacity = 30; });
        var withCount = Render();
        Assert.That(withCount.Markup, Does.Contain("12 / 30 obsazeno"));
        Assert.That(withCount.Markup, Does.Contain("12 / 30"));

        _ctx.Dispose();
        SetUp();
        // B-020: without the owner's count, the public detail shows the free places as the catalog does.
        _apiClient.CampDetailResult = CreateCamp(c => { c.TotalApplications = null; c.Capacity = 24; c.FreePlaces = 9; });
        var withoutCount = Render();
        var free = withoutCount.Find("[data-free-places]");
        Assert.That(free.QuerySelector("dt")!.TextContent, Does.Contain("Volná místa"));
        Assert.That(free.QuerySelector("dd")!.TextContent.Trim(), Is.EqualTo("9 / 24"));
    }

    // B-020: the colour follows the catalog card (red full, yellow the last five, green otherwise); without ShowCapacity
    // (FreePlaces null) the public detail shows no numbers.
    [TestCase(0, "text-status-error-text")]
    [TestCase(5, "text-status-warning-text")]
    [TestCase(6, "text-status-success-text")]
    public void FreePlaces_TakeTheCatalogColour(int freePlaces, string colour)
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TotalApplications = null; c.FreePlaces = freePlaces; });

        var cut = Render();

        Assert.That(cut.Find("[data-free-places] dd").ClassList, Does.Contain(colour));
    }

    [Test]
    public void WithoutShowCapacity_ThePublicDetailShowsNoPlaces()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TotalApplications = null; c.ShowCapacity = false; c.FreePlaces = null; });

        var cut = Render();

        Assert.That(cut.FindAll("[data-free-places]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Kapacita"));
    }

    // ===== B-020: the organizer and its contact =====

    [Test]
    public void NamesTheOrganizerUnderTheTitle_AndOffersItsContact()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.OrganizerName = "Tábory u Vody z.s.";
            c.OrganizerContactEmail = "info@tabory-u-vody.cz";
            c.OrganizerWebsite = "https://tabory-u-vody.cz";
        });

        var cut = Render();

        Assert.That(cut.Find("[data-camp-organizer]").TextContent.Trim(), Is.EqualTo("Tábory u Vody z.s."));
        var contact = cut.Find("[data-organizer-contact]");
        Assert.That(contact.QuerySelector("h2")!.TextContent, Is.EqualTo("Kontakt na pořadatele"));
        Assert.That(contact.TextContent, Does.Contain("Tábory u Vody z.s."));
        var email = contact.QuerySelector("[data-organizer-email]")!;
        Assert.That(email.GetAttribute("href"), Is.EqualTo("mailto:info@tabory-u-vody.cz"));
        Assert.That(email.TextContent, Does.Contain("info@tabory-u-vody.cz"));
        var web = contact.QuerySelector("[data-organizer-website]")!;
        Assert.That(web.GetAttribute("href"), Is.EqualTo("https://tabory-u-vody.cz/"));
        Assert.That(web.GetAttribute("rel"), Is.EqualTo("noopener noreferrer"));
    }

    [Test]
    public void OrganizerContact_OnlyWhatIsUsable()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.OrganizerName = "Tábory u Vody z.s.";
            c.OrganizerContactEmail = "info@tabory-u-vody.cz";
            c.OrganizerWebsite = "javascript:alert(1)";
        });

        var cut = Render();

        var contact = cut.Find("[data-organizer-contact]");
        Assert.That(contact.QuerySelectorAll("[data-organizer-email]"), Has.Length.EqualTo(1));
        Assert.That(contact.QuerySelectorAll("[data-organizer-website]"), Is.Empty, "only an http(s) address becomes a link");
    }

    [Test]
    public void OrganizerWithoutAnyContact_HasNoContactCard()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.OrganizerName = "Tábory u Vody z.s.";
            c.OrganizerContactEmail = null;
            c.OrganizerWebsite = null;
        });

        var cut = Render();

        Assert.That(cut.FindAll("[data-organizer-contact]"), Is.Empty);
        Assert.That(cut.Find("[data-camp-organizer]").TextContent.Trim(), Is.EqualTo("Tábory u Vody z.s."));
    }

    // ===== B-020: "Už máte přihlášku" for a signed-in parent =====

    private static ParentApplicationListItemResponse MyApplication(ApplicationStatus status, DateTime? submittedAt,
        string? firstName = "Ondřej", string? lastName = "Malý") => new()
    {
        ApplicationId = Guid.NewGuid(),
        CampId = TestCampId,
        CampName = "Letní dobrodružství",
        Status = status,
        SubmittedAt = submittedAt,
        ChildFirstName = firstName,
        ChildLastName = lastName,
    };

    [Test]
    public void Parent_WithASubmittedApplication_SeesForWhomAndItsStatus_WithALinkToIt()
    {
        var submitted = MyApplication(ApplicationStatus.Approved, new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc));
        _apiClient.MyApplications = [submitted];
        _authStateProvider.SetRole("Parent");

        var cut = Render();

        var link = cut.Find($"[data-existing-applications] a[data-existing-application='{submitted.ApplicationId}']");
        Assert.That(link.TextContent.Trim(), Does.EndWith("Už máte přihlášku pro Ondřej Malý – Schváleno"));
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/parent/applications/{submitted.ApplicationId}"));
        Assert.That(_apiClient.MyApplicationsQuery, Is.EqualTo((TestCampId, "createdAt")), "only this camp's applications, newest first");
        Assert.That(cut.FindAll("[data-apply-link]"), Has.Count.EqualTo(1), "another child can still be signed up");
    }

    [Test]
    public void Parent_DraftsAndCancelledApplications_AreNotTheNotice()
    {
        var submitted = MyApplication(ApplicationStatus.New, new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc), "Eva", "Malá");
        _apiClient.MyApplications =
        [
            MyApplication(ApplicationStatus.New, null, null, null),
            MyApplication(ApplicationStatus.Cancelled, new DateTime(2026, 4, 1, 8, 0, 0, DateTimeKind.Utc)),
            submitted,
        ];
        _authStateProvider.SetRole("Parent");

        var cut = Render();

        var links = cut.FindAll("[data-existing-application]");
        Assert.That(links, Has.Count.EqualTo(1));
        Assert.That(links[0].TextContent, Does.Contain("Už máte přihlášku pro Eva Malá – Nová"));
    }

    // B-023: the wizard continues the parent's unsent draft, so the button says so.
    [Test]
    public void Parent_WithAnUnsentDraft_ContinuesIt()
    {
        _apiClient.MyApplications = [MyApplication(ApplicationStatus.New, null, null, null)];
        _authStateProvider.SetRole("Parent");

        var cut = Render();

        var apply = cut.Find("[data-apply-link]");
        Assert.That(apply.TextContent, Does.Contain("Pokračovat v přihlášce"));
        Assert.That(apply.GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}/apply"));
        Assert.That(cut.FindAll("[data-existing-applications]"), Is.Empty);
    }

    [Test]
    public void Parent_WithoutADraft_SignsAChildUp()
    {
        _apiClient.MyApplications = [MyApplication(ApplicationStatus.Cancelled, null), MyApplication(ApplicationStatus.Approved, new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc))];
        _authStateProvider.SetRole("Parent");

        var cut = Render();

        Assert.That(cut.Find("[data-apply-link]").TextContent, Does.Contain("Přihlásit dítě"));
    }

    [Test]
    public void Parent_WithoutApplications_HasNoNotice()
    {
        _authStateProvider.SetRole("Parent");

        var cut = Render();

        Assert.That(_apiClient.MyApplicationsQuery, Is.Not.Null);
        Assert.That(cut.FindAll("[data-existing-applications]"), Is.Empty);
    }

    [Test]
    public void Parent_WhenTheApplicationsFailToLoad_TheDetailStillWorks()
    {
        _apiClient.MyApplicationsException = new HttpRequestException("offline");
        _authStateProvider.SetRole("Parent");

        var cut = Render();

        Assert.That(cut.FindAll("[data-existing-applications]"), Is.Empty);
        Assert.That(cut.FindAll("[data-apply-link]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
    }

    // After a failed first load, "Zkusit znovu" loads the camp and then the parent's own applications too.
    [Test]
    public void Parent_RetryAfterAFailedLoad_AlsoShowsOwnApplications()
    {
        var submitted = MyApplication(ApplicationStatus.Approved, new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc));
        _apiClient.MyApplications = [submitted];
        _apiClient.CampDetailException = new HttpRequestException("offline");
        _authStateProvider.SetRole("Parent");
        var cut = Render();
        Assert.That(_apiClient.MyApplicationsQuery, Is.Null, "no camp, no hint");

        _apiClient.CampDetailException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-existing-application]"), Has.Count.EqualTo(1)));
    }

    [TestCase(null)]
    [TestCase("Organizer")]
    [TestCase("Admin")]
    public void OnlyTheParentRole_AsksForOwnApplications(string? role)
    {
        if (role is not null) _authStateProvider.SetRole(role);

        Render();

        Assert.That(_apiClient.MyApplicationsQuery, Is.Null);
    }

    [Test]
    public void DoesNotRenderRequiredDocumentsOrCustomFieldsSections()
    {
        _apiClient.CampDetailResult = CreateCamp();

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("Požadované dokumenty"));
        Assert.That(cut.Markup, Does.Not.Contain("Vlastní pole"));
    }

    [Test]
    public void ShowsMainSectionTitlesInCzech()
    {
        _apiClient.CampDetailResult = CreateCamp();
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Popis"));
        Assert.That(cut.Markup, Does.Contain("Věkový rozsah"));
        Assert.That(cut.Markup, Does.Contain("Kapacita"));
    }

    // ===== Gender breakdown tests =====

    [Test]
    public void ShowsGenderBreakdownText_WhenDataAvailable()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TotalApplications = 10;
            c.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 2 };
        });

        var cut = Render();

        var breakdown = cut.Find("[data-gender-breakdown]");
        Assert.That(breakdown.TextContent, Does.Contain("5 chlapců"));
        Assert.That(breakdown.TextContent, Does.Contain("3 dívky"));
        Assert.That(breakdown.TextContent, Does.Contain("2 jiné"));
    }

    [Test]
    public void ShowsSegmentedProgressBar_WhenGenderDataAvailable()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TotalApplications = 10;
            c.Capacity = 30;
            c.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 2 };
        });

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("data-segmented"));
        Assert.That(cut.Markup, Does.Contain("data-segment=\"male\""));
        Assert.That(cut.Markup, Does.Contain("data-segment=\"female\""));
        Assert.That(cut.Markup, Does.Contain("data-segment=\"other\""));
    }

    [Test]
    public void HidesGenderBreakdown_WhenNull()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TotalApplications = 10;
            c.GenderBreakdown = null;
        });

        var cut = Render();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    [Test]
    public void HidesGenderBreakdown_WhenAllZero()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TotalApplications = 10;
            c.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 0, FemaleCount = 0, OtherCount = 0 };
        });

        var cut = Render();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    [Test]
    public void GenderBreakdownOmitsZeroCounts()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TotalApplications = 8;
            c.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 8, FemaleCount = 0, OtherCount = 0 };
        });

        var cut = Render();

        var breakdown = cut.Find("[data-gender-breakdown]");
        Assert.That(breakdown.TextContent, Does.Contain("8 chlapců"));
        Assert.That(breakdown.TextContent, Does.Not.Contain("dív"));
        Assert.That(breakdown.TextContent, Does.Not.Contain("jin"));
    }

    [Test]
    public void GenderBreakdownNotShown_WhenNoTotalApplications()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.TotalApplications = null;
            c.ShowCapacity = true;
            c.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 0 };
        });

        var cut = Render();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    [Test]
    public void ShowsErrorWhenCampLoadFails()
    {
        _apiClient.CampDetailException = new ApiException<ProblemDetails>(
            "Error", 404, "", null!,
            new ProblemDetails { Detail = "Tábor nebyl nalezen." }, null!);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Tábor nebyl nalezen."));
    }

    private class FakeAuthStateProvider : AuthenticationStateProvider
    {
        private ClaimsPrincipal _user = new(new ClaimsIdentity());

        public void SetRole(string role)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new(ClaimTypes.Role, role)
            };
            _user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }

        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            return Task.FromResult(new AuthenticationState(_user));
        }
    }

    private class FakeParentCampDetailApiClient : FakeTabormatApiClientBase
    {
        public CampDetailResponse CampDetailResult { get; set; } = CreateCamp();
        public Exception? CampDetailException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? CampDetailGate { get; set; }
        public int PosterCalls { get; private set; }
        public override Task<FileResponse> GetCustomPosterAsync(Guid campId, bool? download = null, CancellationToken cancellationToken = default)
        {
            PosterCalls++;
            return Task.FromResult(new FileResponse(200, new Dictionary<string, IEnumerable<string>>(), new MemoryStream("%PDF-1.4"u8.ToArray()), null!, null!));
        }

        public bool CampsGet2Called { get; private set; }
        public Guid LastCampDetailCampId { get; private set; }

        public bool RequiredDocumentsCalled { get; private set; }
        public bool CustomFieldsCalled { get; private set; }

        public override async Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken ct = default)
        {
            CampsGet2Called = true;
            LastCampDetailCampId = campId;

            if (CampDetailGate != null) await CampDetailGate.Task.WaitAsync(ct);

            if (CampDetailException is not null)
            {
                throw CampDetailException;
            }

            return CampDetailResult;
        }

        public override Task<ICollection<RequiredDocumentResponse>> GetRequiredDocumentsAsync(Guid campId, CancellationToken ct = default)
        {
            RequiredDocumentsCalled = true;
            return Task.FromResult<ICollection<RequiredDocumentResponse>>(new List<RequiredDocumentResponse>());
        }

        public override Task<ICollection<CustomFieldResponse>> GetCustomFieldsAsync(Guid campId, CancellationToken ct = default)
        {
            CustomFieldsCalled = true;
            return Task.FromResult<ICollection<CustomFieldResponse>>(new List<CustomFieldResponse>());
        }

        public List<ParentApplicationListItemResponse> MyApplications { get; set; } = new();
        public Exception? MyApplicationsException { get; set; }
        /// <summary>The camp and the order the page asked for (null = not asked).</summary>
        public (Guid? CampId, string SortBy)? MyApplicationsQuery { get; private set; }

        public override Task<PaginatedResponseOfParentApplicationListItemResponse> GetMyApplicationsAsync(
            string status = null!, Guid? campId = null, DateTimeOffset? submittedFrom = null, DateTimeOffset? submittedTo = null,
            int? page = null, int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default)
        {
            MyApplicationsQuery = (campId, sortBy);
            if (MyApplicationsException is not null)
            {
                throw MyApplicationsException;
            }

            return Task.FromResult(new PaginatedResponseOfParentApplicationListItemResponse
            {
                Items = MyApplications,
                Page = 1,
                PageSize = pageSize ?? 10,
                TotalCount = MyApplications.Count,
            });
        }
    }
}
