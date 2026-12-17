using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Ai;

/// <summary>
/// The page "AI asistent → Nástroje": the main switch, the automatic use of proposals and the tools by group with what they do and for whom. A switch saves at once with one
/// tool, a refused save leaves it where the server has it, the buttons switch the tools that write off and everything on, and a server that does not offer MCP disables the switches
/// and says why. A save makes the layout ask again what the instance offers.
/// </summary>
[TestFixture]
public class AiToolsTests
{
    private BunitContext _ctx = null!;
    private FakeMcpSettingsApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private FakeInstanceFeatures _features = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeMcpSettingsApiClient();
        _notifications = new FakeNotificationService();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<AiTools> Render()
    {
        var cut = _ctx.Render<AiTools>();
        cut.WaitForState(() => cut.FindAll("[data-ai-tools-loading]").Count == 0);
        return cut;
    }

    private static AngleSharp.Dom.IElement SwitchOf(IRenderedComponent<AiTools> cut, string tool) => cut.Find($"[data-tool='{tool}'] input[role='switch']");

    [Test]
    public void TheTools_AreListedByGroup_WithWhatTheyDo_AndForWhom()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h1").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Nástroje a nastavení" }));
            Assert.That(cut.FindAll("[data-tool-group]").Select(g => g.GetAttribute("data-tool-group")), Is.EqualTo(new[] { "Účet a obecné", "Akce", "Návrhy a koncepty", "Rodič" }));
            Assert.That(cut.Find("[data-tool='delete_camp'] [data-toggle-label]").TextContent, Is.EqualTo("Smazat akci"));
            Assert.That(cut.Find("[data-tool='delete_camp'] [data-tool-access]").TextContent.Trim(), Is.EqualTo("zapisuje"));
            Assert.That(cut.Find("[data-tool='list_organizer_camps'] [data-tool-access]").TextContent.Trim(), Is.EqualTo("čte"));
            Assert.That(cut.Find("[data-tool='propose_event_change'] [data-tool-access]").TextContent.Trim(), Is.EqualTo("navrhuje"));
            Assert.That(cut.FindAll("[data-tool='get_current_user'] [data-tool-role]").Select(r => r.TextContent.Trim()), Is.EqualTo(new[] { "pořadatel", "rodič" }));
            Assert.That(cut.FindAll("[data-tool='cancel_application'] [data-tool-role]").Select(r => r.TextContent.Trim()), Is.EqualTo(new[] { "rodič" }));
            Assert.That(SwitchOf(cut, "delete_camp").GetAttribute("aria-checked"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void ASwitch_SavesThatOneTool_AtOnce()
    {
        var cut = Render();

        SwitchOf(cut, "delete_camp").Change(false);

        cut.WaitForAssertion(() => Assert.That(SwitchOf(cut, "delete_camp").GetAttribute("aria-checked"), Is.EqualTo("false")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.ToolSaves.Single().Tools.Select(t => (t.Name, t.Enabled)), Is.EqualTo(new[] { ("delete_camp", false) }));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Nástroj „Smazat akci“ je vypnutý." }));
            Assert.That(_features.Invalidations, Is.EqualTo(1));
        });
    }

    [Test]
    public void ARefusedSwitch_SaysWhy_AndStaysWhereTheServerHasIt()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(400, "Neznámý nástroj: delete_camp.");
        var cut = Render();

        SwitchOf(cut, "delete_camp").Change(false);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-tools-error]").TextContent, Does.Contain("Neznámý nástroj")));
        Assert.That(SwitchOf(cut, "delete_camp").GetAttribute("aria-checked"), Is.EqualTo("true"));
    }

    [Test]
    public void TurningOffEverythingThatWrites_SendsTheToolsThatWrite_AndThenEverythingOnAgain()
    {
        var cut = Render();

        cut.Find("[data-tools-disable-writes]").Click();
        cut.WaitForAssertion(() => Assert.That(_api.ToolSaves, Has.Count.EqualTo(1)));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-tools-enable-all]").HasAttribute("disabled"), Is.False));
        cut.Find("[data-tools-enable-all]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.ToolSaves, Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.ToolSaves[0].Tools.Select(t => (t.Name, t.Enabled)), Is.EquivalentTo(new[] { ("delete_camp", false), ("cancel_application", false) }));
            Assert.That(_api.ToolSaves[1].Tools.Select(t => (t.Name, t.Enabled)), Is.EquivalentTo(new[] { ("delete_camp", true), ("cancel_application", true) }));
            Assert.That(cut.Find("[data-tools-disable-writes]").HasAttribute("disabled"), Is.False);
            Assert.That(cut.Find("[data-tools-enable-all]").HasAttribute("disabled"), Is.True, "everything is on");
        });
    }

    [Test]
    public void TheMainSwitch_TurnsTheAiAssistantOff_KeepingTheAutomaticUse()
    {
        _api.Settings.AutoApplyProposals = true;
        var cut = Render();

        cut.Find("[data-mcp-master] input[role='switch']").Change(false);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-mcp-master]").GetAttribute("data-mcp-enabled"), Is.EqualTo("false")));
        var request = _api.SettingsSaves.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Enabled, Is.False);
            Assert.That(request.AutoApplyProposals, Is.Null, "the other switch stays as the server has it, not as this page last saw it");
            Assert.That(cut.Find("[data-auto-apply-card] input[role='switch']").GetAttribute("aria-checked"), Is.EqualTo("true"));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "AI asistent je vypnutý." }));
            Assert.That(_features.Invalidations, Is.EqualTo(1), "the layout asks again whether the AI assistant is offered");
        });
    }

    // The tool for the content of files works only with the access to every value: its row says so until the access is on.
    [Test]
    public void TheAccessToAllData_IsBetweenTheAutomaticUseAndTheTools_AndAToolThatNeedsItSaysSo()
    {
        var fileTool = FakeMcpSettingsApiClient.Tool("get_file_content", "Obsah souboru", "Přihlášky", McpToolAccess.Read);
        fileTool.NeedsAllData = true;
        _api.Settings.Tools.Add(fileTool);
        var cut = Render();
        var before = cut.FindAll("[data-tool-needs-all-data]").Select(note => note.TextContent.Trim()).ToList();

        cut.Find("[data-all-data-card] input[role='switch']").Change(true);
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-all-data-card]").GetAttribute("data-all-data-allowed"), Is.EqualTo("true")));
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(new[] { "Funguje, až povolíte AI přístup ke všem údajům." }), "one tool needs it");
            Assert.That(cut.FindAll("[data-tool-needs-all-data]"), Is.Empty, "it works now");
            Assert.That(cut.FindAll("[data-auto-apply-card], [data-all-data-card], [data-tool-settings]").Select(card => card.HasAttribute("data-all-data-card")), Is.EqualTo(new[] { false, true, false }));
            Assert.That(_features.Invalidations, Is.EqualTo(1), "the page of the AI assistant asks again what the AI sees");
        });
    }

    // The main switch names the setting, not a state: switched off, its label must not say the assistant is on (UX review).
    [Test]
    public void TheMainSwitch_NamesTheSetting_NotItsState()
    {
        _api.Settings.Enabled = false;
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mcp-master] [data-toggle-label]").TextContent.Trim(), Is.EqualTo("Povolit AI asistenta"));
            Assert.That(cut.Find("[data-mcp-master] input[role='switch']").GetAttribute("aria-checked"), Is.EqualTo("false"));
        });
    }

    [TestCase(McpNotConfiguredReasons.Environment, "Mcp__Enabled")]
    [TestCase(McpNotConfiguredReasons.Demo, "V ukázce")]
    public void AServerThatDoesNotOfferIt_DisablesTheSwitches_AndSaysWhy(string reason, string text)
    {
        _api.Settings.Configured = false;
        _api.Settings.NotConfiguredReason = reason;
        _api.Settings.Available = false;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mcp-not-configured]").TextContent, Does.Contain(text));
            Assert.That(cut.FindAll("input[role='switch']").Select(s => s.HasAttribute("disabled")), Has.All.True);
            Assert.That(cut.Find("[data-tools-disable-writes]").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void AFailedLoad_OffersToTryAgain()
    {
        _api.GetException = new ApiException("Internal Server Error", 500, string.Empty, new Dictionary<string, IEnumerable<string>>(), null);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-tool-settings]"), Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Nastavení AI asistenta se nepodařilo načíst."));
        });
    }
}
