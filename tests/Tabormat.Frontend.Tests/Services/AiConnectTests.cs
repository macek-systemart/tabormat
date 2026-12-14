using NUnit.Framework;
using Tabormat.Frontend.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

// What the tab /ai-asistent tells the user to copy and click (D-108): the strings are tested exactly, because a wrong character means a connector that does not connect.
[TestFixture]
public class AiConnectTests
{
    [TestCase("https://api.tabormat.cz", "https://api.tabormat.cz/mcp")]
    [TestCase("https://api.tabormat.cz/", "https://api.tabormat.cz/mcp")]
    [TestCase("http://localhost:15269", "http://localhost:15269/mcp")]
    public void McpUrl_IsTheApiOriginWithMcp(string apiBaseUrl, string expected) => Assert.That(AiConnect.McpUrl(apiBaseUrl), Is.EqualTo(expected));

    [Test]
    public void ClaudeConnectorLink_OpensTheCustomConnectorDialogWithTheAddressEncoded()
    {
        var link = AiConnect.ClaudeConnectorLink("https://api.tabormat.cz/mcp", "Tabormat");

        Assert.That(link, Is.EqualTo("https://claude.ai/customize/connectors?modal=add-custom-connector&connectorName=Tabormat&connectorUrl=https%3A%2F%2Fapi.tabormat.cz%2Fmcp"));
    }

    // The name of an organization is any text: an & would start a parameter of its own, a space or an accent would break the address.
    [Test]
    public void ClaudeConnectorLink_EncodesTheNameOfTheConnector()
    {
        var link = AiConnect.ClaudeConnectorLink("https://api.example.cz/mcp", "Kluci & holky Žďár");

        Assert.That(link, Does.Contain("&connectorName=Kluci%20%26%20holky%20%C5%BD%C4%8F%C3%A1r&connectorUrl="));
    }

    [TestCase(null, null, "Tabormat")]
    [TestCase("Oddíl Vlčata Jihlava", null, "Oddíl Vlčata Jihlava")]
    [TestCase("Oddíl Vlčata Jihlava", "Vlčata", "Vlčata")]
    [TestCase("Oddíl Vlčata Jihlava", "  ", "Oddíl Vlčata Jihlava")]
    public void ConnectorName_IsTheShortNameTheNameOrTheSoftware(string? name, string? shortName, string expected) =>
        Assert.That(AiConnect.ConnectorName(TestDoubles.FakeInstanceApiClient.Instance(name, shortName)), Is.EqualTo(expected));

    [Test]
    public void ConnectorName_WithoutTheFactsOfTheInstance_IsTheSoftware() => Assert.That(AiConnect.ConnectorName(null), Is.EqualTo("Tabormat"));

    [Test]
    public void ClaudeConnectorLink_KeepsAPortAndAPathInsideTheParameter()
    {
        var link = AiConnect.ClaudeConnectorLink("http://localhost:15269/mcp?a=b&c=d", "Tabormat");

        Assert.That(link, Does.EndWith("&connectorUrl=http%3A%2F%2Flocalhost%3A15269%2Fmcp%3Fa%3Db%26c%3Dd"), "an & of the address must not start a parameter of its own");
    }

    [Test]
    public void ClaudeCodeCommand_AddsAnHttpServerNamedTabormat() =>
        Assert.That(AiConnect.ClaudeCodeCommand("https://api.tabormat.cz/mcp"), Is.EqualTo("claude mcp add --transport http tabormat https://api.tabormat.cz/mcp"));

    [TestCase(McpAccess.Read, "Jen čtení")]
    [TestCase(McpAccess.Write, "Čtení i zápis")]
    public void AccessLabel_IsTheWordOfTheConsent(McpAccess access, string expected) => Assert.That(AiConnect.AccessLabel(access), Is.EqualTo(expected));

    [Test]
    public void ParentPrompts_AreTheQuestionsOfAParent()
    {
        var prompts = AiConnect.SamplePrompts(UserRole.Parent, "Tabormat");

        Assert.That(prompts.Select(p => p.Title), Is.EqualTo(new[] { "Co mi chybí k přihlášce?", "Kdy a kam dítě přivézt?", "Mám vše zaplaceno?" }));
    }

    [Test]
    public void OrganizerPrompts_AreTheScenariosOfTheMailAnalysis()
    {
        var prompts = AiConnect.SamplePrompts(UserRole.Organizer, "Tabormat");

        Assert.That(prompts.Select(p => p.Title), Is.EqualTo(new[]
        {
            "Projdi novou poštu a navrhni přiřazení",
            "Kdo nemá posudek nebo zaplaceno 7 dní před akcí?",
            "Připrav koncept odpovědi rodiči",
            "Co čeká na moji odpověď?",
            "Připrav upomínky",
        }));
    }

    [Test]
    public void OrganizerPrompts_PrepareDraftsAndNeverAskForASend()
    {
        var texts = AiConnect.SamplePrompts(UserRole.Organizer, "Tabormat").ToDictionary(p => p.Key, p => p.Text);

        Assert.Multiple(() =>
        {
            Assert.That(texts["reply"], Does.Contain("neodesílej"));
            // UX review B-417: a reminder has no draft, its tool previews; the instruction asks for the preview and keeps the sending.
            Assert.That(texts["reminders"], Does.Contain("jen jako náhled").And.Contain("Odeslání nechám na sobě"));
        });
    }

    // The role Admin stays in the code without a user (no instance creates one): it has nothing to ask the AI.
    [Test]
    public void TheAdministrator_HasNoPrompts() => Assert.That(AiConnect.SamplePrompts(UserRole.Admin, "Tabormat"), Is.Empty);

    // The instruction names the application as the AI application knows its connector.
    [Test]
    public void TheMailPrompt_NamesTheApplicationByItsConnector() =>
        Assert.That(AiConnect.SamplePrompts(UserRole.Organizer, "Vlčata").Single(p => p.Key == "mail").Text, Does.StartWith("Projdi novou poštu v aplikaci Vlčata "));

    [TestCase(UserRole.Parent)]
    [TestCase(UserRole.Organizer)]
    public void EveryPrompt_HasAUniqueKey_AndATitleAndATextToCopy(UserRole role)
    {
        var prompts = AiConnect.SamplePrompts(role, "Tabormat");

        Assert.Multiple(() =>
        {
            Assert.That(prompts, Is.Not.Empty);
            Assert.That(prompts.Select(p => p.Key), Is.Unique);
            Assert.That(prompts.All(p => !string.IsNullOrWhiteSpace(p.Title) && p.Text.Length > 20), Is.True);
        });
    }

    [Test]
    public void AnUnknownRole_HasNoPrompts() => Assert.That(AiConnect.SamplePrompts((UserRole)99, "Tabormat"), Is.Empty);

    [Test]
    public void NeverSeen_NamesWhatTheConsentPromises()
    {
        var text = string.Join(" | ", AiConsent.NeverSeen);

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("rodná čísla"));
            Assert.That(text, Does.Contain("zdravotní údaje"));
            Assert.That(text, Does.Contain("pojišťovnu"));
            Assert.That(text, Does.Contain("obsah nahraných souborů"));
            Assert.That(text, Does.Contain("citlivá"));
            Assert.That(text, Does.Contain("hesla"));
        });
    }
}
