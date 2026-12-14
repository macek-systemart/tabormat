using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.MailSettings;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.MailSettings;

/// <summary>
/// The card of the organizer's own mailbox (E5, D-100): the form and what it sends, the test that follows every save, the states the platform leaves the
/// mailbox in (not set, switched off, not tested, running, failing, switched off after ten failures), the buttons that act on it and that the password is never
/// kept in the page.
/// </summary>
[TestFixture]
public class OrganizerMailboxCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly DateTime LastSuccess = new(2026, 12, 2, 10, 30, 0, DateTimeKind.Utc);

    private BunitContext _ctx = null!;
    private FakeApiClient _api = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.JSInterop.SetupVoid("Tabormat.focusFirstInvalid", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    // A card without a mailbox keeps its form behind a button (B-295); most tests are about the form, so by default the button is pressed.
    private IRenderedComponent<OrganizerMailboxCard> Render(bool openSetup = true)
    {
        var cut = _ctx.Render<OrganizerMailboxCard>(p => p
            .Add(x => x.OrganizerId, OrganizerId)
            .Add(x => x.PollRefreshDelay, TimeSpan.Zero));
        cut.WaitForElement("[data-mailbox-card]");
        if (openSetup && cut.FindAll("[data-mailbox-setup]").Count == 1)
        {
            cut.Find("[data-mailbox-setup]").Click();
        }

        return cut;
    }

    private static MailboxResponse Saved(Action<MailboxResponse>? configure = null)
    {
        var mailbox = new MailboxResponse
        {
            Available = true,
            Exists = true,
            Protocol = MailboxProtocol.Imap,
            Host = "imap.orlici.example",
            Port = 993,
            Security = OwnSmtpSecurity.SslOnConnect,
            Username = "tabor@orlici.example",
            HasPassword = true,
            Folder = "INBOX",
            Enabled = true,
            VerifiedAt = LastSuccess,
            Active = true,
            LastPolledAt = LastSuccess,
            LastSuccessAt = LastSuccess,
            MaxMessageSizeMb = 25
        };
        configure?.Invoke(mailbox);
        return mailbox;
    }

    private static IElement Field(IRenderedComponent<OrganizerMailboxCard> cut, string label)
    {
        var labelElement = cut.FindAll("label").Single(l => l.TextContent.Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    private static void Type(IRenderedComponent<OrganizerMailboxCard> cut, string label, string text) => Field(cut, label).Input(text);

    private static void Save(IRenderedComponent<OrganizerMailboxCard> cut) => cut.Find("[data-mailbox-save]").Click();

    private static void FillNew(IRenderedComponent<OrganizerMailboxCard> cut, string password = "tajne")
    {
        Type(cut, "Server", "  IMAP.Orlici.example ");
        Type(cut, "Uživatelské jméno", "tabor@orlici.example");
        Type(cut, "Heslo", password);
    }

    // ---------- the form ----------

    [Test]
    public void Loads_ByTheOrganizer_AndOffersANewMailboxWithImapOverSslSwitchedOn()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_api.LastGetOrganizerId, Is.EqualTo(OrganizerId));
            Assert.That(cut.Find("[data-mailbox-card]").GetAttribute("data-mailbox-card"), Is.EqualTo("none"));
            Assert.That(cut.Find("[data-mailbox-protocol-option='Imap']").HasAttribute("checked"), Is.True);
            Assert.That(Field(cut, "Port").GetAttribute("value"), Is.EqualTo("993"));
            Assert.That(Field(cut, "Složka").GetAttribute("placeholder"), Is.EqualTo("INBOX"));
            Assert.That(cut.Find("input[type=checkbox]").HasAttribute("checked"), Is.True, "a new mailbox is for downloading");
            Assert.That(cut.Find("[data-mailbox-save]").TextContent.Trim(), Is.EqualTo("Uložit a vyzkoušet"));
            Assert.That(cut.FindAll("[data-mailbox-poll], [data-mailbox-delete], [data-mailbox-banner]"), Is.Empty);
            Assert.That(cut.Find("[data-mailbox-warnings]").TextContent, Does.Contain("samostatnou složku").And.Contain("Nechte poštu na serveru").And.Contain("Microsoft 365")
                .And.Not.Contain("přesměrování"), "the instance has no forwarding: mail comes only by the download");
        });
    }

    // ---------- without a mailbox: one sentence and a button (B-295, D-103) ----------

    [Test]
    public void WithoutAMailbox_TheCardIsOneSentenceAndAButton_AndNoForm()
    {
        var cut = Render(openSetup: false);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mailbox-card]").GetAttribute("data-mailbox-card"), Is.EqualTo("none"));
            Assert.That(cut.Find("[data-mailbox-setup]").TextContent.Trim(), Is.EqualTo("Nastavit stahování ze schránky"));
            Assert.That(cut.Find("[data-mailbox-card]").TextContent, Does.Contain("nic nemaže ani neoznačuje jako přečtenou"));
            Assert.That(cut.FindAll("[data-mailbox-form], [data-mailbox-save], [data-mailbox-warnings], input, select"), Is.Empty, "the form waits behind the button");
        });
    }

    [Test]
    public void TheButton_OpensTheFormWithItsDefaults_AndTheFocusGoesToIt()
    {
        var cut = Render(openSetup: false);

        cut.Find("[data-mailbox-setup]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-mailbox-setup]"), Is.Empty, "the button has done its job");
            Assert.That(cut.Find("[data-mailbox-form]").GetAttribute("tabindex"), Is.EqualTo("-1"), "a target the focus can be moved to");
            Assert.That(cut.Find("[data-mailbox-protocol-option='Imap']").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("[data-mailbox-save]").TextContent.Trim(), Is.EqualTo("Uložit a vyzkoušet"));
            Assert.That(cut.Find("[data-mailbox-warnings]"), Is.Not.Null);
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.focusIfLost"), Is.EqualTo(1));
            Assert.That(_api.Calls, Is.EqualTo(new[] { "get" }), "opening the form asks the server for nothing");
        });
    }

    // A form opened by mistake closes again: back to the sentence and its button, with the focus on it and nothing of what was typed.
    [Test]
    public void Cancel_ClosesTheFormOfANewMailbox_ForgetsWhatWasTyped_AndTheFocusGoesBackToTheButton()
    {
        var cut = Render();
        FillNew(cut);

        cut.Find("[data-mailbox-setup-cancel]").Click();

        var setup = cut.Find("[data-mailbox-setup]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-mailbox-form], [data-mailbox-save]"), Is.Empty);
            Assert.That(_api.Calls, Is.EqualTo(new[] { "get" }), "cancelling sends nothing");
            Assert.That(((ElementReference)_ctx.JSInterop.Invocations.Last(i => i.Identifier == "Tabormat.focusIfLost").Arguments[0]!).Id,
                Is.EqualTo(setup.GetAttribute("blazor:elementReference")));
        });

        cut.Find("[data-mailbox-setup]").Click();

        Assert.That(Field(cut, "Server").GetAttribute("value"), Is.Empty.Or.Null, "the form starts again from its defaults");
    }

    [Test]
    public void Cancel_IsNotOffered_ForASavedMailbox()
    {
        _api.Mailbox = Saved();

        var cut = Render();

        Assert.That(cut.FindAll("[data-mailbox-setup-cancel]"), Is.Empty, "a saved mailbox is removed with Odstranit schránku");
    }

    [Test]
    public void ASavedMailbox_ShowsTheFormAtOnce_WithoutTheButton()
    {
        _api.Mailbox = Saved();

        var cut = Render(openSetup: false);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-mailbox-setup]"), Is.Empty);
            Assert.That(cut.Find("[data-mailbox-form]"), Is.Not.Null);
        });
    }

    [Test]
    public void WithoutTheKeyForPasswords_TheCardOffersNoButtonToSetUp()
    {
        _api.Mailbox = new MailboxResponse { Available = false, MaxMessageSizeMb = 25 };

        var cut = Render(openSetup: false);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mailbox-unavailable]"), Is.Not.Null);
            Assert.That(cut.FindAll("[data-mailbox-setup]"), Is.Empty);
        });
    }

    [Test]
    public void TheCardSaysWhatTheDownloadDoesAndDoesNotDo()
    {
        var cut = Render();

        var text = cut.Find("[data-mailbox-card]").TextContent;

        Assert.That(text, Does.Contain("nic nemaže ani neoznačuje jako přečtenou").And.Contain("jen to, co přijde po zapnutí"));
    }

    [Test]
    public void ThePortFollowsTheTypeAndTheSecurity_WhileItIsAStandardOne()
    {
        var cut = Render();

        cut.Find("[data-mailbox-protocol-option='Pop3']").Change(true);
        var pop3Ssl = Field(cut, "Port").GetAttribute("value");
        Field(cut, "Zabezpečení").Change(nameof(OwnSmtpSecurity.StartTls));
        var pop3StartTls = Field(cut, "Port").GetAttribute("value");
        cut.Find("[data-mailbox-protocol-option='Imap']").Change(true);
        var imapStartTls = Field(cut, "Port").GetAttribute("value");

        Assert.That(new[] { pop3Ssl, pop3StartTls, imapStartTls }, Is.EqualTo(new[] { "995", "110", "143" }));
    }

    [Test]
    public void APortTheOrganizerTyped_IsNotReplaced()
    {
        var cut = Render();
        Type(cut, "Port", "1993");

        cut.Find("[data-mailbox-protocol-option='Pop3']").Change(true);
        Field(cut, "Zabezpečení").Change(nameof(OwnSmtpSecurity.StartTls));

        Assert.That(Field(cut, "Port").GetAttribute("value"), Is.EqualTo("1993"));
    }

    [Test]
    public void Pop3_HasNoFolder_AndItsWarningIsAboutTheWholeMailbox()
    {
        var cut = Render();

        cut.Find("[data-mailbox-protocol-option='Pop3']").Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("label").Any(l => l.TextContent.Trim().StartsWith("Složka", StringComparison.Ordinal)), Is.False);
            Assert.That(cut.Find("[data-mailbox-warnings]").TextContent, Does.Contain("POP3 čte celou schránku"));
        });
    }

    [Test]
    public void EveryControl_HasAName()
    {
        var cut = Render();

        var unnamed = cut.FindAll("input, select").Where(e =>
            !(e.HasAttribute("aria-label")
              || (e.Id is { Length: > 0 } id && cut.FindAll("label").Any(l => l.GetAttribute("for") == id))))
            .Select(e => e.OuterHtml).ToList();

        Assert.That(unnamed, Is.Empty);
    }

    // ---------- validation ----------

    [Test]
    public void AnEmptyForm_IsRefusedAtTheFields_WithoutARequest_AndTheFocusGoesToTheFirstOne()
    {
        var cut = Render();

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Updates, Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Vyplňte adresu serveru.").And.Contain("Vyplňte uživatelské jméno."));
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.focusFirstInvalid"), Is.EqualTo(1));
        });
    }

    [Test]
    public void ANewMailbox_NeedsAPassword_AndABadPortIsSaidAtTheField()
    {
        var cut = Render();
        Type(cut, "Server", "imap.orlici.example");
        Type(cut, "Uživatelské jméno", "tabor@orlici.example");
        Type(cut, "Port", "99999");

        Save(cut);
        Type(cut, "Port", "993");
        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Updates, Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Zadejte heslo ke schránce."));
        });
    }

    [Test]
    public void AChangedServer_AsksForThePasswordAgain_AndSendsNothing()
    {
        _api.Mailbox = Saved();
        var cut = Render();

        Type(cut, "Server", "imap.jiny.cz");
        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Updates, Is.Empty);
            Assert.That(cut.Markup, Does.Contain("zadejte znovu i heslo"));
        });
    }

    // ---------- saving and testing ----------

    [Test]
    public void ANewMailbox_IsSavedAsTyped_ThenTested_AndTheCardShowsItRunning()
    {
        _api.TestResult = new MailboxTestResponse { Success = true, MessageCount = 12, VerifiedAt = LastSuccess };
        var cut = Render();
        FillNew(cut);

        Save(cut);

        var request = _api.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Protocol, Is.EqualTo(MailboxProtocol.Imap));
            Assert.That(request.Host, Is.EqualTo("IMAP.Orlici.example"), "trimmed");
            Assert.That(request.Port, Is.EqualTo(993));
            Assert.That(request.Security, Is.EqualTo(OwnSmtpSecurity.SslOnConnect));
            Assert.That(request.Username, Is.EqualTo("tabor@orlici.example"));
            Assert.That(request.Password, Is.EqualTo("tajne"));
            Assert.That(request.Folder, Is.Null, "empty means the main folder");
            Assert.That(request.Enabled, Is.True);
            Assert.That(_api.Calls, Is.EqualTo(new[] { "get", "update", "test", "get" }), "the test works on what was saved, then the state is read");
            Assert.That(cut.Find("[data-mailbox-state]").GetAttribute("data-mailbox-state"), Is.EqualTo("active"));
            Assert.That(cut.Find("[data-mailbox-test-result='success']").TextContent, Does.Contain("12 zpráv").And.Contain("jen nová pošta od teď"));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Schránka je ověřená. Tabormat z ní stahuje novou poštu."));
        });
    }

    // The test is bound by the server to 45 seconds (it has to end before the 60 seconds of the proxy in front of the API), and the card promises no more.
    [Test]
    public void WhileTheTestRuns_TheCardSaysItMayTakeUpTo45Seconds()
    {
        _api.TestGate = new TaskCompletionSource<MailboxTestResponse>();
        var cut = Render();
        FillNew(cut);

        Save(cut);

        Assert.That(cut.Find("[data-mailbox-testing]").TextContent, Is.EqualTo("Zkouška může trvat až 45 sekund."));
        _api.TestGate.SetResult(new MailboxTestResponse { Success = true, MessageCount = 1, VerifiedAt = LastSuccess });
    }

    [TestCase(0, "0 zpráv")]
    [TestCase(1, "1 zpráva")]
    [TestCase(3, "3 zprávy")]
    [TestCase(12, "12 zpráv")]
    public void TheNumberOfMessagesInTheTestedMailbox_IsInCzechPlural(int count, string expected)
    {
        _api.TestResult = new MailboxTestResponse { Success = true, MessageCount = count, VerifiedAt = LastSuccess };
        var cut = Render();
        FillNew(cut);

        Save(cut);

        Assert.That(cut.Find("[data-mailbox-test-result='success']").TextContent, Does.Contain($"je v ní {expected}."));
    }

    [Test]
    public void ThePassword_IsNotKeptInThePage_AfterTheSave()
    {
        var cut = Render();
        FillNew(cut, password: "Tajne-Heslo-123");

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(Field(cut, "Heslo").GetAttribute("value") ?? string.Empty, Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Tajne-Heslo-123"));
            Assert.That(cut.Find("[data-mailbox-card]").TextContent, Does.Contain("Heslo je uložené"));
        });
    }

    [Test]
    public void ATestThatFailed_IsWordedByItsCategory_AndTheMailboxStaysNotTested()
    {
        _api.TestResult = new MailboxTestResponse { Success = false, Category = MailboxFailureCategories.AuthenticationFailed };
        var cut = Render();
        FillNew(cut);

        Save(cut);

        var result = cut.Find("[data-mailbox-test-result='failure']").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(result, Does.Contain("Server odmítl přihlášení").And.Contain("heslo pro aplikace"));
            Assert.That(cut.FindAll("[data-mailbox-test-result='success']"), Is.Empty);
            Assert.That(cut.Find("[data-mailbox-state]").GetAttribute("data-mailbox-state"), Is.EqualTo("unverified"));
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
        });
    }

    [Test]
    public void AMailboxThatIsSwitchedOff_IsSavedAndTested_ButNotActivated()
    {
        var cut = Render();
        FillNew(cut);
        cut.Find("input[type=checkbox]").Change(false);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Updates.Single().Enabled, Is.False);
            Assert.That(cut.Find("[data-mailbox-state]").GetAttribute("data-mailbox-state"), Is.EqualTo("off"));
            Assert.That(cut.Find("[data-mailbox-test-result='success']").TextContent, Does.Contain("Stahování je vypnuté"));
        });
    }

    [Test]
    public void ASavedMailbox_IsSavedWithoutAPassword_WhenTheConnectionIsTheSame()
    {
        _api.Mailbox = Saved();
        var cut = Render();
        Type(cut, "Složka", "Tabor");

        Save(cut);

        var request = _api.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Password, Is.Null, "the stored one stays");
            Assert.That(request.Folder, Is.EqualTo("Tabor"));
        });
    }

    [Test]
    public void ARefusedSave_IsShownWithTheServersWords_AndNoTestFollows()
    {
        _api.UpdateException = ApiErrorResponses.ServiceError(400, "Tento server nelze použít.");
        var cut = Render();
        FillNew(cut);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mailbox-error]").TextContent, Does.Contain("Tento server nelze použít."));
            Assert.That(_api.Calls, Does.Not.Contain("test"));
        });
    }

    [Test]
    public void TheLimitOfTheTest_IsSaidInWords()
    {
        _api.TestException = new ApiException("Response was null which was not expected.", 429, string.Empty, new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = Render();
        FillNew(cut);

        Save(cut);

        Assert.That(cut.Find("[data-mailbox-error]").TextContent, Does.Contain("příliš často"));
    }

    // ---------- the states ----------

    [Test]
    public void AMailboxThatRuns_SaysWhenItLastSucceeded_AndHowManyMessagesWereLeftOut()
    {
        _api.Mailbox = Saved(m => m.SkippedTooLargeCount = 2);

        var cut = Render();

        var state = cut.Find("[data-mailbox-state]");
        Assert.Multiple(() =>
        {
            Assert.That(state.GetAttribute("data-mailbox-state"), Is.EqualTo("active"));
            Assert.That(state.TextContent, Does.Contain("Stahování běží").And.Contain("02.12.2026").And.Contain("Zpráv větších než 25 MB se vynechalo: 2"));
            Assert.That(cut.FindAll("[data-mailbox-banner]"), Is.Empty);
            Assert.That(cut.Find("[data-mailbox-poll]").TextContent.Trim(), Is.EqualTo("Stáhnout hned"));
            Assert.That(cut.Find("[data-mailbox-delete]"), Is.Not.Null);
        });
    }

    [Test]
    public void AMailboxThatWasNeverTested_SaysThatNothingIsDownloadedYet()
    {
        _api.Mailbox = Saved(m =>
        {
            m.VerifiedAt = null;
            m.Active = false;
        });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mailbox-state]").GetAttribute("data-mailbox-state"), Is.EqualTo("unverified"));
            Assert.That(cut.Find("[data-mailbox-state]").TextContent, Does.Contain("zatím není ověřená"));
            Assert.That(cut.FindAll("[data-mailbox-poll]"), Is.Empty, "nothing to download yet");
        });
    }

    [Test]
    public void AMailboxTheOrganizerSwitchedOff_SaysSo()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Enabled = false;
            m.Active = false;
        });

        var cut = Render();

        Assert.That(cut.Find("[data-mailbox-state]").TextContent, Does.Contain("Stahování je vypnuté"));
        Assert.That(cut.Find("input[type=checkbox]").HasAttribute("checked"), Is.False);
    }

    [Test]
    public void AFailingMailbox_ShowsWhatFailedAndWhatToDo_AndThatItKeepsTrying()
    {
        _api.Mailbox = Saved(m =>
        {
            m.LastErrorCategory = MailboxFailureCategories.ConnectionFailed;
            m.ConsecutiveFailures = 3;
        });

        var cut = Render();

        var banner = cut.Find("[data-mailbox-banner='failing']");
        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain("Server neodpovídá").And.Contain("Zkontrolujte adresu serveru").And.Contain("po 10 neúspěších"));
            Assert.That(banner.TextContent, Does.Not.Contain("imap.orlici.example"), "no text of the organizer's server");
            Assert.That(banner.QuerySelector("button"), Is.Null, "nothing to switch on: it still runs");
            Assert.That(cut.Find("[data-mailbox-state]").GetAttribute("data-mailbox-state"), Is.EqualTo("failing"));
        });
    }

    [Test]
    public void AnUnknownCategory_GetsTheGeneralWords()
    {
        _api.Mailbox = Saved(m => m.LastErrorCategory = "SomethingNewer");

        var cut = Render();

        Assert.That(cut.Find("[data-mailbox-banner='failing']").TextContent, Does.Contain("Stažení pošty se nepovedlo"));
    }

    [Test]
    public void AMailboxThePlatformSwitchedOff_SaysWhy_HasNoSwitch_AndOneButtonToSwitchItOnAgain()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Enabled = false;
            m.Active = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.ConsecutiveFailures = 10;
            m.LastErrorCategory = MailboxFailureCategories.AuthenticationFailed;
        });

        var cut = Render();

        var banner = cut.Find("[data-mailbox-banner='disabled']");
        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain("Stahování pošty jsme vypnuli").And.Contain("10× po sobě selhala").And.Contain("server odmítl přihlášení"));
            Assert.That(cut.Find("[data-mailbox-reenable]").TextContent.Trim(), Is.EqualTo("Zapnout stahování znovu"));
            Assert.That(cut.FindAll("input[type=checkbox]"), Is.Empty, "the one button is the way back");
            Assert.That(cut.Find("[data-mailbox-card]").GetAttribute("data-mailbox-card"), Is.EqualTo("disabled"));
        });
    }

    [Test]
    public void SwitchingItOnAgain_SendsTheSavedSettingsSwitchedOn_WithoutThePassword_AndTestsAtOnce()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Enabled = false;
            m.Active = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.ConsecutiveFailures = 10;
            m.Folder = "Tabor";
        });
        var cut = Render();

        cut.Find("[data-mailbox-reenable]").Click();

        var request = _api.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Enabled, Is.True);
            Assert.That(request.Password, Is.Null);
            Assert.That((request.Host, request.Port, request.Username, request.Folder), Is.EqualTo(("imap.orlici.example", 993, "tabor@orlici.example", "Tabor")));
            Assert.That(_api.Calls, Is.EqualTo(new[] { "get", "update", "test", "get" }));
            Assert.That(cut.FindAll("[data-mailbox-banner]"), Is.Empty);
            Assert.That(cut.Find("[data-mailbox-state]").GetAttribute("data-mailbox-state"), Is.EqualTo("active"));
        });
    }

    [Test]
    public void SavingAMailboxThePlatformSwitchedOff_IsSwitchingItOn_WhateverTheFormSays()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Enabled = false;
            m.Active = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
        });
        var cut = Render();
        Type(cut, "Heslo", "nove-heslo");

        Save(cut);

        Assert.That(_api.Updates.Single().Enabled, Is.True);
    }

    [Test]
    public void WithoutTheKeyForPasswords_TheCardSaysSo_AndOffersNoForm()
    {
        _api.Mailbox = new MailboxResponse { Available = false, MaxMessageSizeMb = 25 };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mailbox-unavailable]").TextContent,
                Does.Contain("nejde používat").And.Contain("chybí klíč k uloženým heslům").And.Not.Contain("přesměrování"));
            Assert.That(cut.FindAll("[data-mailbox-form], [data-mailbox-save]"), Is.Empty);
        });
    }

    // A mailbox that was saved while the key was there stays stored without it; the card offers the way to get rid of it.
    [Test]
    public void WithoutTheKeyForPasswords_AMailboxThatExists_CanStillBeDeleted()
    {
        _api.Mailbox = Saved(m => m.Available = false);
        var cut = Render();

        Assert.That(cut.Find("[data-mailbox-unavailable]").TextContent, Does.Contain("Uložená schránka s heslem"));
        cut.Find("[data-mailbox-delete]").Click();
        Assert.That(cut.Markup, Does.Contain("Odstranit schránku?"));
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-mailbox-delete]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Deletes, Is.EqualTo(1));
            Assert.That(cut.Find("[data-mailbox-unavailable]").TextContent, Does.Not.Contain("Uložená schránka"));
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("Schránka byla odstraněna"));
        });
    }

    [Test]
    public void WithoutTheKeyForPasswords_AFailedDelete_IsShown_AndTheButtonStays()
    {
        _api.Mailbox = Saved(m => m.Available = false);
        _api.DeleteException = ApiErrorResponses.ServiceError(500, "Schránku se nepodařilo odstranit.");
        var cut = Render();

        cut.Find("[data-mailbox-delete]").Click();
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-mailbox-error]").TextContent, Does.Contain("nepodařilo odstranit")));
        Assert.That(cut.Find("[data-mailbox-delete]"), Is.Not.Null);
    }

    [Test]
    public void WithoutTheKeyForPasswords_NoMailbox_OffersNothingToDelete()
    {
        _api.Mailbox = new MailboxResponse { Available = false, MaxMessageSizeMb = 25 };

        var cut = Render();

        Assert.That(cut.FindAll("[data-mailbox-delete]"), Is.Empty);
    }

    // The server keeps the starting point only for the same mailbox, so the form says when the mail of the outage will not be downloaded.
    [Test]
    public void ForAMailboxThePlatformSwitchedOff_ChangingTheUser_SaysTheMailOfTheOutageIsNotDownloaded()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Enabled = false;
            m.Active = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.ConsecutiveFailures = 10;
        });
        var cut = Render();
        Assert.That(cut.FindAll("[data-mailbox-startover-warning]"), Is.Empty, "nothing changed yet");

        Type(cut, "Uživatelské jméno", "jiny@orlici.example");

        Assert.That(cut.Find("[data-mailbox-startover-warning]").TextContent, Does.Contain("Pošta z doby výpadku se nestáhne"));
    }

    [Test]
    public void ForAMailboxThePlatformSwitchedOff_ChangingTheFolderOrTheType_SaysTheSame_ButNotTheServerOfAnImapMailbox()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Enabled = false;
            m.Active = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
        });
        var cut = Render();

        Type(cut, "Server", "imap.jiny.cz");
        Assert.That(cut.FindAll("[data-mailbox-startover-warning]"), Is.Empty, "an IMAP server that is repaired goes on from where it was");
        Type(cut, "Port", "143");
        Assert.That(cut.FindAll("[data-mailbox-startover-warning]"), Is.Empty, "a repaired port as well");

        Type(cut, "Složka", "Tabor");
        Assert.That(cut.Find("[data-mailbox-startover-warning]"), Is.Not.Null);
        Type(cut, "Složka", "inbox");
        Assert.That(cut.FindAll("[data-mailbox-startover-warning]"), Is.Empty, "the main folder is the same one whatever its case");

        cut.Find("[data-mailbox-protocol-option='Pop3']").Change(true);
        Assert.That(cut.Find("[data-mailbox-startover-warning]"), Is.Not.Null, "another type is another mailbox");
    }

    [Test]
    public void ForAPop3MailboxThePlatformSwitchedOff_ChangingTheServer_SaysTheMailOfTheOutageIsNotDownloaded()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Protocol = MailboxProtocol.Pop3;
            m.Port = 995;
            m.Host = "pop.orlici.example";
            m.Enabled = false;
            m.Active = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
        });
        var cut = Render();
        Type(cut, "Port", "110");
        Assert.That(cut.FindAll("[data-mailbox-startover-warning]"), Is.Empty);

        Type(cut, "Server", "pop.jiny.cz");

        Assert.That(cut.Find("[data-mailbox-startover-warning]"), Is.Not.Null);
    }

    [Test]
    public void TheWarningAboutTheMailOfTheOutage_IsOnlyForAMailboxThePlatformSwitchedOff()
    {
        _api.Mailbox = Saved();
        var cut = Render();

        Type(cut, "Uživatelské jméno", "jiny@orlici.example");

        Assert.That(cut.FindAll("[data-mailbox-startover-warning]"), Is.Empty);
    }

    // "Než schránku zapnete" is for setting up: a mailbox that has run needs no reminder under its form, until it is about to become another one.
    [TestCase("active")]
    [TestCase("failing")]
    [TestCase("disabled")]
    public void TheWarningsBeforeSwitchingOn_AreNotShown_ForAMailboxThatHasRun_UntilTheFormMakesItAnotherOne(string state)
    {
        _api.Mailbox = Saved(m =>
        {
            switch (state)
            {
                case "failing":
                    m.LastErrorCategory = MailboxFailureCategories.ConnectionFailed;
                    m.ConsecutiveFailures = 3;
                    break;
                case "disabled":
                    m.Enabled = false;
                    m.Active = false;
                    m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
                    m.ConsecutiveFailures = 10;
                    break;
            }
        });
        var cut = Render();
        Assert.That(cut.Find("[data-mailbox-state]").GetAttribute("data-mailbox-state"), Is.EqualTo(state));
        Assert.That(cut.FindAll("[data-mailbox-warnings]"), Is.Empty, "the mailbox was set up already");

        Type(cut, "Server", "imap.jiny.cz");
        Assert.That(cut.FindAll("[data-mailbox-warnings]"), Is.Empty, "a repaired server is the same mailbox");

        Type(cut, "Uživatelské jméno", "jiny@orlici.example");
        Assert.That(cut.Find("[data-mailbox-warnings]").TextContent, Does.Contain("samostatnou složku"), "another mailbox is set up anew");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TheWarningsBeforeSwitchingOn_StayForAMailboxThatHasNotRun(bool switchedOff)
    {
        _api.Mailbox = Saved(m =>
        {
            m.Active = false;
            if (switchedOff)
            {
                m.Enabled = false;
            }
            else
            {
                m.VerifiedAt = null;
            }
        });

        var cut = Render();

        Assert.That(cut.Find("[data-mailbox-warnings]").TextContent, Does.Contain("samostatnou složku"));
    }

    [Test]
    public void TheBannerOfAMailboxThePlatformSwitchedOff_SaysWhatHappenedAndWhatToDo_AndLeavesTheConditionsToTheForm()
    {
        _api.Mailbox = Saved(m =>
        {
            m.Enabled = false;
            m.Active = false;
            m.DisabledReason = MailboxDisabledReasons.TooManyFailures;
            m.ConsecutiveFailures = 10;
            m.LastErrorCategory = MailboxFailureCategories.AuthenticationFailed;
        });

        var cut = Render();

        var text = cut.Find("[data-mailbox-banner-text]").TextContent;
        var failure = MailboxFailureText.For(MailboxFailureCategories.AuthenticationFailed);
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("10× po sobě selhala").And.Contain(failure.Title.ToLowerInvariant()).And.Contain(failure.Advice));
            Assert.That(text, Does.Not.Contain("pokud neměníte").And.Not.Contain("mezitím přišla").And.Not.Contain("po zapnutí"), "the conditions are the form's (B-297)");
            Assert.That(System.Text.RegularExpressions.Regex.Matches(text, @"[.!?](\s|$)").Count, Is.LessThanOrEqualTo(3), "a short strip on a phone (the dots of the date are no sentence)");
        });
    }

    [Test]
    public void ALoadThatFailed_ShowsAnErrorWithRetry_AndTheRetryLoads()
    {
        _api.GetException = new HttpRequestException("offline");
        var cut = _ctx.Render<OrganizerMailboxCard>(p => p.Add(x => x.OrganizerId, OrganizerId));
        cut.WaitForElement("[data-mailbox-card='error']");

        _api.GetException = null;
        cut.Find("button").Click();

        cut.WaitForElement("[data-mailbox-setup]");
        Assert.That(_api.GetCalls, Is.EqualTo(2));
    }

    // ---------- the buttons ----------

    [Test]
    public void DownloadNow_AsksTheServer_ThenReadsTheStateAgain()
    {
        _api.Mailbox = Saved();
        var cut = Render();

        cut.Find("[data-mailbox-poll]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Calls, Is.EqualTo(new[] { "get", "poll", "get" }));
            Assert.That(cut.Find("[data-mailbox-polled]").TextContent, Does.Contain("Stahování je spuštěné"));
        });
    }

    [Test]
    public void DownloadNow_RefusedByTheServer_IsShown()
    {
        _api.Mailbox = Saved();
        _api.PollException = ApiErrorResponses.ServiceError(409, "Není co stahovat. Schránku nejdřív otestujte a zapněte stahování.");
        var cut = Render();

        cut.Find("[data-mailbox-poll]").Click();

        Assert.That(cut.Find("[data-mailbox-error]").TextContent, Does.Contain("Není co stahovat"));
    }

    [Test]
    public void Deleting_AsksFirst_AndDoesNothingOnCancel()
    {
        _api.Mailbox = Saved();
        var cut = Render();

        cut.Find("[data-mailbox-delete]").Click();
        var dialog = cut.Markup;
        cut.Find("[data-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(dialog, Does.Contain("Odstranit schránku?").And.Contain("Smaže se uložené heslo").And.Contain("Pošta, která už je v Tabormatu, zůstane."));
            Assert.That(_api.Deletes, Is.Zero);
            Assert.That(cut.Find("[data-mailbox-card]").GetAttribute("data-mailbox-card"), Is.EqualTo("active"));
        });
    }

    [Test]
    public void Deleting_RemovesTheMailbox_AndTheFormStartsFresh()
    {
        _api.Mailbox = Saved();
        var cut = Render();

        cut.Find("[data-mailbox-delete]").Click();
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-mailbox-card]").GetAttribute("data-mailbox-card"), Is.EqualTo("none")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Deletes, Is.EqualTo(1));
            Assert.That(cut.FindAll("[data-mailbox-delete]"), Is.Empty);
            Assert.That(cut.FindAll("[data-mailbox-form]"), Is.Empty, "without a mailbox the card is the sentence and the button again");
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("Schránka byla odstraněna"));
        });
        cut.Find("[data-mailbox-setup]").Click();
        Assert.That(Field(cut, "Server").GetAttribute("value") ?? string.Empty, Is.Empty, "the form starts fresh");
    }

    // ---------- the fake ----------

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public MailboxResponse Mailbox { get; set; } = new() { Available = true, MaxMessageSizeMb = 25 };
        public Exception? GetException { get; set; }
        public Guid? LastGetOrganizerId { get; private set; }
        public int GetCalls { get; private set; }
        public Exception? UpdateException { get; set; }
        public List<UpdateMailboxRequest> Updates { get; } = new();
        public MailboxTestResponse TestResult { get; set; } = new() { Success = true, MessageCount = 3, VerifiedAt = LastSuccess };
        public Exception? TestException { get; set; }

        /// <summary>When set, the test does not answer until the test completes it: the card is seen while the test runs.</summary>
        public TaskCompletionSource<MailboxTestResponse>? TestGate { get; set; }

        public Exception? PollException { get; set; }
        public Exception? DeleteException { get; set; }
        public int Deletes { get; private set; }

        /// <summary>The order of the calls.</summary>
        public List<string> Calls { get; } = new();

        public override Task<MailboxResponse> GetOrganizerMailboxAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            LastGetOrganizerId = organizerId;
            GetCalls++;
            Calls.Add("get");
            return GetException is null ? Task.FromResult(Mailbox) : Task.FromException<MailboxResponse>(GetException);
        }

        // What the server answers: the mailbox as saved (the password only as "one is stored"); a changed mailbox is not tested yet and a
        // mailbox the platform switched off that is saved again is switched on.
        public override Task<MailboxResponse> UpdateOrganizerMailboxAsync(Guid organizerId, UpdateMailboxRequest body, CancellationToken cancellationToken = default)
        {
            Calls.Add("update");
            Updates.Add(body);
            if (UpdateException is not null)
            {
                return Task.FromException<MailboxResponse>(UpdateException);
            }

            Mailbox = new MailboxResponse
            {
                Available = true,
                Exists = true,
                Protocol = body.Protocol,
                Host = body.Host.Trim().ToLowerInvariant(),
                Port = body.Port,
                Security = body.Security,
                Username = body.Username,
                HasPassword = body.Password is not null || Mailbox.HasPassword,
                Folder = body.Folder ?? "INBOX",
                Enabled = body.Enabled,
                EnabledAt = body.Enabled ? LastSuccess : null,
                VerifiedAt = null,
                Active = false,
                MaxMessageSizeMb = Mailbox.MaxMessageSizeMb
            };
            return Task.FromResult(Mailbox);
        }

        public override Task<MailboxTestResponse> TestOrganizerMailboxAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            Calls.Add("test");
            if (TestGate is not null)
            {
                return TestGate.Task;
            }

            if (TestException is not null)
            {
                return Task.FromException<MailboxTestResponse>(TestException);
            }

            if (TestResult.Success)
            {
                Mailbox.VerifiedAt = TestResult.VerifiedAt;
                Mailbox.Active = Mailbox.Enabled;
                Mailbox.LastErrorCategory = null;
            }
            else
            {
                Mailbox.LastErrorCategory = TestResult.Category;
            }

            return Task.FromResult(TestResult);
        }

        public override Task<MailboxResponse> PollOrganizerMailboxNowAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            Calls.Add("poll");
            return PollException is null ? Task.FromResult(Mailbox) : Task.FromException<MailboxResponse>(PollException);
        }

        public override Task DeleteOrganizerMailboxAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            if (DeleteException is not null)
            {
                return Task.FromException(DeleteException);
            }

            Deletes++;
            Mailbox = new MailboxResponse { Available = Mailbox.Available, MaxMessageSizeMb = Mailbox.MaxMessageSizeMb };
            return Task.CompletedTask;
        }
    }
}
