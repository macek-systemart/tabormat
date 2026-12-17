using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Pages.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Ai;

// The tab /ai-asistent (D-108, D-119, D-120): the address of the server, how to connect, the connected applications, the latest actions of the AI, instructions to start with, what AI never sees.
[TestFixture]
public class AiAssistantTests
{
    private const string Api = "https://api.example.cz";

    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeGrantsApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private FakeState<AuthState> _auth = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeGrantsApiClient();
        _notifications = new FakeNotificationService();
        _auth = new FakeState<AuthState>(new AuthState { Role = nameof(UserRole.Organizer) });
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton(new ApiUrlProvider(Api));
        _ctx.Services.AddSingleton<IState<AuthState>>(_auth);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<AiAssistant> Render() => _ctx.Render<AiAssistant>();

    private static string[] Keys(IRenderedComponent<AiAssistant> cut) =>
        cut.FindAll("[data-sample-prompt]").Select(p => p.GetAttribute("data-sample-prompt")!).ToArray();

    [Test]
    public void HasOneHeading_AndTheSectionsInOrder()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h1").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "AI asistent" }));
            Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Is.EqualTo(new[]
            {
                "Jak připojit", "Připojené aplikace", "Poslední akce AI", "Ukázkové pokyny", "Co AI nikdy neuvidí",
            }));
        });
    }

    // D-123: a proposal that waits is the one thing on the page that needs a decision, so its section comes first; with none the page is what it was.
    [Test]
    public void AWaitingProposal_HasASectionAboveTheGuide()
    {
        _api.Proposals.Add(FakeProposalsApiClient.Proposal());

        var cut = Render();
        cut.WaitForElement("[data-proposals]");

        Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Is.EqualTo(new[]
        {
            "Návrhy od AI asistenta", "Jak připojit", "Připojené aplikace", "Poslední akce AI", "Ukázkové pokyny", "Co AI nikdy neuvidí",
        }));
    }

    // UX review M4: the guide comes first; the address of the server closes it, for the steps that ask for it („adresu serveru níže“).
    [Test]
    public void TheServerAddress_ClosesTheGuide_UnderItsOwnSubheading()
    {
        var cut = Render();

        var guide = cut.Find("[data-connect-guide]");
        var address = guide.QuerySelector("[data-mcp-address]");
        Assert.Multiple(() =>
        {
            Assert.That(address, Is.Not.Null, "the address is part of the guide");
            Assert.That(address!.QuerySelector("h3")!.TextContent.Trim(), Is.EqualTo("Adresa serveru"));
            Assert.That(guide.LastElementChild, Is.SameAs(address), "the address comes after the steps that point down to it");
        });
    }

    [Test]
    public void TheServerAddress_IsTheApiWithMcp_AndCopyableAsIs()
    {
        _ctx.JSInterop.SetupVoid("Tabormat.copyToClipboard", $"{Api}/mcp").SetVoidResult();
        var cut = Render();

        Assert.That(cut.Find("[data-mcp-address] [data-mcp-url] [data-copy-text]").TextContent.Trim(), Is.EqualTo($"{Api}/mcp"));
        cut.Find("[data-mcp-address] [data-copy-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_ctx.JSInterop.Invocations.Single(i => i.Identifier == "Tabormat.copyToClipboard").Arguments[0], Is.EqualTo($"{Api}/mcp"));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Adresa zkopírována do schránky"));
        });
    }

    [Test]
    public void TheGuide_UsesTheSameAddress()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-connect-guide] [data-add-to-claude]").GetAttribute("href"), Does.EndWith("&connectorUrl=https%3A%2F%2Fapi.example.cz%2Fmcp"));
    }

    [Test]
    public void ConnectedApps_AreListedOnThePage()
    {
        _api.AddGrant("Claude Code");

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-connected-apps] [data-grant-name]").TextContent, Is.EqualTo("Claude Code"));
            Assert.That(_api.ListCalls, Is.EqualTo(1));
        });
    }

    [TestCase(UserRole.Parent, new[] { "missing", "arrival", "payments" })]
    [TestCase(UserRole.Organizer, new[] { "mail", "deadlines", "reply", "waiting", "reminders" })]
    public void SamplePrompts_AreThoseOfTheRole(UserRole role, string[] keys)
    {
        _auth.SetStateWithoutNotify(new AuthState { Role = role.ToString() });

        var cut = Render();

        Assert.That(Keys(cut), Is.EqualTo(keys));
    }

    [Test]
    public void ARestoredSession_ThatFillsTheRoleLater_ShowsThePromptsThen()
    {
        _auth.SetStateWithoutNotify(new AuthState());
        var cut = Render();
        Assert.That(cut.FindAll("[data-sample-prompts]"), Is.Empty, "no role, no instructions, not even a heading");

        _auth.SetState(new AuthState { Role = nameof(UserRole.Parent) });

        cut.WaitForAssertion(() => Assert.That(Keys(cut), Is.EqualTo(new[] { "missing", "arrival", "payments" })));
    }

    [Test]
    public void WhatTheAiNeverSees_IsListed_WithoutAPlatform()
    {
        var cut = Render();

        var section = cut.Find("[data-never-seen]");
        Assert.Multiple(() =>
        {
            Assert.That(section.QuerySelectorAll("li").Select(li => li.TextContent), Is.EqualTo(AiConsent.NeverSeen));
            Assert.That(section.TextContent, Does.Contain("zpracovává její poskytovatel"));
            // One instance, one organization: no platform of its own handles the data, so the page names none.
            Assert.That(section.TextContent, Does.Not.Contain("platforma"));
        });
    }

    // "Povolit AI přístup ke všem údajům": the page stops promising what is hidden and says what the AI reads, to the parent too.
    [TestCase(UserRole.Organizer)]
    [TestCase(UserRole.Parent)]
    public void WithTheAccessToAllData_ThePageSaysWhatTheAiSees_InsteadOfWhatItNeverSees(UserRole role)
    {
        _features.AiReadsAllData = true;
        _auth.SetState(new AuthState { Role = role.ToString() });

        var cut = Render();

        var section = cut.Find("[data-never-seen]");
        Assert.Multiple(() =>
        {
            Assert.That(section.GetAttribute("data-ai-data-scope"), Is.EqualTo("all"));
            Assert.That(section.QuerySelector("h2")!.TextContent, Is.EqualTo("Co AI uvidí"));
            Assert.That(section.QuerySelectorAll("li").Select(li => li.TextContent), Is.EqualTo(AiConsent.SeenWithAllData));
            Assert.That(section.TextContent, Does.Contain(AiConsent.AllDataText).And.Contain(AiConsent.NeverSeenWithAllDataText).And.Contain("zpracovává její poskytovatel"));
            Assert.That(cut.Markup, Does.Not.Contain("Co AI nikdy neuvidí"));
        });
    }

    [Test]
    public void TheLastActionsOfTheAi_SitBetweenTheConnectedApplicationsAndTheSamplePrompts_AndAskForTheTwentyLatest()
    {
        _api.AddAuditEntry("update_camp_custom_field", "Upravit vlastní pole");

        var cut = Render();

        var order = cut.FindAll("[data-ai-assistant-page] section").Select(s => s.GetAttribute("data-connected-apps") is not null ? "apps"
            : s.GetAttribute("data-recent-actions") is not null ? "actions"
            : s.GetAttribute("data-sample-prompts") is not null ? "prompts" : null).Where(name => name is not null).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(order, Is.EqualTo(new[] { "apps", "actions", "prompts" }));
            Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(1));
            Assert.That((_api.AuditPage, _api.AuditPageSize), Is.EqualTo((1, 20)), "B-359: the twenty latest, no paging");
        });
    }

    // The owner of the instance sets the AI assistant on a page of its own.
    [TestCase(UserRole.Organizer, true)]
    [TestCase(UserRole.Parent, false)]
    public void TheLinkToTheSettings_IsForTheOrganizer(UserRole role, bool shown)
    {
        _auth.SetState(new AuthState { Role = role.ToString() });

        var cut = Render();

        Assert.That(cut.FindAll("[data-ai-tools-link]").Select(a => a.GetAttribute("href")), shown ? Is.EqualTo(new[] { "/ai-asistent/nastroje" }) : Is.Empty);
    }

    // With the AI assistant off a guide to a connection that would get nothing is replaced by a notice; the connections, the proposals and the audit stay.
    [TestCase(UserRole.Organizer, true)]
    [TestCase(UserRole.Parent, false)]
    public void TurnedOff_TheNoticeReplacesTheGuide_AndTheConnectionsStay(UserRole role, bool linksToTheSettings)
    {
        _features.McpAvailable = false;
        _auth.SetState(new AuthState { Role = role.ToString() });

        var cut = Render();

        cut.WaitForElement("[data-mcp-off]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-connect-guide]"), Is.Empty);
            Assert.That(cut.FindAll("[data-connected-apps]"), Has.Count.EqualTo(1), "disconnecting is always possible");
            Assert.That(cut.Find("[data-mcp-off]").TextContent, Does.Contain("AI asistent je vypnutý").And.Contain("Připojení zůstávají"));
            Assert.That(cut.Find("[data-mcp-off]").QuerySelectorAll("a[href='/ai-asistent/nastroje']"), linksToTheSettings ? Has.Length.EqualTo(1) : Is.Empty);
        });
    }

    // UX review of the demo: the public demo keeps the AI assistant off for good, so the notice says so and sends nobody to a switch that cannot
    // turn it on (the page of the settings shows it off with the same reason).
    [TestCase(UserRole.Organizer)]
    [TestCase(UserRole.Parent)]
    public void OnTheDemo_TheNoticeSaysTheDemoKeepsItOff_AndOffersNoWayToTurnItOn(UserRole role)
    {
        _features.McpAvailable = false;
        _features.Demo = new DemoInfoResponse { Accounts = [] };
        _auth.SetState(new AuthState { Role = role.ToString() });

        var cut = Render();

        var notice = cut.WaitForElement("[data-mcp-off]");
        Assert.Multiple(() =>
        {
            Assert.That(notice.TextContent, Does.Contain(AiTools.NotConfiguredText(McpNotConfiguredReasons.Demo)));
            Assert.That(notice.TextContent, Does.Not.Contain("po zapnutí").And.Not.Contain("Zapnout"));
            Assert.That(notice.QuerySelectorAll("a"), Is.Empty);
            Assert.That(cut.FindAll("[data-connect-guide]"), Is.Empty);
            Assert.That(cut.FindComponent<AiConnectedApps>().Instance.GuideShown, Is.False, "the list of connected apps does not point at the guide the page hides");
        });
    }

    [Test]
    public async Task Dispose_StopsListeningToTheSignInState()
    {
        Render();
        Assert.That(_auth.SubscriberCount, Is.EqualTo(1));

        await _ctx.DisposeComponentsAsync();

        Assert.That(_auth.SubscriberCount, Is.EqualTo(0));
    }
}
