using System.Net;
using AngleSharp.Dom;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

[TestFixture]
public class PrivacyPolicyEditorTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<AuthState> _authState = null!;
    private FakePrivacyPolicyApiClient _api = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _authState = new FakeState<AuthState>(new());
        _api = new FakePrivacyPolicyApiClient();
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    private static readonly string PolicyText = "Zásady pořadatele: " + new string('x', 120);

    private IRenderedComponent<PrivacyPolicyEditor> RenderLoadedEditor(Guid organizerId)
    {
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = organizerId, IsStoreInitialized = true });
        _api.Policy = StoredPolicy("Naše zásady", 3);
        var cut = _ctx.Render<PrivacyPolicyEditor>();
        cut.WaitForState(() => cut.FindAll("#privacy-policy-content").Count == 1);
        return cut;
    }

    // D-092: the info box names the organizer's events after the types of his events (camps only → "tábory", one other
    // type → its name, a mix or an unknown context → "akce"), the pronouns agreeing with them.
    [TestCase(new[] { EventType.Camp }, "účastníků svých táborů", "registraci na vaše tábory", "registrace na tábor musíte")]
    [TestCase(new[] { EventType.Training }, "účastníků svých soustředění", "registraci na vaše soustředění", "registrace na soustředění musíte")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "účastníků svých akcí", "registraci na vaše akce", "registrace na akci musíte")]
    public void InfoBox_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(
        EventType[] types, string controller, string parents, string beforeOpening)
    {
        _authState.SetState(new AuthState
        {
            IsAuthenticated = true, Role = "Organizer", OrganizerId = Guid.NewGuid(), IsStoreInitialized = true, EventTypes = types
        });
        _api.Policy = StoredPolicy("Naše zásady", 3);

        var cut = _ctx.Render<PrivacyPolicyEditor>();
        cut.WaitForState(() => cut.FindAll("#privacy-policy-content").Count == 1);

        var text = cut.Find("[data-policy-info]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain(controller));
            Assert.That(text, Does.Contain(parents));
            Assert.That(text, Does.Contain(beforeOpening));
        });
    }

    private static void Save(IRenderedComponent<PrivacyPolicyEditor> cut) =>
        cut.FindAll("button").Single(b => b.QuerySelectorAll("span").Any(s => s.TextContent.Trim() == "Uložit")).Click();

    // Saving publishes a new version: the trimmed text goes to the organizer's policy and the page shows the
    // version the server assigned.
    [Test]
    public void Save_PutsTheTrimmedTextAndShowsTheNewVersion()
    {
        var organizerId = Guid.NewGuid();
        var cut = RenderLoadedEditor(organizerId);
        _api.SavedPolicy = new OrganizerPrivacyPolicyResponse { Content = PolicyText, Version = 4, UpdatedAt = new DateTime(2026, 10, 2, 8, 0, 0, DateTimeKind.Utc) };

        cut.Find("#privacy-policy-content").Change("  " + PolicyText + "  ");
        Save(cut);

        cut.WaitForState(() => cut.Find("[data-policy-version]").TextContent.Contains("Verze: 4"));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests.Last(), Is.EqualTo($"UpdateOrganizerPrivacyPolicyAsync {organizerId}"));
            Assert.That(_api.LastSaveRequest!.Content, Is.EqualTo(PolicyText));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zásady ochrany osobních údajů uloženy"));
            Assert.That(cut.Find("#privacy-policy-content").GetAttribute("value"), Is.EqualTo(PolicyText));
        });
    }

    [Test]
    public void RegistrationNotice_SaveUsesItsOwnVersionAndPreservesPolicyDraft()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        cut.Find("#privacy-policy-content").Input("Neuložené zásady pořadatele");
        cut.Find("#registration-notice").Input("Ukázkový text potvrzení");
        cut.Find("[data-registration-notice-editor] button").Click();
        Assert.That(_api.LastNoticeRequest!.ExpectedVersion, Is.Zero);
        Assert.That(_api.LastNoticeRequest.Text, Is.EqualTo("Ukázkový text potvrzení"));
        Assert.That(cut.Find("#privacy-policy-content").GetAttribute("value"), Is.EqualTo("Neuložené zásady pořadatele"));
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));
        Assert.That(Dialog(cut).TextContent, Does.Contain("Odejít bez uložení?"));
    }

    [Test]
    public void RegistrationNotice_UnsavedTextBlocksNavigation()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        cut.Find("#registration-notice").Input("Ukázkový text potvrzení");
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));
        Assert.That(Dialog(cut).TextContent, Does.Contain("Odejít bez uložení?"));
    }

    // ============================================================
    // LEAVING WITH UNSAVED CHANGES (O7)
    // ============================================================

    private static IElement Dialog(IRenderedComponent<PrivacyPolicyEditor> cut) => cut.WaitForElement("[role='dialog']");

    private static void ClickDialogButton(IRenderedComponent<PrivacyPolicyEditor> cut, string text) =>
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == text).Click();

    [Test]
    public void LeavingWithUnsavedChanges_AsksFirst_StayKeepsThePage_LeaveNavigates()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var start = navigation.Uri;
        cut.Find("#privacy-policy-content").Input("Naše zásady s novým odstavcem.");

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));

        Assert.That(Dialog(cut).TextContent, Does.Contain("Odejít bez uložení?"));
        Assert.That(navigation.Uri, Is.EqualTo(start));

        ClickDialogButton(cut, "Zůstat u úprav");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role='dialog']"), Is.Empty));
        Assert.That(navigation.Uri, Is.EqualTo(start));
        Assert.That(cut.Find("#privacy-policy-content").GetAttribute("value"), Is.EqualTo("Naše zásady s novým odstavcem."));

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));
        Dialog(cut);
        ClickDialogButton(cut, "Odejít");

        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/organizer/camps")));
    }

    // The card of the consent texts saves by itself, but its unsaved text is lost by leaving just the same.
    [Test]
    public void LeavingWithUnsavedConsentTexts_AsksFirst()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var start = navigation.Uri;
        cut.WaitForElement("[data-consent-texts-card] textarea").Input("Ukázkový text souhlasu (test).");

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));

        Assert.That(Dialog(cut).TextContent, Does.Contain("Odejít bez uložení?"));
        Assert.That(navigation.Uri, Is.EqualTo(start));
    }

    [Test]
    public void LeavingWithoutChanges_DoesNotAsk()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));

        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/organizer/camps")));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    // Saved text is the stored text: nothing is lost by leaving.
    [Test]
    public void LeavingAfterSaving_DoesNotAsk()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        _api.SavedPolicy = new OrganizerPrivacyPolicyResponse { Content = PolicyText, Version = 4, UpdatedAt = new DateTime(2026, 10, 2, 8, 0, 0, DateTimeKind.Utc) };
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        cut.Find("#privacy-policy-content").Change(PolicyText);
        Save(cut);
        cut.WaitForState(() => cut.Find("[data-policy-version]").TextContent.Contains("Verze: 4"));

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));

        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/organizer/camps")));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    [TestCase("")]
    [TestCase("Příliš krátké zásady.")]
    public void Save_TooShortText_ShowsErrorWithoutCallingTheApi(string content)
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());

        cut.Find("#privacy-policy-content").Change(content);
        Save(cut);

        Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain("Zásady ochrany osobních údajů musí mít alespoň 100 znaků."));
        Assert.That(_api.Requests.Where(r => r.StartsWith("UpdateOrganizerPrivacyPolicyAsync")), Is.Empty);
        Assert.That(cut.Find("[data-policy-version]").TextContent, Does.Contain("Verze: 3"), "the stored version stays");
    }

    [Test]
    public void Save_RejectedByTheServer_ShowsErrorAndKeepsTheVersion()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        _api.SaveFailure = new ApiException<ProblemDetails>("Bad Request", 400, string.Empty, null!, new ProblemDetails { Status = 400 }, null!);

        cut.Find("#privacy-policy-content").Change(PolicyText);
        Save(cut);

        cut.WaitForState(() => cut.FindAll("[role='alert']").Any(a => a.TextContent.Contains("Nepodařilo se uložit zásady.")));
        Assert.That(cut.Find("[data-policy-version]").TextContent, Does.Contain("Verze: 3"));
        Assert.That(_notifications.SuccessMessages, Is.Empty);
    }

    [Test]
    public void Save_NetworkError_ShowsError()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        _api.SaveFailure = new HttpRequestException("down");

        cut.Find("#privacy-policy-content").Change(PolicyText);
        Save(cut);

        cut.WaitForState(() => cut.FindAll("[role='alert']").Any(a => a.TextContent.Contains("Nepodařilo se uložit zásady ochrany osobních údajů.")));
        Assert.That(_notifications.SuccessMessages, Is.Empty);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    // Regression: an admin (no OrganizerId) got the editor, and saving it PUT to api/organizers/00000000-…/privacy-policy.
    [Test]
    public void AccountWithoutOrganizer_ShowsInformativeStateWithoutEditor()
    {
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Admin", IsStoreInitialized = true });

        var cut = _ctx.Render<PrivacyPolicyEditor>();

        var buttons = cut.FindAll("button").Select(b => b.TextContent).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Empty);
            Assert.That(cut.Find("[data-no-organizer]").TextContent, Does.Contain("Zásady upravuje pořadatel ve svém účtu."));
            Assert.That(cut.FindAll("#privacy-policy-content"), Is.Empty);
            Assert.That(cut.FindAll("[data-consent-texts-card], [data-parent-erasure-card]"), Is.Empty, "no organizer to act for");
            Assert.That(buttons, Has.None.Contains("Uložit"));
            Assert.That(_api.Requests, Is.Empty);
        });
    }

    [Test]
    public void Organizer_LoadsExistingPolicy()
    {
        var organizerId = Guid.NewGuid();
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = organizerId, IsStoreInitialized = true });
        _api.Policy = StoredPolicy("Naše zásady", 3);

        var cut = _ctx.Render<PrivacyPolicyEditor>();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Verze: 3")));
        Assert.That(_api.Requests, Is.EqualTo(new[] { $"GetOrganizerPrivacyPolicyAsync {organizerId}" }));
    }

    // Regression: on a phone „Verze: 1“ broke into two lines next to the last-edited time.
    [Test]
    public void VersionLine_KeepsEachItemOnOneLineAndWraps()
    {
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = Guid.NewGuid(), IsStoreInitialized = true });
        _api.Policy = StoredPolicy("Naše zásady", 1);

        var cut = _ctx.Render<PrivacyPolicyEditor>();

        var line = cut.WaitForElement("[data-policy-version]");
        Assert.That(line.ClassList, Does.Contain("flex-wrap"));
        var items = line.QuerySelectorAll("span");
        Assert.That(items, Has.Length.EqualTo(2));
        Assert.That(items.All(i => i.ClassList.Contains("whitespace-nowrap")), Is.True);
    }

    // The preview shows the text as parents will read it: a paragraph is one line of the text that wraps with the width of the screen (pre-wrap keeps
    // the breaks between paragraphs and items), and a long word such as an e-mail address breaks instead of pushing the card wider than a phone.
    [Test]
    public void Preview_ShowsTheTextVerbatim_AndWrapsItWithTheWidth()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());
        var text = "5. DOBA UCHOVÁVÁNÍ\n" + string.Join(' ', Enumerable.Repeat("Věta jednoho odstavce, která se zalomí podle šířky obrazovky.", 6))
            + "\n\nKontakt pro uplatnění práv: velmi-dlouha-adresa-poradatele-taboru@priklad-domeny-organizace.cz";
        cut.Find("#privacy-policy-content").Input(text);

        cut.FindAll("button").Single(b => b.TextContent.Contains("Náhled")).Click();

        var preview = cut.Find("[data-policy-preview]");
        Assert.Multiple(() =>
        {
            Assert.That(preview.TextContent, Is.EqualTo(text));
            Assert.That(preview.ClassList, Does.Contain("whitespace-pre-wrap"));
            Assert.That(preview.ClassList, Does.Contain("break-words"));
        });
    }

    [Test]
    public void Organizer_WithoutSavedPolicy_ShowsEmptyEditorWithoutVersion()
    {
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = Guid.NewGuid(), IsStoreInitialized = true });
        _api.Policy = new OrganizerPrivacyPolicyResponse();

        var cut = _ctx.Render<PrivacyPolicyEditor>();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#privacy-policy-content"), Has.Count.EqualTo(1)));
        Assert.That(cut.Find("#privacy-policy-content").GetAttribute("value") ?? string.Empty, Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Verze:"));
        Assert.That(cut.Markup, Does.Not.Contain("Nepodařilo se načíst zásady ochrany osobních údajů."));
    }

    // Tabormat ships no wording of the policy (decision of 2026-12-14): an empty editor says the organizer pastes its own text and offers no template to load.
    [Test]
    public void EmptyState_SaysTheOrganizerWritesItsOwnPolicy_AndOffersNoTemplate()
    {
        var organizerId = Guid.NewGuid();
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = organizerId, IsStoreInitialized = true });
        _api.Policy = new OrganizerPrivacyPolicyResponse();
        var cut = _ctx.Render<PrivacyPolicyEditor>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#privacy-policy-content"), Has.Count.EqualTo(1)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-policy-empty-hint]").TextContent, Does.Contain("Aplikace žádné znění zásad nedodává"));
            Assert.That(cut.FindAll("button").Select(b => b.TextContent), Has.None.Contains("šablon"));
            Assert.That(cut.FindAll("[data-load-template]"), Is.Empty);
            Assert.That(_api.Requests, Is.EqualTo(new[] { $"GetOrganizerPrivacyPolicyAsync {organizerId}" }), "no template is fetched");
        });

        cut.Find("#privacy-policy-content").Input("Vlastní text");

        Assert.That(cut.FindAll("[data-policy-empty-hint]"), Is.Empty);
    }

    [Test]
    public void SavedPolicy_HasNoEmptyHint()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());

        Assert.That(cut.FindAll("[data-policy-empty-hint]"), Is.Empty);
    }

    // The textarea had no programmatic label, only its placeholder. The info box says who is who: the organizer is the controller, the provider of the
    // hosting and of the e-mail services its processor; no platform stands between them and no document of one is linked.
    [Test]
    public void Editor_TextareaIsLabelled_AndTheInfoBoxNamesTheControllerAndTheProcessor()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());

        var label = cut.FindAll("label").Single(l => l.TextContent.Contains("Zásady ochrany osobních údajů"));
        Assert.That(label.GetAttribute("for"), Is.EqualTo(cut.Find("#privacy-policy-content").Id));
        var info = cut.Find("[data-policy-info]");
        Assert.Multiple(() =>
        {
            Assert.That(info.TextContent, Does.Contain("správcem osobních údajů").And.Contain("váš zpracovatel"));
            Assert.That(info.TextContent, Does.Not.Contain("Platforma").And.Not.Contain("Tábormat"));
            Assert.That(info.QuerySelectorAll("a"), Is.Empty);
        });
    }

    // Regression: the API answers 200 also for an organizer without a policy, so any failure status is a real load
    // error. The page used to render the empty editor anyway – saving it bumped the version
    // and overwrote the stored policy. A failed load must offer only a retry, never the editor.
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.InternalServerError)]
    public void Organizer_LoadFails_ShowsErrorStateInsteadOfEditor(HttpStatusCode status)
    {
        var organizerId = Guid.NewGuid();
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = organizerId, IsStoreInitialized = true });
        _api.LoadFailure = StatusFailure(status);

        var cut = _ctx.Render<PrivacyPolicyEditor>();

        cut.WaitForElement("[data-error-state]");
        AssertLoadErrorWithoutEditor(cut, "Nepodařilo se načíst data");
        Assert.That(_api.Requests, Is.EqualTo(new[] { $"GetOrganizerPrivacyPolicyAsync {organizerId}" }));
    }

    [Test]
    public void Organizer_LoadNetworkError_ShowsConnectionErrorInsteadOfEditor()
    {
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = Guid.NewGuid(), IsStoreInitialized = true });
        _api.LoadFailure = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<PrivacyPolicyEditor>();

        cut.WaitForElement("[data-error-state]");
        AssertLoadErrorWithoutEditor(cut, "Chyba připojení");
    }

    // What the organizer of the instance does about data protection besides the policy: the texts of the consents and the erasure of a parent's account.
    [Test]
    public void Organizer_SeesTheConsentTextsAndTheParentErasureUnderTheEditor()
    {
        var cut = RenderLoadedEditor(Guid.NewGuid());

        cut.WaitForElement("[data-consent-texts-card]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-parent-erasure-card]"), Has.Count.EqualTo(1));
            Assert.That(cut.Markup.IndexOf("data-consent-texts-card", StringComparison.Ordinal), Is.GreaterThan(cut.Markup.IndexOf("<textarea", StringComparison.Ordinal)));
            Assert.That(cut.Markup.IndexOf("data-parent-erasure-card", StringComparison.Ordinal), Is.GreaterThan(cut.Markup.IndexOf("data-consent-texts-card", StringComparison.Ordinal)));
        });
    }

    [Test]
    public void Organizer_LoadFails_NoCardsUnderTheError()
    {
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = Guid.NewGuid(), IsStoreInitialized = true });
        _api.LoadFailure = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<PrivacyPolicyEditor>();

        cut.WaitForElement("[data-error-state]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-consent-texts-card]"), Is.Empty);
            Assert.That(cut.FindAll("[data-parent-erasure-card]"), Is.Empty);
        });
    }

    [Test]
    public void Organizer_LoadFails_RetryLoadsStoredPolicyIntoEditor()
    {
        var organizerId = Guid.NewGuid();
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", OrganizerId = organizerId, IsStoreInitialized = true });
        _api.LoadFailure = StatusFailure(HttpStatusCode.InternalServerError);
        var cut = _ctx.Render<PrivacyPolicyEditor>();
        cut.WaitForElement("[data-error-state]");

        _api.LoadFailure = null;
        _api.Policy = StoredPolicy("Naše uložené zásady", 4);
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#privacy-policy-content"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#privacy-policy-content").GetAttribute("value"), Is.EqualTo("Naše uložené zásady"));
            Assert.That(cut.Markup, Does.Contain("Verze: 4"));
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
            Assert.That(_api.Requests, Is.EqualTo(new[]
            {
                $"GetOrganizerPrivacyPolicyAsync {organizerId}",
                $"GetOrganizerPrivacyPolicyAsync {organizerId}"
            }));
        });
    }

    private static void AssertLoadErrorWithoutEditor(IRenderedComponent<PrivacyPolicyEditor> cut, string expectedTitle)
    {
        var buttons = cut.FindAll("button").Select(b => b.TextContent).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-error-state] h3").TextContent.Trim(), Is.EqualTo(expectedTitle));
            Assert.That(cut.Find("[data-error-state] p").TextContent.Trim(),
                Is.EqualTo("Nepodařilo se načíst zásady ochrany osobních údajů."));
            Assert.That(cut.FindAll("[data-retry-button]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#privacy-policy-content"), Is.Empty, "no editor whose save would overwrite the stored policy");
            Assert.That(buttons, Has.None.Contains("Uložit"));
            Assert.That(buttons, Has.None.Contains("Načíst výchozí šablonu"));
        });
    }

    private static OrganizerPrivacyPolicyResponse StoredPolicy(string content, int version) =>
        new() { Content = content, Version = version, UpdatedAt = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc) };

    // Like the client: 404 is a declared status code (ProblemDetails), any other failure status a plain ApiException.
    private static ApiException StatusFailure(HttpStatusCode status) => status == HttpStatusCode.NotFound
        ? new ApiException<ProblemDetails>("Not Found", 404, string.Empty, null!, new ProblemDetails { Status = 404 }, null!)
        : new ApiException("The HTTP status code of the response was not expected.", (int)status, string.Empty, null!, null!);

    private sealed class FakePrivacyPolicyApiClient : FakeTabormatApiClientBase
    {
        /// <summary>What the organizer has saved; null answers 404 like an unknown organizer.</summary>
        public OrganizerPrivacyPolicyResponse? Policy { get; set; }
        public Exception? LoadFailure { get; set; }
        /// <summary>The answer of the save (default: what was sent).</summary>
        public OrganizerPrivacyPolicyResponse? SavedPolicy { get; set; }
        public Exception? SaveFailure { get; set; }
        public UpdateOrganizerPrivacyPolicyRequest? LastSaveRequest { get; private set; }
        public UpdateRegistrationNoticeRequest? LastNoticeRequest { get; private set; }

        public override Task<OrganizerPrivacyPolicyResponse> UpdateRegistrationNoticeAsync(Guid organizerId, UpdateRegistrationNoticeRequest body, CancellationToken cancellationToken = default)
        {
            LastNoticeRequest = body;
            return Task.FromResult(new OrganizerPrivacyPolicyResponse { RegistrationNotice = body.Text, RegistrationNoticeVersion = body.ExpectedVersion + 1 });
        }
        /// <summary>Every call as "Operation organizerId".</summary>
        public List<string> Requests { get; } = new();

        public override Task<OrganizerPrivacyPolicyResponse> GetOrganizerPrivacyPolicyAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            Requests.Add($"{nameof(GetOrganizerPrivacyPolicyAsync)} {organizerId}");
            if (LoadFailure is not null)
                throw LoadFailure;
            return Task.FromResult(Policy ?? throw StatusFailure(HttpStatusCode.NotFound));
        }

        // The cards under the editor (the consent texts) have their own fixtures; here they only have to load.
        public override Task<OrganizerConsentTextsResponse> GetOrganizerConsentTextsAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OrganizerConsentTextsResponse());

        public override Task<OrganizerPrivacyPolicyResponse> UpdateOrganizerPrivacyPolicyAsync(
            Guid organizerId, UpdateOrganizerPrivacyPolicyRequest body, CancellationToken cancellationToken = default)
        {
            Requests.Add($"{nameof(UpdateOrganizerPrivacyPolicyAsync)} {organizerId}");
            LastSaveRequest = body;
            if (SaveFailure is not null)
                throw SaveFailure;
            return Task.FromResult(SavedPolicy ?? new OrganizerPrivacyPolicyResponse { Content = body.Content, Version = 1 });
        }
    }
}
