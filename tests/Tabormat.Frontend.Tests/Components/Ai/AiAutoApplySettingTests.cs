using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Ai;

/// <summary>
/// "Návrhy AI použít automaticky" (exception 6 of phase 6): turning it on opens the warning with the password of the account first, "Zrušit" sends nothing and "Zapnout" (only with a
/// password typed) sends the confirmation and the password the server asks for; turning it off asks nothing; a refused save leaves the switch where the server has it.
/// </summary>
[TestFixture]
public class AiAutoApplySettingTests
{
    private BunitContext _ctx = null!;
    private FakeMcpSettingsApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private List<McpSettingsResponse> _saved = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeMcpSettingsApiClient();
        _notifications = new FakeNotificationService();
        _saved = [];
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<AiAutoApplySetting> Render(bool on = false, bool disabled = false)
    {
        var settings = FakeMcpSettingsApiClient.Default();
        settings.AutoApplyProposals = on;
        settings.AutoApplyChangedAt = on ? new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc) : null;
        _api.Settings = settings;
        return _ctx.Render<AiAutoApplySetting>(p => p
            .Add(x => x.Settings, settings)
            .Add(x => x.Disabled, disabled)
            .Add(x => x.OnSaved, EventCallback.Factory.Create<McpSettingsResponse>(this, saved => _saved.Add(saved))));
    }

    private static AngleSharp.Dom.IElement Switch(IRenderedComponent<AiAutoApplySetting> cut) => cut.Find("[data-auto-apply-card] input[role='switch']");

    private static AngleSharp.Dom.IElement Password(IRenderedComponent<AiAutoApplySetting> cut) => cut.Find("[data-auto-apply-password] input");

    // What never goes in automatically, the same list on the card and in the warning (not one dense paragraph): the terms parents agree to, what the
    // application asks parents and the other kinds and fields that wait for a person even with the automatic use on.
    private static readonly string[] AlwaysWaits =
    [
        "Ceny, kapacity a jiná čísla, data a přepínače",
        "Podmínky akce, otázky a požadované dokumenty přihlášky",
        "Platby, faktury a datum vystavení dokumentu",
        "Nová akce a profil organizace",
        "Koncepty e-mailů",
        "Návrhy, které něco mažou nebo mají varování (cizí odkaz nebo účet, skrytý znak, rodné číslo)",
    ];

    private static string[] Items(AngleSharp.Dom.IElement scope) => scope.QuerySelectorAll("[data-auto-apply-manual] li").Select(li => li.TextContent.Trim()).ToArray();

    [Test]
    public void TheCard_SaysWhatGoesInAtOnce_AndListsWhatAlwaysWaits()
    {
        var cut = Render();
        var card = cut.Find("[data-auto-apply-card]");

        Assert.Multiple(() =>
        {
            Assert.That(card.QuerySelector("[data-auto-apply-lead]")?.TextContent.Trim(),
                Is.EqualTo("Návrh AI asistenta, který mění jen texty (názvy, popisy, informace pro rodiče, šablony e-mailů), se použije hned, bez vašeho kliknutí."));
            Assert.That(card.QuerySelector("[data-auto-apply-manual] p")?.TextContent.Trim(), Is.EqualTo("Vždy čekají na vás:"));
            Assert.That(Items(card), Is.EqualTo(AlwaysWaits));
        });
    }

    [Test]
    public void TheWarning_SaysTheRiskFirst_AndListsWhatYouStillConfirm()
    {
        var cut = Render();

        Switch(cut).Change(true);

        var dialog = cut.Find("[role='dialog']");
        Assert.Multiple(() =>
        {
            Assert.That(AiAutoApplySetting.WarningText,
                Is.EqualTo("Text, který napíše AI asistent, se pak k rodičům a na veřejnou stránku akce dostane bez kontroly člověka. Vypnout to můžete kdykoli."));
            Assert.That(dialog.QuerySelector("p")?.TextContent.Trim(), Is.EqualTo(AiAutoApplySetting.WarningText), "the risk comes first");
            Assert.That(dialog.QuerySelector("[data-auto-apply-manual] p")?.TextContent.Trim(), Is.EqualTo("Dál potvrzujete sami:"));
            Assert.That(Items(dialog), Is.EqualTo(AlwaysWaits), "the warning lists the same as the card");
        });
    }

    [Test]
    public void TurningItOn_OpensTheWarning_AndSendsNothingYet()
    {
        var cut = Render();

        Switch(cut).Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-confirm]").TextContent.Trim(), Is.EqualTo("Zapnout"));
            Assert.That(cut.Markup, Does.Contain("bez kontroly člověka"));
            Assert.That(Password(cut).GetAttribute("type"), Is.EqualTo("password"));
            Assert.That(Password(cut).GetAttribute("autocomplete"), Is.EqualTo("current-password"));
            Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.True, "no password, no confirmation");
            Assert.That(_api.SettingsSaves, Is.Empty);
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"), "on only once the server has it");
        });
    }

    [Test]
    public void ThePasswordTyped_EnablesTheConfirmation_AndCancelForgetsIt()
    {
        var cut = Render();
        Switch(cut).Change(true);

        Password(cut).Input("Heslo-123!");
        Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.False);
        cut.Find("[data-cancel]").Click();
        Switch(cut).Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(Password(cut).GetAttribute("value") ?? string.Empty, Is.Empty, "a cancelled dialog keeps no password");
            Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.True);
            Assert.That(_api.SettingsSaves, Is.Empty);
        });
    }

    [Test]
    public void Cancel_SendsNothing_AndLeavesItOff()
    {
        var cut = Render();
        Switch(cut).Change(true);

        cut.Find("[data-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.SettingsSaves, Is.Empty);
            Assert.That(cut.FindAll("[data-confirm]"), Is.Empty, "the warning is closed");
            Assert.That(_saved, Is.Empty);
        });
    }

    [Test]
    public void Confirm_SendsTheConfirmationAndThePassword_AndLeavesTheMainSwitchOut()
    {
        var cut = Render();
        Switch(cut).Change(true);

        Password(cut).Input("Heslo-123!");
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        var request = _api.SettingsSaves.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.AutoApplyProposals, Is.True);
            Assert.That(request.ConfirmAutoApplyRisk, Is.True);
            Assert.That(request.Password, Is.EqualTo("Heslo-123!"));
            Assert.That(request.Enabled, Is.Null, "the main switch stays as the server has it, not as this page last saw it");
            Assert.That(_saved.Single().AutoApplyProposals, Is.True);
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Návrhy AI se použijí automaticky." }));
        });
    }

    [Test]
    public void TurningItOff_AsksNothing()
    {
        var cut = Render(on: true);

        Assert.That(cut.Find("[data-auto-apply-since]").TextContent, Does.Contain("Zapnuto od"));
        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.SettingsSaves.Single().AutoApplyProposals, Is.False);
            Assert.That(_api.SettingsSaves.Single().ConfirmAutoApplyRisk, Is.False);
            Assert.That(_api.SettingsSaves.Single().Password, Is.Null, "turning it off asks for no password");
            Assert.That(cut.FindAll("[data-confirm]"), Is.Empty);
        });
    }

    [Test]
    public void ARefusedSave_SaysWhy_AndTheSwitchStaysOff()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(403, "Tato akce není v ukázce dostupná.");
        var cut = Render();
        Switch(cut).Change(true);

        Password(cut).Input("Heslo-123!");
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-auto-apply-error]").TextContent, Does.Contain("Tato akce není v ukázce dostupná.")));
        Assert.Multiple(() =>
        {
            Assert.That(_saved, Is.Empty);
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"));
        });
    }

    // A wrong password (400) keeps the warning open: the field says why, is emptied and takes the focus, nothing else on the page changes; the next
    // password typed there turns it on.
    [Test]
    public void AWrongPassword_KeepsTheWarningOpen_SaysSoAtTheField_EmptiesItAndFocusesIt()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(400, "Heslo je nesprávné.");
        var cut = Render();
        Switch(cut).Change(true);

        Password(cut).Input("Spatne-heslo");
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-auto-apply-password]").TextContent, Does.Contain("Heslo je nesprávné.")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1), "the warning stays open");
            Assert.That(Password(cut).GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(Password(cut).GetAttribute("value") ?? string.Empty, Is.Empty, "the wrong password is not kept");
            Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.True, "no password, no confirmation");
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.focusFirstInvalid"), Is.EqualTo(1), "the field takes the focus");
            Assert.That(cut.FindAll("[data-auto-apply-error]"), Is.Empty, "the refusal is said at the field, not on the card");
            Assert.That(_saved, Is.Empty);
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"));
        });

        _api.SaveException = null;
        Password(cut).Input("Heslo-123!");
        Assert.That(cut.Find("[data-auto-apply-password]").TextContent, Does.Not.Contain("Heslo je nesprávné."), "typing again clears the refusal");
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.SettingsSaves.Select(r => r.Password), Is.EqualTo(new[] { "Spatne-heslo", "Heslo-123!" }));
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty, "a save that went through closes the warning");
        });
    }

    // The password check is locked after too many wrong passwords (429): that is said in the warning too, with the text of the server or, without one, how long to wait.
    [TestCase("Příliš mnoho neúspěšných pokusů. Zkuste to znovu za 15 minut.", "Příliš mnoho neúspěšných pokusů. Zkuste to znovu za 15 minut.")]
    [TestCase(null, ApiServerError.PasswordCheckLimited)]
    public void ALockedPasswordCheck_IsSaidInTheWarning(string? serverText, string shown)
    {
        _api.SaveException = serverText is null
            ? new ApiException("Too Many Requests", 429, "", new Dictionary<string, IEnumerable<string>>(), null!)
            : ApiErrorResponses.ServiceError(429, serverText);
        var cut = Render();
        Switch(cut).Change(true);

        Password(cut).Input("Heslo-123!");
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-auto-apply-password]").TextContent, Does.Contain(shown)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-auto-apply-error]"), Is.Empty);
            Assert.That(_saved, Is.Empty);
        });
    }

    // Enter in the field of the password confirms nothing: turning the automatic use on is a dangerous step, only the button takes it.
    [Test]
    public void EnterInThePasswordField_ConfirmsNothing()
    {
        var cut = Render();
        Switch(cut).Change(true);

        Password(cut).Input("Heslo-123!");
        Password(cut).KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.Multiple(() =>
        {
            Assert.That(_api.SettingsSaves, Is.Empty);
            Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1));
        });
    }

    // Another save switched the automatic use while this one was on its way: the server refuses it (409), the card loads the settings again, hands them to the page
    // and says that what it shows now is the current state, whether the refused save turned it off or (from the warning) on.
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void ASaveThatRacedAnotherOne_LoadsTheSettingsAgain_AndSaysTheyAreCurrent(bool shownOn, bool currentOn)
    {
        _api.SaveException = ApiErrorResponses.ServiceError(409, "Nastavení se mezitím změnilo. Načtěte stránku znovu.");
        var cut = Render(on: shownOn);
        var current = FakeMcpSettingsApiClient.Default();
        current.AutoApplyProposals = currentOn;
        current.AutoApplyChangedAt = new DateTime(2026, 12, 11, 7, 0, 0, DateTimeKind.Utc);
        _api.Settings = current;

        Switch(cut).Change(!shownOn);
        if (!shownOn)
        {
            Password(cut).Input("Heslo-123!");
            cut.Find("[data-confirm]").Click();
        }

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_saved.Single(), Is.SameAs(current), "the page gets the settings as the server has them now");
            Assert.That(cut.Find("[data-auto-apply-reloaded]").TextContent, Is.EqualTo(AiAutoApplySetting.ReloadedText));
            Assert.That(cut.FindAll("[data-auto-apply-error]"), Is.Empty);
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        });
    }

    // When the settings cannot be loaded again after the 409, the card says what the server said: load the page again.
    [Test]
    public void ASaveThatRacedAnotherOne_WhoseReloadFails_SaysToLoadThePageAgain()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(409, "Nastavení se mezitím změnilo. Načtěte stránku znovu.");
        var cut = Render(on: true);
        _api.GetException = new HttpRequestException("offline");

        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-auto-apply-error]").TextContent, Does.Contain("Nastavení se mezitím změnilo. Načtěte stránku znovu.")));
        Assert.Multiple(() =>
        {
            Assert.That(_saved, Is.Empty);
            Assert.That(cut.FindAll("[data-auto-apply-reloaded]"), Is.Empty);
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void WhenTheServerDoesNotOfferIt_TheSwitchIsDisabled()
    {
        var cut = Render(disabled: true);

        Assert.That(Switch(cut).HasAttribute("disabled"), Is.True);
    }
}
