using AngleSharp.Dom;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The mail settings page of the organizer (D-097): how the e-mails to parents are sent (the own SMTP server with its test, otherwise the one of the
/// instance), where the replies go, and the states around it (no key for the passwords, a server that failed, the limit of the test).
/// </summary>
[TestFixture]
public class MailSettingsTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState { Role = "Organizer", OrganizerId = OrganizerId }));
        _ctx.JSInterop.SetupVoid("Tabormat.focusFirstInvalid", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.revealCenter", _ => true).SetVoidResult();
        // The signature card (D-107) is tested by its own fixture; here its editor module is a loose stand-in.
        _ctx.JSInterop.SetupModule("./js/rich-text.js").Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<MailSettings> Render()
    {
        var cut = _ctx.Render<MailSettings>();
        cut.WaitForElement("[data-mail-settings-column]");
        return cut;
    }

    // An organizer that saved no own SMTP server: the e-mails go through the one of the instance.
    private static MailSettingsResponse NoOwnServer(bool available = true) => new()
    {
        OwnSmtpAvailable = available,
        Security = OwnSmtpSecurity.StartTls,
        ReplyMode = MailReplyMode.ContactEmail,
        OwnMailboxAddress = "info@orlici.example"
    };

    private static MailSettingsResponse SavedOwnSmtp(DateTime? verifiedAt = null) => new()
    {
        OwnSmtpAvailable = true,
        Host = "smtp.orlici.example",
        Port = 587,
        Security = OwnSmtpSecurity.StartTls,
        Username = "tabor@orlici.example",
        HasPassword = true,
        OwnFromEmail = "tabor@orlici.example",
        OwnFromName = "Orlíci",
        ReplyMode = MailReplyMode.ContactEmail,
        OwnMailboxAddress = "tabor@orlici.example",
        VerifiedAt = verifiedAt
    };

    // The field of a labelled input (TextInput / Select render a label that points at the control).
    private static IElement Field(IRenderedComponent<MailSettings> cut, string label)
    {
        var labelElement = cut.FindAll("label").Single(l => l.TextContent.Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    private static void Type(IRenderedComponent<MailSettings> cut, string label, string text) => Field(cut, label).Input(text);

    private static void FillOwnSmtp(IRenderedComponent<MailSettings> cut, string password = "tajne")
    {
        Type(cut, "Server (SMTP)", "SMTP.Orlici.example");
        Type(cut, "Port", "587");
        Type(cut, "Uživatelské jméno", "tabor@orlici.example");
        Type(cut, "Heslo", password);
        Type(cut, "Adresa odesílatele", "tabor@orlici.example");
        Type(cut, "Jméno odesílatele", "Orlíci");
    }

    private static void SaveSending(IRenderedComponent<MailSettings> cut) => cut.Find("[data-mail-sending-save]").Click();

    // The element of an ElementReference passed to JS. bUnit prints its id (blazor:elementReference) only in the render that
    // created the element, so it is read right after the page has rendered its cards.
    private static string ReferenceOf(IRenderedComponent<MailSettings> cut, string selector)
    {
        var id = cut.Find(selector).GetAttribute("blazor:elementReference");
        Assert.That(id, Is.Not.Null.And.Not.Empty, "read in the render that created the element");
        return id!;
    }

    private List<ElementReference> JsTargets(string identifier) =>
        _ctx.JSInterop.Invocations.Where(i => i.Identifier == identifier).Select(i => (ElementReference)i.Arguments[0]!).ToList();

    [Test]
    public void Loads_ByTheOrganizer_AndShowsNoOwnServerAsTheDefault()
    {
        _apiClient.Settings = NoOwnServer();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastGetOrganizerId, Is.EqualTo(OrganizerId));
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Nastavení pošty"));
            Assert.That(cut.FindAll("[data-mail-sending-card] input[type='radio']"), Is.Empty, "there is no choice of the way the e-mails go out");
            Assert.That(cut.Find("[data-own-smtp-form]"), Is.Not.Null, "the form of the own server is always there");
            Assert.That(Field(cut, "Server (SMTP)").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(cut.Find("[data-own-smtp-state]").TextContent, Does.Contain("Vlastní server není nastavený."));
            Assert.That(cut.Find("[data-mail-sending-without-own]").TextContent, Does.Contain("odcházejí přes SMTP server této instalace Tabormatu"));
            Assert.That(cut.Find("[data-reply-mode-option='ContactEmail']").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("[data-mail-sending-save]").TextContent.Trim(), Is.EqualTo("Uložit"));
            Assert.That(cut.FindAll("[data-own-smtp-banner]"), Is.Empty);
            Assert.That(cut.FindAll("[data-own-smtp-unavailable]"), Is.Empty);
        });
    }

    // The state of the mail (what the mailbox holds, whether the incoming mail is processed, the e-mails that did not go out) stands first in the column.
    [Test]
    public void TheMailStatusCard_StandsInTheColumn_BeforeTheSending()
    {
        _apiClient.Settings = NoOwnServer();

        var cut = Render();

        var column = cut.Find("[data-mail-settings-column]");
        Assert.Multiple(() =>
        {
            Assert.That(column.QuerySelector("[data-organizer-mail-status] [data-mail-status='processing']"), Is.Not.Null);
            Assert.That(column.InnerHtml.IndexOf("data-organizer-mail-status", StringComparison.Ordinal),
                Is.LessThan(column.InnerHtml.IndexOf("data-mail-sending-card", StringComparison.Ordinal)));
        });
    }

    [Test]
    public void TheMailboxCard_StandsInTheColumn_AfterTheCardOfTheReplies()
    {
        _apiClient.Settings = NoOwnServer();

        var cut = Render();

        var column = cut.Find("[data-mail-settings-column]");
        Assert.Multiple(() =>
        {
            Assert.That(column.QuerySelector("[data-mailbox-card]"), Is.Not.Null);
            Assert.That(column.QuerySelector("[data-reply-mode-option='ContactEmail']"), Is.Not.Null);
            var option = column.InnerHtml.IndexOf("data-reply-mode-option", StringComparison.Ordinal);
            Assert.That(option, Is.GreaterThanOrEqualTo(0), "the replies are in the column");
            Assert.That(column.InnerHtml.IndexOf("data-mailbox-card", StringComparison.Ordinal), Is.GreaterThan(option));
        });
    }

    [Test]
    public void TheSignatureCard_StandsInTheColumn_BetweenTheRepliesAndTheMailbox()
    {
        _apiClient.Settings = NoOwnServer();

        var cut = Render();
        cut.WaitForElement("[data-mail-signature-card]");

        var html = cut.Find("[data-mail-settings-column]").InnerHtml;
        var replies = html.IndexOf("data-mail-replies-card", StringComparison.Ordinal);
        var signature = html.IndexOf("data-mail-signature-card", StringComparison.Ordinal);
        var mailbox = html.IndexOf("data-mailbox-card", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            // A card that is missing is -1, which would pass any "after" comparison: each must be there.
            Assert.That(replies, Is.GreaterThanOrEqualTo(0), "the card of the replies");
            Assert.That(signature, Is.GreaterThanOrEqualTo(0), "the card of the signature");
            Assert.That(mailbox, Is.GreaterThanOrEqualTo(0), "the card of the mailbox");
            Assert.That(signature, Is.GreaterThan(replies));
            Assert.That(signature, Is.LessThan(mailbox));
        });
    }

    // D-125: the quick replies are a card of the column, after the signature (the texts that go under it) and before the mailbox.
    [Test]
    public void TheQuickRepliesCard_StandsInTheColumn_AfterTheSignature_AndBeforeTheMailbox()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.Items.Add(FakeReplySnippetsApiClient.Snippet());

        var cut = Render();
        cut.WaitForElement("[data-reply-snippets-card]");

        var html = cut.Find("[data-mail-settings-column]").InnerHtml;
        var signature = html.IndexOf("data-mail-signature-card", StringComparison.Ordinal);
        var snippets = html.IndexOf("data-reply-snippets-card", StringComparison.Ordinal);
        var mailbox = html.IndexOf("data-mailbox-card", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(signature, Is.GreaterThanOrEqualTo(0), "the card of the signature");
            Assert.That(snippets, Is.GreaterThan(signature));
            Assert.That(mailbox, Is.GreaterThan(snippets));
        });
    }

    [Test]
    public void EveryControl_HasAName()
    {
        _apiClient.Settings = SavedOwnSmtp();

        var cut = Render();

        Assert.That(LabelBinding.UnnamedControls(cut.Find("[data-mail-settings-column]")), Is.Empty);
        Assert.That(LabelBinding.UnboundLabels(cut.Find("[data-mail-settings-column]")), Is.Empty);
    }

    [Test]
    public void LoadFailure_ShowsAnError_WithRetry()
    {
        _apiClient.GetException = new HttpRequestException("offline");

        var cut = _ctx.Render<MailSettings>();

        cut.WaitForElement("[data-error-state]");
        Assert.That(cut.FindAll("[data-mail-settings-column]"), Is.Empty);

        _apiClient.GetException = null;
        _apiClient.Settings = NoOwnServer();
        cut.Find("[data-retry-button]").Click();

        cut.WaitForElement("[data-mail-settings-column]");
    }

    // ---------------------------------------------------------------- the own server

    // A filled host is the own server: the button then tests and saves, and the port and the sender address are asked for.
    [Test]
    public void TypingAHost_MakesTheButtonTestAndSave_AndAsksForThePortAndTheSender()
    {
        _apiClient.Settings = NoOwnServer();
        var cut = Render();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mail-sending-save]").TextContent.Trim(), Is.EqualTo("Uložit"));
            Assert.That(Field(cut, "Port").GetAttribute("aria-required"), Is.Null, "no own server, nothing is required");
            Assert.That(Field(cut, "Adresa odesílatele").GetAttribute("aria-required"), Is.Null);
        });

        Type(cut, "Server (SMTP)", "smtp.orlici.example");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mail-sending-save]").TextContent.Trim(), Is.EqualTo("Otestovat a uložit"));
            Assert.That(Field(cut, "Port").GetAttribute("aria-required"), Is.EqualTo("true"));
            Assert.That(Field(cut, "Adresa odesílatele").GetAttribute("aria-required"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-own-smtp-state]").GetAttribute("data-own-smtp-state"), Is.EqualTo("unverified"));
        });
    }

    [Test]
    public void TheStateLine_SaysASavedServerThatWasNotTestedIsNotUsed()
    {
        _apiClient.Settings = SavedOwnSmtp();

        var cut = Render();

        Assert.That(cut.Find("[data-own-smtp-state]").TextContent, Does.Contain("Zatím neověřeno, server se nepoužívá"));
    }

    [Test]
    public void SavingTheOwnServer_SavesFirst_ThenTests_AndShowsItVerified()
    {
        _apiClient.Settings = NoOwnServer();
        var verifiedAt = DateTime.UtcNow;
        _apiClient.TestResult = new SmtpTestResponse { Success = true, VerifiedAt = verifiedAt };
        var cut = Render();
        FillOwnSmtp(cut);
        Field(cut, "Zabezpečení").Change(nameof(OwnSmtpSecurity.SslOnConnect));

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-own-smtp-state]").GetAttribute("data-own-smtp-state"), Is.EqualTo("verified")));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Calls, Is.EqualTo(new[] { "get", "update", "test" }), "the test works on what is saved");
            Assert.That(request.Host, Is.EqualTo("SMTP.Orlici.example"), "the server lowercases the host, the browser sends it as typed");
            Assert.That(request.Port, Is.EqualTo(587));
            Assert.That(request.Security, Is.EqualTo(OwnSmtpSecurity.SslOnConnect));
            Assert.That(request.Username, Is.EqualTo("tabor@orlici.example"));
            Assert.That(request.Password, Is.EqualTo("tajne"));
            Assert.That(request.OwnFromEmail, Is.EqualTo("tabor@orlici.example"));
            Assert.That(request.OwnFromName, Is.EqualTo("Orlíci"));
            Assert.That(request.ReplyMode, Is.EqualTo(MailReplyMode.ContactEmail), "the replies card saves by itself");
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("Server je ověřený"));
            Assert.That(cut.Find("[data-own-smtp-state]").TextContent, Does.Contain("Ověřeno"));
            Assert.That(Field(cut, "Heslo").GetAttribute("value"), Is.Null.Or.Empty, "the password is not kept in the browser");
            Assert.That(cut.FindAll("[data-own-smtp-banner]"), Is.Empty);
        });
    }

    [Test]
    public void AFailedTest_ShowsTheBannerByItsCategory_AndAnnouncesIt()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.TestResult = new SmtpTestResponse { Success = false, Category = "AuthenticationFailed" };
        var cut = Render();
        FillOwnSmtp(cut);

        SaveSending(cut);

        var banner = cut.WaitForElement("[data-own-smtp-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("failure"));
            Assert.That(banner.TextContent, Does.Contain("Server odmítl přihlášení"));
            Assert.That(banner.GetAttribute("role"), Is.EqualTo("alert"), "read out at once");
            Assert.That(_notifications.SuccessMessages, Is.Empty);
            Assert.That(cut.Find("[data-own-smtp-state]").GetAttribute("data-own-smtp-state"), Is.EqualTo("unverified"));
        });
    }

    // UX review E4b: the banner at the top of the page is out of view when the test ends (the button is at the bottom of the
    // form, on a phone 1 300 px below the banner), so the result also stands right above the button; the banner stays the one alert.
    [Test]
    public void AFailedTest_ShowsItsResult_AboveTheButton_WithoutASecondAlert()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.TestResult = new SmtpTestResponse { Success = false, Category = "ConnectionFailed" };
        var cut = Render();
        FillOwnSmtp(cut);

        SaveSending(cut);

        var result = cut.WaitForElement("[data-mail-sending-card] [data-own-smtp-test-result]");
        Assert.Multiple(() =>
        {
            Assert.That(result.GetAttribute("data-own-smtp-test-result"), Is.EqualTo("failure"));
            Assert.That(result.TextContent, Does.Contain("Server neodpovídá."));
            Assert.That(result.TextContent, Does.Contain("Zkontrolujte adresu serveru a port"));
            Assert.That(result.GetAttribute("role"), Is.Null, "the banner is read out, not this");
            Assert.That(cut.FindAll("[role=alert]"), Has.Count.EqualTo(1));
            Assert.That(result.Closest("[data-own-smtp-banner]"), Is.Null);
        });
    }

    // e2e own-smtp (after E5 made the page longer): the result stood above the button out of view once the focus came back.
    [Test]
    public void AFailedTest_BringsItsResultIntoView_AndAPassingOneDoesNot()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.TestResult = new SmtpTestResponse { Success = false, Category = "ConnectionFailed" };
        var cut = Render();
        FillOwnSmtp(cut);

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(JsTargets("Tabormat.revealCenter"), Has.Count.EqualTo(1)));
        var result = ReferenceOf(cut, "[data-own-smtp-test-result]");
        Assert.That(JsTargets("Tabormat.revealCenter").Single().Id, Is.EqualTo(result));

        _apiClient.TestResult = new SmtpTestResponse { Success = true, VerifiedAt = DateTime.UtcNow };
        Type(cut, "Heslo", "tajne");
        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-own-smtp-state]").GetAttribute("data-own-smtp-state"), Is.EqualTo("verified")));
        Assert.That(JsTargets("Tabormat.revealCenter"), Has.Count.EqualTo(1), "a passing test has no result to bring into view");
    }

    [Test]
    public void TheResultOfAFailedTest_GoesAway_WhenTheNextTestPasses()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.TestResult = new SmtpTestResponse { Success = false, Category = "TlsFailed" };
        var cut = Render();
        FillOwnSmtp(cut);
        SaveSending(cut);
        cut.WaitForElement("[data-own-smtp-test-result]");

        _apiClient.TestResult = new SmtpTestResponse { Success = true, VerifiedAt = DateTime.UtcNow };
        Type(cut, "Heslo", "tajne");
        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-own-smtp-state]").GetAttribute("data-own-smtp-state"), Is.EqualTo("verified")));
        Assert.That(cut.FindAll("[data-own-smtp-test-result]"), Is.Empty);
    }

    // UX review E4b: the button is disabled while it saves and tests, which drops the focus to the page (the next Tab went
    // to the logo); once the test has ended, the button gets it back.
    [Test]
    public void AfterTheTest_TheButtonGetsBackTheFocus_ItLostWhileDisabled()
    {
        _apiClient.Settings = NoOwnServer();
        var cut = Render();
        var button = ReferenceOf(cut, "[data-mail-sending-save]");
        FillOwnSmtp(cut);

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(JsTargets("Tabormat.focusIfLost"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(JsTargets("Tabormat.focusIfLost").Single().Id, Is.EqualTo(button));
            Assert.That(cut.Find("[data-mail-sending-save]").HasAttribute("disabled"), Is.False, "asked once the button can take it");
        });
    }

    [Test]
    public void AfterSavingTheReplies_ThatButtonGetsBackTheFocus()
    {
        _apiClient.Settings = NoOwnServer();
        var cut = Render();
        var button = ReferenceOf(cut, "[data-mail-replies-save]");

        cut.Find("[data-mail-replies-save]").Click();

        cut.WaitForAssertion(() => Assert.That(JsTargets("Tabormat.focusIfLost"), Has.Count.EqualTo(1)));
        Assert.That(JsTargets("Tabormat.focusIfLost").Single().Id, Is.EqualTo(button));
    }

    [Test]
    public void TheLimitOfTheTest_IsSaid_WithoutTheCounts()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.TestException = new ApiException("Response was null which was not expected.", 429, string.Empty, new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = Render();
        FillOwnSmtp(cut);

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-mail-sending-error]").TextContent, Does.Contain("příliš často")));
        Assert.That(_apiClient.Updates, Has.Count.EqualTo(1), "the settings were saved, only the test was refused");
    }

    [Test]
    public void ARefusedSave_ShowsTheServersMessage_AndDoesNotTest()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(400, "Při změně serveru, portu, zabezpečení nebo uživatele zadejte znovu i heslo. Uložené heslo se na jiný server neposílá.");
        var cut = Render();
        FillOwnSmtp(cut, password: "");

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-mail-sending-error]").TextContent, Does.Contain("zadejte znovu i heslo")));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.TestCalls, Is.Zero);
            Assert.That(_apiClient.Updates.Single().Password, Is.Null, "an empty password field means unchanged");
        });
    }

    [Test]
    public void Fields_AreCheckedInTheBrowser_BeforeAnyRequest()
    {
        _apiClient.Settings = NoOwnServer();
        var cut = Render();
        var card = ReferenceOf(cut, "[data-mail-sending-card]");
        Type(cut, "Server (SMTP)", "smtp.orlici.example");
        Type(cut, "Port", "70000");
        Type(cut, "Adresa odesílatele", "bez-zavinace");

        SaveSending(cut);

        var errors = cut.FindAll("p.text-status-error-text").Select(p => p.TextContent.Trim()).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(errors, Does.Contain("Port musí být číslo od 1 do 65535."));
            Assert.That(errors, Does.Contain("E-mailová adresa odesílatele nemá platný tvar."));
            Assert.That(_apiClient.Updates, Is.Empty);
            Assert.That(_apiClient.TestCalls, Is.Zero);
            // UX review E4b: the focus goes to the first field to fix (above the view), not stays on the button.
            Assert.That(JsTargets("Tabormat.focusFirstInvalid").Single().Id, Is.EqualTo(card));
            Assert.That(JsTargets("Tabormat.focusIfLost"), Is.Empty, "nothing was saved, the focus stays where it is");
        });
    }

    [Test]
    public void StoredPassword_IsNeverShown_OnlyThatOneIsStored()
    {
        _apiClient.Settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Field(cut, "Heslo").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(cut.Find("[data-own-smtp-form]").TextContent, Does.Contain("Heslo je uložené"));
            Assert.That(Field(cut, "Server (SMTP)").GetAttribute("value"), Is.EqualTo("smtp.orlici.example"));
            Assert.That(Field(cut, "Port").GetAttribute("value"), Is.EqualTo("587"));
        });
    }

    [Test]
    public void TheSavedOwnServer_SavedAgainWithoutAPassword_SendsNoPassword()
    {
        _apiClient.Settings = SavedOwnSmtp();
        var cut = Render();

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(_apiClient.TestCalls, Is.EqualTo(1)));
        Assert.That(_apiClient.Updates.Single().Password, Is.Null);
    }

    // ---------------------------------------------------------------- no own server

    // An empty host is no own server: the e-mails go through the server of the instance, and nothing of the connection is sent (the sender
    // address and name stay, they are the replies' business too).
    [Test]
    public void ClearingTheHost_SavesNoOwnServer_AndDoesNotTest()
    {
        _apiClient.Settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);
        var cut = Render();
        Type(cut, "Server (SMTP)", "");
        Assert.That(cut.Find("[data-mail-sending-save]").TextContent.Trim(), Is.EqualTo("Uložit"));

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(_notifications.LastSuccessMessage, Does.Contain("přes SMTP server této instalace")));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Host, Is.Null);
            Assert.That(request.Port, Is.Null);
            Assert.That(request.Username, Is.Null);
            Assert.That(request.Password, Is.Null);
            Assert.That(request.OwnFromEmail, Is.EqualTo("tabor@orlici.example"));
            Assert.That(request.OwnFromName, Is.EqualTo("Orlíci"));
            Assert.That(request.ReplyMode, Is.EqualTo(MailReplyMode.ContactEmail), "the replies card saves by itself");
            Assert.That(_apiClient.TestCalls, Is.Zero);
            Assert.That(Field(cut, "Server (SMTP)").GetAttribute("value"), Is.Null.Or.Empty, "the form shows what was saved");
            Assert.That(cut.Find("[data-own-smtp-state]").TextContent, Does.Contain("Vlastní server není nastavený."));
        });
    }

    // The fields of the own server are not checked while there is no host: a half-typed port is not an error of a server nobody asked for.
    [Test]
    public void WithoutAHost_NothingOfTheOwnServerIsChecked()
    {
        _apiClient.Settings = NoOwnServer();
        var cut = Render();
        Type(cut, "Port", "70000");
        Type(cut, "Adresa odesílatele", "bez-zavinace");

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-own-smtp-form] p.text-status-error-text"), Is.Empty);
            Assert.That(_apiClient.Updates.Single().Host, Is.Null);
            Assert.That(_apiClient.Updates.Single().Port, Is.Null, "no server, no port");
        });
    }

    // ---------------------------------------------------------------- without the key

    [Test]
    public void WithoutTheKey_TheOwnServerIsNotOffered_AndTheStateIsExplained()
    {
        var settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);
        settings.OwnSmtpAvailable = false;
        _apiClient.Settings = settings;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-own-smtp-unavailable]").TextContent, Does.Contain("nejde používat").And.Contain("klíč"));
            Assert.That(cut.FindAll("[data-own-smtp-form]"), Is.Empty, "the own server is not offered");
            Assert.That(cut.FindAll("[data-mail-sending-save]"), Is.Empty, "there is nothing to save in the card");
            Assert.That(cut.Find("[data-mail-sending-without-own]").TextContent.Trim(), Is.EqualTo("E-maily rodičům odcházejí přes SMTP server této instalace Tabormatu."),
                "the own server cannot be set here, so the card does not advise it (UX review P5)");
        });
    }

    // UX review P5: neither an own server (no key) nor one of the instance: the e-mails wait for whoever runs the instance, not for the organizer.
    [Test]
    public void WithoutTheKey_OnAnInstanceWithoutMail_TheCardDoesNotAskTheOrganizerToSetAServer()
    {
        var settings = NotConfigured(NoOwnServer(available: false));
        _apiClient.Settings = settings;

        var cut = Render();

        var without = cut.Find("[data-mail-sending-without-own]").TextContent.Trim();
        Assert.Multiple(() =>
        {
            Assert.That(without, Is.EqualTo("E-maily rodičům počkají: tato instalace Tabormatu žádný vlastní SMTP server nemá. Odejdou, až poštu nastaví ten, kdo instalaci spravuje."));
            Assert.That(cut.Find("[data-own-smtp-banner-text]").TextContent, Does.Not.Contain("Nastavte vlastní SMTP server"));
        });
    }

    [Test]
    public void WithoutTheKey_TheRepliesStillSave_AndCarryTheSavedServerUnchanged()
    {
        var settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);
        settings.OwnSmtpAvailable = false;
        _apiClient.Settings = settings;
        var cut = Render();
        cut.Find("[data-reply-mode-option='OwnMailbox']").Change(true);

        cut.Find("[data-mail-replies-save]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Updates.Single().Host, Is.EqualTo("smtp.orlici.example"), "the server decides, the page does not drop the saved server");
            Assert.That(_apiClient.Updates.Single().Password, Is.Null);
            Assert.That(_apiClient.Updates.Single().ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
        });
    }

    // ---------------------------------------------------------------- the replies

    [Test]
    public void TheReplies_SaveByThemselves_WithTheSavedSendingSide()
    {
        _apiClient.Settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);
        var cut = Render();
        Type(cut, "Server (SMTP)", "rozepsany.example.cz");
        cut.Find("[data-reply-mode-option='OwnMailbox']").Change(true);

        cut.Find("[data-mail-replies-save]").Click();

        cut.WaitForAssertion(() => Assert.That(_notifications.LastSuccessMessage, Does.Contain("odpovědí")));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
            Assert.That(request.Host, Is.EqualTo("smtp.orlici.example"), "an unsaved edit of the server is not saved with the replies");
            Assert.That(request.Password, Is.Null);
            Assert.That(_apiClient.TestCalls, Is.Zero);
        });
    }

    [Test]
    public void TheRepliesCard_OffersTheContactEmailAndTheOwnMailbox_AndSavesTheChoice()
    {
        var settings = NoOwnServer();
        settings.ReplyMode = MailReplyMode.OwnMailbox;
        _apiClient.Settings = settings;
        var cut = Render();
        var contact = cut.Find("[data-reply-mode-option='ContactEmail']");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-reply-mode-option]").Select(o => o.GetAttribute("data-reply-mode-option")), Is.EqualTo(new[] { "ContactEmail", "OwnMailbox" }));
            Assert.That(contact.HasAttribute("checked"), Is.False);
            Assert.That(cut.Find("[data-reply-mode-option='OwnMailbox']").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("label[for='" + contact.Id + "']").TextContent, Does.Contain("Na kontaktní e-mail").And.Contain("kontaktní e-mail vaší organizace"));
        });

        contact.Change(true);
        cut.Find("[data-mail-replies-save]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.That(_apiClient.Updates.Single().ReplyMode, Is.EqualTo(MailReplyMode.ContactEmail));
    }

    [Test]
    public void TheMailboxOfTheReplies_IsNamed()
    {
        _apiClient.Settings = NoOwnServer();

        var cut = Render();

        Assert.That(cut.Find("[data-own-mailbox-address]").TextContent, Is.EqualTo("info@orlici.example"));
    }

    // UX review P5: without a saved sender address the own mailbox is the contact e-mail, so the option says so instead of offering the same
    // address as a second choice; where the own server cannot be set (no key), it does not send the organizer to set it.
    [TestCase(true, "Dokud ji v Odesílání e-mailů nenastavíte, půjdou odpovědi na kontaktní e-mail info@orlici.example.")]
    [TestCase(false, "Vlastní server tu teď nastavit nejde, proto půjdou odpovědi na kontaktní e-mail info@orlici.example.")]
    public void WithoutASenderAddress_TheOwnMailbox_SaysTheRepliesGoToTheContactEmail(bool available, string fallback)
    {
        _apiClient.Settings = NoOwnServer(available);

        var cut = Render();

        var own = cut.Find("[data-reply-mode-option='OwnMailbox']");
        var label = cut.Find("label[for='" + own.Id + "']").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(label, Does.Contain("Do mé schránky").And.Contain("Na adresu odesílatele vašeho SMTP serveru.").And.Contain(fallback));
            Assert.That(label, Does.Not.Contain("přímo na"));
            Assert.That(cut.Find("[data-own-mailbox-fallback] [data-own-mailbox-address]").TextContent, Is.EqualTo("info@orlici.example"));
        });
    }

    [Test]
    public void WithASenderAddress_TheOwnMailbox_NamesIt()
    {
        _apiClient.Settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);

        var cut = Render();

        var own = cut.Find("[data-reply-mode-option='OwnMailbox']");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("label[for='" + own.Id + "']").TextContent, Does.Contain("Odpovědi půjdou přímo na tabor@orlici.example."));
            Assert.That(cut.FindAll("[data-own-mailbox-fallback]"), Is.Empty);
        });
    }

    // B-232: where the replies that Tabormat downloads from the organizer's mailbox are to be found.
    [Test]
    public void TheRepliesCard_SaysTheyComeToTheMailbox_WithALinkToIt()
    {
        _apiClient.Settings = NoOwnServer();

        var cut = Render();

        var link = cut.Find("[data-mail-replies-card] [data-mail-replies-inbox-link]");
        Assert.Multiple(() =>
        {
            Assert.That(link.GetAttribute("href"), Is.EqualTo("/organizer/inbox"));
            Assert.That(link.ParentElement!.TextContent, Does.Contain("které Tabormat stáhne z vaší schránky").And.Contain("najdete v poště"));
        });
    }

    // E3b-1 (D-101): the notice about new mail has its own card after the cards of the sending and the replies and saves by itself; the card of the changes to sent applications (D-144) follows.
    [Test]
    public void TheNoticeAboutNewMail_IsTheCardBeforeTheChangeNotification_AndSavesByItself()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.Settings.NotifyOnNewMail = true;
        var cut = Render();

        var cards = cut.FindAll("[data-mail-settings-column] > section");
        Assert.That(cards[^2].HasAttribute("data-mail-notify-card"), Is.True, "after the cards of the sending and of the replies");
        Assert.That(cards.Last().HasAttribute("data-change-notification-card"), Is.True, "the notice about changes of sent applications closes the page");

        cut.Find("[data-mail-notify-card] input[role='switch']").Change(false);

        cut.WaitForAssertion(() => Assert.That(_notifications.LastSuccessMessage, Does.Contain("vypnutá")));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.NotifyOnNewMail, Is.False);
            Assert.That(request.Host, Is.Null, "no own server saved, none is sent");
            Assert.That(request.ReplyMode, Is.EqualTo(MailReplyMode.ContactEmail));
            Assert.That(_apiClient.TestCalls, Is.Zero);
            Assert.That(cut.Find("[data-mail-notify-card] input[role='switch']").GetAttribute("aria-checked"), Is.EqualTo("false"),
                "the page took the answer of the server");
        });
    }

    [Test]
    public void TheOtherCards_LeaveTheNoticeAboutNewMailAlone()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.Settings.NotifyOnNewMail = false;
        var cut = Render();

        cut.Find("[data-mail-replies-save]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Updates.Single().NotifyOnNewMail, Is.Null, "null means unchanged");
            Assert.That(cut.Find("[data-mail-notify-card] input[role='switch']").GetAttribute("aria-checked"), Is.EqualTo("false"));
        });
    }

    [Test]
    public void ARefusedSaveOfTheReplies_IsShownInTheCard()
    {
        _apiClient.Settings = NoOwnServer();
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(403, "Nemáte oprávnění.");
        var cut = Render();

        cut.Find("[data-mail-replies-save]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-mail-replies-error]").TextContent, Is.EqualTo("Nemáte oprávnění.")));
    }

    // ---------------------------------------------------------------- the banner

    // ---------------------------------------------------------------- an instance without a SMTP server (UX review P4)

    private static MailSettingsResponse NotConfigured(MailSettingsResponse settings)
    {
        settings.MailNotConfigured = true;
        settings.WaitingEmailCount = 2;
        return settings;
    }

    [Test]
    public void APassingTest_TakesAwayTheNoticeThatTheMailIsNotSetUp()
    {
        _apiClient.InstanceHasNoSmtp = true;
        _apiClient.Settings = NotConfigured(NoOwnServer());
        _apiClient.TestResult = new SmtpTestResponse { Success = true, VerifiedAt = DateTime.UtcNow };
        var cut = Render();
        Assert.That(cut.Find("[data-own-smtp-banner]").GetAttribute("data-own-smtp-banner"), Is.EqualTo("notConfigured"));
        FillOwnSmtp(cut);

        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-own-smtp-state]").GetAttribute("data-own-smtp-state"), Is.EqualTo("verified")));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("Server je ověřený"));
            Assert.That(cut.FindAll("[data-own-smtp-banner]"), Is.Empty, "the own server sends now, the mail is set up");
        });
    }

    // Without an own server of the organizer and one on the instance, the e-mails wait: the card says so, and so does the save of an empty host.
    [Test]
    public void OnAnInstanceWithoutMail_TheCardAndTheSaveOfNoOwnServer_SayTheEmailsWait()
    {
        _apiClient.InstanceHasNoSmtp = true;
        _apiClient.Settings = NotConfigured(SavedOwnSmtp());
        var cut = Render();
        var without = cut.Find("[data-mail-sending-without-own]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(without, Does.Contain("počkají").And.Contain("žádný vlastní SMTP server nemá"));
            Assert.That(without, Does.Not.Contain("odcházejí přes SMTP server této instalace"));
        });

        Type(cut, "Server (SMTP)", "");
        SaveSending(cut);

        cut.WaitForAssertion(() => Assert.That(_notifications.LastWarningMessage, Does.Contain("počkají")));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.SuccessMessages, Is.Empty, "nothing goes out here without an own server");
            Assert.That(cut.Find("[data-own-smtp-banner]").GetAttribute("data-own-smtp-banner"), Is.EqualTo("notConfigured"));
            Assert.That(cut.Find("[data-mail-sending-without-own]").TextContent, Does.Contain("počkají"));
        });
    }

    [Test]
    public void WithoutAnOwnServer_OnAnInstanceWithMail_TheEmailsGoThroughTheServerOfTheInstance()
    {
        _apiClient.Settings = NoOwnServer();

        var cut = Render();

        var without = cut.Find("[data-mail-sending-without-own]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(without, Does.Contain("odcházejí přes SMTP server této instalace Tabormatu").And.Contain("z vaší adresy"));
            Assert.That(without, Does.Not.Contain("počkají"));
        });
    }

    // The server keeps the verification of the saved details when their test fails (only a change of the details takes it away), and keeps
    // using the server; the page says the same as after a reload.
    [Test]
    public void AFailedTestOfTheVerifiedServer_KeepsItVerified_AndSaysTheEmailsAreTriedAgain()
    {
        var verifiedAt = DateTime.UtcNow.AddDays(-1);
        _apiClient.Settings = SavedOwnSmtp(verifiedAt);
        _apiClient.Settings.OwnSmtpActive = true;
        _apiClient.KeepsVerification = true;
        _apiClient.TestResult = new SmtpTestResponse { Success = false, Category = "ConnectionFailed" };
        var cut = Render();

        SaveSending(cut);

        var banner = cut.WaitForElement("[data-own-smtp-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("failure"));
            Assert.That(banner.TextContent, Does.Contain("zkoušejí odeslat znovu"));
            Assert.That(cut.Find("[data-own-smtp-state]").GetAttribute("data-own-smtp-state"), Is.EqualTo("verified"));
        });
    }

    [Test]
    public void ALastFailureOfTheServer_StandsAtTheTop_AsANote()
    {
        var settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow.AddDays(-2));
        settings.LastFailureAt = DateTime.UtcNow;
        settings.LastFailureCategory = "ConnectionFailed";
        _apiClient.Settings = settings;

        var cut = Render();

        var banner = cut.Find("[data-own-smtp-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain("Server neodpovídá"));
            Assert.That(banner.GetAttribute("role"), Is.Null);
            Assert.That(banner.QuerySelector("a"), Is.Null, "the page does not link to itself");
            Assert.That(cut.FindAll("[data-own-smtp-test-result]"), Is.Empty, "the result by the button is for a test just run");
        });
    }

    // ---------------------------------------------------------------- the public demo (phase 6)

    // The API refuses every change of the mail settings on a demo: the page shows them, disables every card that saves them and says where the e-mails
    // of the demo are. The signature and the quick replies are cards of their own and stay open.
    [Test]
    public void OnTheDemo_EveryMailSettingIsReadOnly_AndThePageSaysWhereTheEmailsAre()
    {
        _features.Demo = new DemoInfoResponse();
        _apiClient.Settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.MailSettings).And.Contain("V ukázce se e-maily neodesílají"));
            Assert.That(cut.Find("a[data-demo-mail-link]").GetAttribute("href"), Is.EqualTo("/ukazka/posta"));

            Assert.That(cut.FindAll("[data-own-smtp-form] input").Where(i => !i.HasAttribute("disabled")).Select(i => i.Id), Is.Empty, "every field of the own server");
            Assert.That(cut.Find("[data-own-smtp-form] select").Closest("fieldset[disabled]"), Is.Not.Null, "the security");
            Assert.That(cut.Find("[data-mail-sending-save]").HasAttribute("disabled"), Is.True);

            Assert.That(cut.Find("[data-reply-mode]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-mail-replies-save]").HasAttribute("disabled"), Is.True);

            Assert.That(cut.Find("[data-mailbox-demo]").TextContent, Does.Contain(DemoTexts.MailSettings));
            Assert.That(cut.FindAll("[data-mailbox-setup]"), Is.Empty);
            Assert.That(cut.Find("[data-mail-notify-card] input[role='switch']").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-change-notification-card] select").Closest("fieldset[disabled]"), Is.Not.Null);
        });
    }

    // A save that gets through anyway (a stale page, a script) sends nothing: the page does not ask the server for what it refuses.
    [Test]
    public void OnTheDemo_NoCardSavesTheMailSettings()
    {
        _features.Demo = new DemoInfoResponse();
        _apiClient.Settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);
        var cut = Render();

        cut.Find("[data-mail-sending-save]").Click();
        cut.Find("[data-mail-replies-save]").Click();
        cut.Find("[data-mail-notify-card] input[role='switch']").Change(false);
        cut.Find("[data-change-notification-card] select").Change(nameof(ChangeNotificationMode.Off));

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Updates, Is.Empty);
            Assert.That(_apiClient.TestCalls, Is.Zero);
        });
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoNotice_AndTheCardsSave()
    {
        _apiClient.Settings = SavedOwnSmtp(verifiedAt: DateTime.UtcNow);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-demo-notice]"), Is.Empty);
            Assert.That(cut.FindAll("[data-mailbox-demo]"), Is.Empty);
            Assert.That(cut.Find("[data-mail-sending-save]").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("[data-reply-mode]").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("[data-mail-notify-card] input[role='switch']").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("[data-change-notification-card] select").Closest("fieldset[disabled]"), Is.Null);
        });
    }

    private sealed class FakeApiClient : FakeReplySnippetsApiClient
    {
        public MailSettingsResponse Settings { get; set; } = new();
        public Exception? GetException { get; set; }
        public Guid? LastGetOrganizerId { get; private set; }

        public Exception? UpdateException { get; set; }
        public List<UpdateMailSettingsRequest> Updates { get; } = new();

        public SmtpTestResponse TestResult { get; set; } = new() { Success = true, VerifiedAt = DateTime.UtcNow };
        public Exception? TestException { get; set; }
        public int TestCalls { get; private set; }

        /// <summary>The order of the calls: what the test of the connection works on is what was saved before.</summary>
        public List<string> Calls { get; } = new();

        /// <summary>The instance has no SMTP server of its own: a save leaves the own server unverified, so the mail is not set up.</summary>
        public bool InstanceHasNoSmtp { get; set; }

        /// <summary>The save does not change the connection details, so the server keeps their verification.</summary>
        public bool KeepsVerification { get; set; }

        public override Task<MailSettingsResponse> GetOrganizerMailSettingsAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            LastGetOrganizerId = organizerId;
            Calls.Add("get");
            return GetException is null ? Task.FromResult(Settings) : Task.FromException<MailSettingsResponse>(GetException);
        }

        public override Task<MailSettingsResponse> UpdateOrganizerMailSettingsAsync(Guid organizerId, UpdateMailSettingsRequest body, CancellationToken cancellationToken = default)
        {
            Calls.Add("update");
            Updates.Add(body);
            if (UpdateException is not null)
            {
                return Task.FromException<MailSettingsResponse>(UpdateException);
            }

            // What the server answers: the settings as saved (the password only as "one is stored").
            var verifiedAt = KeepsVerification && !string.IsNullOrWhiteSpace(body.Host) ? Settings.VerifiedAt : null;
            var ownActive = !string.IsNullOrWhiteSpace(body.Host) && verifiedAt is not null;
            Settings = new MailSettingsResponse
            {
                OwnSmtpAvailable = Settings.OwnSmtpAvailable,
                Host = body.Host,
                Port = body.Port,
                Security = body.Security,
                Username = body.Username,
                HasPassword = body.Password is not null || Settings.HasPassword,
                OwnFromEmail = body.OwnFromEmail,
                OwnFromName = body.OwnFromName,
                ReplyMode = body.ReplyMode,
                OwnMailboxAddress = body.OwnFromEmail ?? Settings.OwnMailboxAddress,
                VerifiedAt = verifiedAt,
                OwnSmtpActive = ownActive,
                MailNotConfigured = InstanceHasNoSmtp && !ownActive,
                WaitingEmailCount = InstanceHasNoSmtp && !ownActive ? 2 : 0,
                NotifyOnNewMail = body.NotifyOnNewMail ?? Settings.NotifyOnNewMail
            };
            return Task.FromResult(Settings);
        }

        public override Task<SmtpTestResponse> TestOrganizerSmtpAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            Calls.Add("test");
            TestCalls++;
            return TestException is null ? Task.FromResult(TestResult) : Task.FromException<SmtpTestResponse>(TestException);
        }

        // The card of the state of the mail the page holds is tested by its own fixture; here it only has to load.
        public override Task<OrganizerMailStatusResponse> GetMailStatusAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OrganizerMailStatusResponse());

        // The card of the mailbox the page holds (E5, D-100) is tested by its own fixture; here it stands without its form (its labels, Port or
        // Heslo, would be the same as the form of the own server above), so the tests of this page find the fields of the sending only.
        public override Task<MailboxResponse> GetOrganizerMailboxAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MailboxResponse { Available = false });

        // The card of the signature the page holds (D-107) is tested by its own fixture; here it shows the default signature.
        public override Task<EmailSignatureResponse> GetOrganizerEmailSignatureAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EmailSignatureResponse { Html = "<p>Orlíci z. s.</p>", IsDefault = true, IncludeEventBlock = true });

        public override Task<EmailSignatureHtmlResponse> PreviewOrganizerEmailSignatureAsync(Guid organizerId, EmailSignatureRequest body, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EmailSignatureHtmlResponse { Html = body.Html });
    }
}
