using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Ai;

/// <summary>
/// "Povolit AI přístup ke všem údajům": turning it on opens one confirmation that says whose the responsibility is, without a password; "Zrušit" sends nothing and "Povolit" sends the confirmation the
/// server asks for and no other switch; turning it off asks nothing; a refused save says why and leaves the switch where the server has it.
/// </summary>
[TestFixture]
public class AiAllDataSettingTests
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

    private IRenderedComponent<AiAllDataSetting> Render(bool on = false, bool disabled = false)
    {
        _api.Settings.AllowSensitiveData = on;
        return _ctx.Render<AiAllDataSetting>(p => p
            .Add(x => x.Settings, _api.Settings)
            .Add(x => x.Disabled, disabled)
            .Add(x => x.OnSaved, EventCallback.Factory.Create<McpSettingsResponse>(this, saved => _saved.Add(saved))));
    }

    private static AngleSharp.Dom.IElement Switch(IRenderedComponent<AiAllDataSetting> cut) => cut.Find("[data-all-data-card] input[role='switch']");

    [Test]
    public void TheCard_SaysWhatIsHidden_AndWhoseAiSeesWhat()
    {
        var cut = Render();
        var card = cut.Find("[data-all-data-card]");

        Assert.Multiple(() =>
        {
            Assert.That(card.QuerySelector("[data-toggle-label]")!.TextContent.Trim(), Is.EqualTo("Povolit AI přístup ke všem údajům"));
            Assert.That(card.GetAttribute("data-all-data-allowed"), Is.EqualTo("false"));
            Assert.That(card.QuerySelector("[data-all-data-lead]")!.TextContent, Does.Contain("rodná čísla").And.Contain("zdravotní údaje").And.Contain("obsah souborů")
                .And.Contain("AI aplikace rodičů, ale jen u jejich vlastních přihlášek"));
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"), "off by default");
        });
    }

    [Test]
    public void TurningItOn_AsksOnce_WhoseTheResponsibilityIs_WithoutAPassword_AndSendsNothingYet()
    {
        var cut = Render();

        Switch(cut).Change(true);

        var dialog = cut.Find("[role='dialog']");
        Assert.Multiple(() =>
        {
            Assert.That(dialog.TextContent, Does.Contain(AiAllDataSetting.WarningText));
            Assert.That(AiAllDataSetting.WarningText, Does.Contain("odpovídáte vy jako pořadatel"));
            Assert.That(dialog.QuerySelectorAll("input"), Is.Empty, "no password and nothing to tick");
            Assert.That(cut.Find("[data-confirm]").TextContent.Trim(), Is.EqualTo("Povolit"));
            Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.False);
            Assert.That(_api.SettingsSaves, Is.Empty);
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"), "on only once the server has it");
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
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
            Assert.That(_saved, Is.Empty);
        });
    }

    [Test]
    public void Confirm_SendsTheConfirmation_AndNoOtherSwitch()
    {
        var cut = Render();
        Switch(cut).Change(true);

        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        var request = _api.SettingsSaves.Single();
        Assert.Multiple(() =>
        {
            Assert.That((request.AllowSensitiveData, request.ConfirmSensitiveDataRisk), Is.EqualTo(((bool?)true, true)));
            Assert.That((request.Enabled, request.AutoApplyProposals, request.Password), Is.EqualTo(((bool?)null, (bool?)null, (string?)null)), "the other switches stay as the server has them");
            Assert.That(_saved.Single().AllowSensitiveData, Is.True);
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "AI má přístup ke všem údajům." }));
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        });
    }

    [Test]
    public void TurningItOff_AsksNothing()
    {
        var cut = Render(on: true);

        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That((_api.SettingsSaves.Single().AllowSensitiveData, _api.SettingsSaves.Single().ConfirmSensitiveDataRisk), Is.EqualTo(((bool?)false, false)));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Citlivé údaje jsou před AI zase skryté." }));
            Assert.That(cut.FindAll("[data-confirm]"), Is.Empty);
        });
    }

    [Test]
    public void ARefusedSave_SaysWhy_AndTheSwitchStaysOff()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(403, "Tato akce není v ukázce dostupná.");
        var cut = Render();
        Switch(cut).Change(true);

        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-all-data-error]").TextContent, Does.Contain("Tato akce není v ukázce dostupná.")));
        Assert.Multiple(() =>
        {
            Assert.That(_saved, Is.Empty);
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"));
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        });
    }

    [Test]
    public void WhenTheServerDoesNotOfferIt_TheSwitchIsDisabled()
    {
        Assert.That(Switch(Render(disabled: true)).HasAttribute("disabled"), Is.True);
    }
}
