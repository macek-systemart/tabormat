using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Ai;

// How to add the server to an AI application (D-108): Claude (a link that opens its dialog), ChatGPT (with the doubt said plainly) and Claude Code (a command).
[TestFixture]
public class AiConnectGuideTests
{
    private const string McpUrl = "https://api.example.cz/mcp";

    private BunitContext _ctx = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<AiConnectGuide> Render() => _ctx.Render<AiConnectGuide>(p => p.Add(x => x.McpUrl, McpUrl));

    [Test]
    public void StartsOnClaude_WithTheLinkThatOpensTheConnectorDialog()
    {
        var cut = Render();

        var link = cut.Find("[data-add-to-claude]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-connect-panel]").GetAttribute("data-connect-panel"), Is.EqualTo("claude"));
            Assert.That(link.TextContent.Trim(), Does.EndWith("Přidat do Claude"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo("https://claude.ai/customize/connectors?modal=add-custom-connector&connectorName=Tabormat&connectorUrl=https%3A%2F%2Fapi.example.cz%2Fmcp"));
            Assert.That(link.GetAttribute("target"), Is.EqualTo("_blank"));
            Assert.That(link.GetAttribute("rel"), Is.EqualTo("noopener noreferrer"));
            Assert.That(cut.Find("[data-connect-panel]").TextContent, Does.Contain("Přidat vlastní konektor").And.Contain("schvalte"));
        });
    }

    // The connector bears the name the instance goes by (the short name of the organization, its name), the steps return the user to that application, and the
    // name is encoded into the link: an organization may have an & or a space in its name (phase 6).
    [Test]
    public void OnAnInstanceOfAnOrganization_TheConnectorAndTheStepsBearItsName_EncodedInTheLink()
    {
        var cut = _ctx.Render<AiConnectGuide>(p => p.Add(x => x.McpUrl, McpUrl)
            .AddCascadingValue(FakeInstanceApiClient.Instance("Kluci & holky z.s.", "Kluci & holky")));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-add-to-claude]").GetAttribute("href"), Is.EqualTo(
                "https://claude.ai/customize/connectors?modal=add-custom-connector&connectorName=Kluci%20%26%20holky&connectorUrl=https%3A%2F%2Fapi.example.cz%2Fmcp"));
            Assert.That(cut.Find("[data-connector-name]").TextContent, Is.EqualTo("Kluci & holky"));
            Assert.That(cut.Find("[data-connect-panel]").TextContent, Does.Contain("přesměruje zpět do aplikace Kluci & holky"));
        });

        cut.Find("[data-connect-app='chatgpt']").Click();
        Assert.That(cut.Find("[data-connect-panel]").TextContent, Does.Contain("přesměruje zpět do aplikace Kluci & holky"));
    }

    [Test]
    public void WithoutAShortName_TheConnectorBearsTheNameOfTheOrganization_WithoutABrandTheSoftware()
    {
        var named = _ctx.Render<AiConnectGuide>(p => p.Add(x => x.McpUrl, McpUrl)
            .AddCascadingValue(FakeInstanceApiClient.Instance("Oddíl Vlčata")));
        var neutral = Render();

        Assert.Multiple(() =>
        {
            Assert.That(named.Find("[data-connector-name]").TextContent, Is.EqualTo("Oddíl Vlčata"));
            Assert.That(neutral.Find("[data-connector-name]").TextContent, Is.EqualTo("Tabormat"));
            Assert.That(neutral.Find("[data-connect-panel]").TextContent, Does.Contain("přesměruje zpět do aplikace Tabormat"));
        });
    }

    [Test]
    public void ChatGpt_SaysWhoCanUseCustomConnectors_AndThatTheCzechAvailabilityIsUnverified()
    {
        var cut = Render();

        cut.Find("[data-connect-app='chatgpt']").Click();

        var caveat = cut.Find("[data-chatgpt-caveat]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-connect-panel]").GetAttribute("data-connect-panel"), Is.EqualTo("chatgpt"));
            Assert.That(caveat, Does.Contain("Business").And.Contain("Enterprise/Edu").And.Contain("režimu vývojáře"));
            Assert.That(caveat, Does.Contain("České republice").And.Contain("neověřili"));
            Assert.That(caveat, Does.Contain("adresáře konektorů"));
            Assert.That(cut.FindAll("[data-add-to-claude]"), Is.Empty);
        });
    }

    [Test]
    public void ClaudeCode_ShowsTheCommandWithTheAddress_AndCopiesIt()
    {
        var command = $"claude mcp add --transport http tabormat {McpUrl}";
        _ctx.JSInterop.SetupVoid("Tabormat.copyToClipboard", command).SetVoidResult();
        var cut = Render();

        cut.Find("[data-connect-app='claude-code']").Click();

        Assert.That(cut.Find("[data-claude-code-command] [data-copy-text]").TextContent.Trim(), Is.EqualTo(command));
        cut.Find("[data-claude-code-command] [data-copy-button]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(_ctx.JSInterop.Invocations.Single(i => i.Identifier == "Tabormat.copyToClipboard").Arguments[0], Is.EqualTo(command));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Příkaz zkopírován do schránky"));
            Assert.That(cut.Find("[data-connect-panel]").TextContent, Does.Contain("/mcp").And.Contain("právě sami spustili"));
        });
    }

    // UX review M4: a Claude Code that registers itself is not a verified vendor and its name has „Claude“ in it, so the consent page may warn about it with
    // Zamítnout as the main button (D-118); a newer one introduces itself by a metadata document at claude.ai and is verified (D-119). The guide says both beforehand,
    // conditionally, and says when „Přesto schválit“ is right.
    [Test]
    public void ClaudeCode_PreparesTheUserForTheWarningOfTheConsentPage()
    {
        var cut = Render();

        cut.Find("[data-connect-app='claude-code']").Click();

        Assert.That(cut.Find("[data-claude-code-warning-hint]").TextContent,
            Does.Contain("Novější Claude Code se představí dokumentem na adrese claude.ai").And.Contain("ověřenou aplikaci")
                .And.Contain("může ukázat varování").And.Contain("Zamítnout").And.Contain("Když jste příkaz právě sami spustili, zvolte Přesto schválit."));
    }

    // The steps point down to the address of the server, which the page shows under the guide.
    [TestCase("claude")]
    [TestCase("chatgpt")]
    public void TheStepsThatNeedTheAddress_PointBelow(string app)
    {
        var cut = Render();

        cut.Find($"[data-connect-app='{app}']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-connect-panel]").TextContent, Does.Contain("adresu serveru níže"));
            Assert.That(cut.Find("[data-connect-panel]").TextContent, Does.Not.Contain("výše"));
        });
    }

    [Test]
    public void ThreeApps_AreThreeTabs_AndTheUserCanGoBack()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[role=tab]").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Claude", "ChatGPT", "Claude Code" }));

        cut.Find("[data-connect-app='chatgpt']").Click();
        cut.Find("[data-connect-app='claude']").Click();

        Assert.That(cut.FindAll("[data-add-to-claude]"), Has.Count.EqualTo(1));
    }
}
