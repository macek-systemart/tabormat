using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Ai;

// The list of connected AI applications and Odpojit (D-108): disconnecting revokes the connection with all its tokens, so it is confirmed first.
[TestFixture]
public class AiConnectedAppsTests
{
    private BunitContext _ctx = null!;
    private FakeGrantsApiClient _api = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose; // the dialog focuses and traps focus through JS
        _api = new FakeGrantsApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<AiConnectedApps> Render() => _ctx.Render<AiConnectedApps>();

    [Test]
    public void WhileLoading_ShowsAPlaceholderAndNeitherListNorEmptyState()
    {
        _api.ListGate = new TaskCompletionSource();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=status][aria-busy=true]"), Is.Not.Empty);
            Assert.That(cut.FindAll("[data-grant]"), Is.Empty);
            Assert.That(cut.FindAll("[data-connected-apps-empty]"), Is.Empty);
        });

        _api.ListGate.SetResult();
        cut.WaitForState(() => cut.FindAll("[role=status][aria-busy=true]").Count == 0);
        Assert.That(cut.FindAll("[data-connected-apps-empty]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void WithoutAnyGrant_SaysSo_AndNothingElse()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Připojené aplikace"));
            Assert.That(cut.Find("[data-connected-apps-empty]").TextContent, Does.Contain("Zatím není připojená žádná aplikace").And.Contain("podle návodu výše"));
            Assert.That(cut.FindAll("[data-grant]"), Is.Empty);
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        });
    }

    // With the AI assistant off (the demo, or an instance that turned it off) the page shows no guide, so the empty list does not point at one.
    [Test]
    public void WithoutAnyGrant_AndWithoutTheGuide_DoesNotPointAtAGuide()
    {
        var cut = _ctx.Render<AiConnectedApps>(p => p.Add(c => c.GuideShown, false));

        var empty = cut.Find("[data-connected-apps-empty]");
        Assert.Multiple(() =>
        {
            Assert.That(empty.TextContent, Does.Contain("Zatím není připojená žádná aplikace"));
            Assert.That(empty.TextContent, Does.Not.Contain("návodu"));
        });
    }

    [Test]
    public void ListsEachGrant_WithItsAccess_AndWhenItWasConnectedInPragueTime()
    {
        var read = _api.AddGrant("Claude Code", McpAccess.Read, new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc));
        _api.AddGrant("Claude", McpAccess.Write, new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc));

        var cut = Render();

        var rows = cut.FindAll("[data-grant]");
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].GetAttribute("data-grant-id"), Is.EqualTo(read.Id.ToString()));
            Assert.That(rows[0].QuerySelector("[data-grant-name]")!.TextContent, Is.EqualTo("Claude Code"));
            Assert.That(rows[0].QuerySelector("[data-grant-access]")!.TextContent.Trim(), Is.EqualTo("Jen čtení"));
            Assert.That(rows[0].QuerySelector("[data-grant-created]")!.TextContent, Is.EqualTo("Připojeno 01.12.2026 10:30"), "winter time: UTC + 1");
            Assert.That(rows[1].QuerySelector("[data-grant-access]")!.TextContent.Trim(), Is.EqualTo("Čtení i zápis"));
            Assert.That(rows[1].QuerySelector("[data-grant-created]")!.TextContent, Is.EqualTo("Připojeno 01.07.2026 12:00"), "summer time: UTC + 2");
        });
    }

    [Test]
    public void LastUse_IsShown_OrTheAppIsSaidToBeUnused()
    {
        _api.AddGrant("Použitá", lastUsedAt: new DateTime(2026, 12, 3, 14, 5, 0, DateTimeKind.Utc));
        _api.AddGrant("Nová");

        var cut = Render();

        var rows = cut.FindAll("[data-grant]");
        Assert.Multiple(() =>
        {
            Assert.That(rows[0].QuerySelector("[data-grant-last-used]")!.TextContent, Is.EqualTo("naposledy použito 03.12.2026 15:05"));
            Assert.That(rows[1].QuerySelector("[data-grant-last-used]")!.TextContent, Is.EqualTo("zatím nepoužito"));
        });
    }

    // D-119: the list says what the consent page said before the user approved: whether Tábormat knows the application, where it came from, where the code went.
    [Test]
    public void AVerifiedApp_IsMarkedAsSuch_WithTheHostItIsKnownFrom()
    {
        _api.AddGrant("Claude", McpAccess.Write, verified: true, clientIdHost: "claude.ai", returnHosts: ["claude.ai"]);

        var row = Render().Find("[data-grant]");

        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-grant-verified]")!.TextContent.Trim(), Is.EqualTo("Ověřená aplikace"));
            Assert.That(row.QuerySelector("[data-grant-unverified]"), Is.Null);
            Assert.That(row.QuerySelector("[data-grant-origin]")!.TextContent, Is.EqualTo("Ověřená aplikace z adresy claude.ai."));
            Assert.That(row.QuerySelector("[data-grant-return]")!.TextContent, Is.EqualTo("Po souhlasu se vrací na: claude.ai"));
        });
    }

    [Test]
    public void AnAppThatRegisteredItself_IsMarkedUnverified_AndSaysItCameBackToThisComputer()
    {
        _api.AddGrant("Claude");

        var row = Render().Find("[data-grant]");

        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-grant-unverified]")!.TextContent.Trim(), Is.EqualTo("Neověřená aplikace"));
            Assert.That(row.QuerySelector("[data-grant-verified]"), Is.Null);
            Assert.That(row.QuerySelector("[data-grant-origin]")!.TextContent, Does.Contain("zaregistrovala sama"));
            Assert.That(row.QuerySelector("[data-grant-return]")!.TextContent, Is.EqualTo("Po souhlasu se vrací na: tento počítač"));
        });
    }

    [Test]
    public void AnUnverifiedMetadataDocument_NamesItsHost_AndIsStillUnverified()
    {
        _api.AddGrant("Claude", clientIdHost: "claude.ai.evil.example", returnHosts: ["evil.example"]);

        var row = Render().Find("[data-grant]");

        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-grant-unverified]"), Is.Not.Null);
            Assert.That(row.QuerySelector("[data-grant-origin]")!.TextContent, Does.Contain("claude.ai.evil.example").And.Contain("nebyla ověřena"));
            Assert.That(row.QuerySelector("[data-grant-return]")!.TextContent, Does.Contain("evil.example"));
        });
    }

    [Test]
    public void TheEndOfTheConnection_IsShownAsAPragueDate()
    {
        _api.AddGrant("Claude", validUntil: new DateTime(2027, 5, 31, 23, 30, 0, DateTimeKind.Utc));

        var cut = Render();

        Assert.That(cut.Find("[data-grant-valid-until]").TextContent, Is.EqualTo("Platí do 01.06.2027"), "summer time: UTC + 2 puts 23:30 UTC into the next day");
    }

    [Test]
    public void TheHostsOfAnApp_AreText_NotMarkup()
    {
        _api.AddGrant("Claude", clientIdHost: "<img src=x onerror=alert(1)>", returnHosts: ["<b>x</b>"]);

        var cut = Render();

        Assert.That(cut.FindAll("[data-grant] img, [data-grant] b"), Is.Empty);
    }

    [Test]
    public void TheNameOfAnApp_IsText_NotMarkup()
    {
        _api.AddGrant("<b>Claude</b><img src=x onerror=alert(1)>");

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-grant-name]").TextContent, Is.EqualTo("<b>Claude</b><img src=x onerror=alert(1)>"));
            Assert.That(cut.FindAll("[data-grant] img, [data-grant] b"), Is.Empty);
        });
    }

    // A name of 100 letters without a space is a single word in a wrapping flex row: without min-w-0 the word keeps its full width and runs under the button.
    [Test]
    public void ALongNameWithoutSpaces_CanShrinkAndBreak_InsteadOfRunningUnderTheButton()
    {
        _api.AddGrant(new string('Á', 100));

        var cut = Render();

        Assert.That(cut.Find("[data-grant-name]").ClassList, Does.Contain("min-w-0").And.Contain("break-words"));
    }

    [Test]
    public void EveryDisconnectButton_NamesItsApp()
    {
        _api.AddGrant("Claude");
        _api.AddGrant("ChatGPT");

        var cut = Render();

        Assert.That(cut.FindAll("[data-disconnect]").Select(b => b.GetAttribute("aria-label")), Is.EqualTo(new[] { "Odpojit aplikaci Claude", "Odpojit aplikaci ChatGPT" }));
    }

    [Test]
    public void Odpojit_AsksFirst_AndDisconnectsNothingYet()
    {
        _api.AddGrant("Claude");
        var cut = Render();

        cut.Find("[data-disconnect]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=dialog] h2").TextContent, Is.EqualTo("Odpojit aplikaci?"));
            Assert.That(cut.Find("[role=dialog] [data-modal-body]").TextContent, Does.Contain("Aplikace Claude ztratí přístup k vašemu účtu"));
            Assert.That(_api.Disconnected, Is.Empty);
            Assert.That(cut.FindAll("[data-grant]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void ConfirmingTheDialog_DisconnectsThatGrant_RemovesItAndSaysSo()
    {
        var keep = _api.AddGrant("ChatGPT");
        var gone = _api.AddGrant("Claude");
        var cut = Render();

        cut.Find($"[data-grant-id='{gone.Id}'] [data-disconnect]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-grant]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Disconnected, Is.EqualTo(new[] { gone.Id }));
            Assert.That(cut.Find("[data-grant]").GetAttribute("data-grant-id"), Is.EqualTo(keep.Id.ToString()));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Aplikace Claude byla odpojena."));
            Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
        });
    }

    [Test]
    public void DisconnectingTheLastGrant_ShowsTheEmptyState()
    {
        _api.AddGrant("Claude");
        var cut = Render();

        cut.Find("[data-disconnect]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-connected-apps-empty]"), Has.Count.EqualTo(1)));
    }

    [Test]
    public void CancellingTheDialog_KeepsTheGrant_AndCallsNothing()
    {
        _api.AddGrant("Claude");
        var cut = Render();

        cut.Find("[data-disconnect]").Click();
        cut.Find("[role=dialog] [data-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
            Assert.That(cut.FindAll("[data-grant]"), Has.Count.EqualTo(1));
            Assert.That(_api.Disconnected, Is.Empty);
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
        });
    }

    [Test]
    public void AfterCancelling_AnotherGrantCanBeDisconnected_WithoutTheCancelledOneLeakingIn()
    {
        var first = _api.AddGrant("Claude");
        var second = _api.AddGrant("ChatGPT");
        var cut = Render();
        cut.Find($"[data-grant-id='{first.Id}'] [data-disconnect]").Click();
        cut.Find("[role=dialog] [data-cancel]").Click();

        cut.Find($"[data-grant-id='{second.Id}'] [data-disconnect]").Click();
        Assert.That(cut.Find("[role=dialog] [data-modal-body]").TextContent, Does.Contain("Aplikace ChatGPT").And.Not.Contain("Claude"));
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.Disconnected, Is.EqualTo(new[] { second.Id })));
    }

    [Test]
    public void AGrantThatIsAlreadyGone_IsRemovedFromTheList_AndTheUserToldItWas()
    {
        var grant = _api.AddGrant("Claude");
        _api.DisconnectException = new ApiException("Not found", 404, string.Empty, null!, null!);
        var cut = Render();

        cut.Find("[data-disconnect]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-grant]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Disconnected, Is.EqualTo(new[] { grant.Id }));
            Assert.That(_notifications.LastInfoMessage, Is.EqualTo("Aplikace Claude už odpojená byla."));
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
            Assert.That(_notifications.LastErrorMessage, Is.Null);
        });
    }

    [Test]
    public void AFailedDisconnect_KeepsTheGrant_AndSaysTheAppIsStillConnected()
    {
        _api.AddGrant("Claude");
        _api.DisconnectException = new ApiException("Server error", 500, string.Empty, null!, null!);
        var cut = Render();

        cut.Find("[data-disconnect]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_notifications.LastErrorMessage, Is.EqualTo("Aplikaci se nepodařilo odpojit. Zkuste to prosím znovu.")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-grant]"), Has.Count.EqualTo(1));
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
            Assert.That(cut.Find("[data-disconnect]").HasAttribute("disabled"), Is.False, "the button is usable again for a retry");
        });
    }

    // UX review M4: the dialog gives the focus back to Odpojit, which is off while the app is disconnected, and the browser drops it to the page. When the row
    // is gone the focus goes to the heading of the list (a stable place to go on from), when the disconnection failed back to Odpojit.
    private int FocusCalls(string refId) => _ctx.JSInterop.Invocations
        .Count(i => i.Identifier == "Blazor._internal.domWrapper.focus" && i.Arguments[0] is Microsoft.AspNetCore.Components.ElementReference r && r.Id == refId);

    private static string HeadingRefId(IRenderedComponent<AiConnectedApps> cut) =>
        cut.Find("[data-connected-apps] h2").GetAttribute("blazor:elementReference")!;

    [Test]
    public void AfterDisconnecting_TheFocusGoesToTheHeadingOfTheList()
    {
        var keep = _api.AddGrant("ChatGPT");
        var gone = _api.AddGrant("Claude");
        var cut = Render();
        var heading = HeadingRefId(cut);
        Assert.Multiple(() =>
        {
            Assert.That(heading, Is.Not.Null.And.Not.Empty);
            Assert.That(cut.Find("[data-connected-apps] h2").GetAttribute("tabindex"), Is.EqualTo("-1"), "focusable by the page, not in the Tab order");
        });

        cut.Find($"[data-grant-id='{gone.Id}'] [data-disconnect]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(FocusCalls(heading), Is.EqualTo(1)));
        Assert.That(FocusCalls(cut.Find($"[data-grant-id='{keep.Id}'] [data-disconnect]").GetAttribute("blazor:elementReference")!), Is.Zero);
    }

    [Test]
    public void WhenTheAppWasAlreadyGone_TheFocusGoesToTheHeadingToo()
    {
        _api.AddGrant("Claude");
        _api.DisconnectException = new ApiException("Not found", 404, string.Empty, null!, null!);
        var cut = Render();
        var heading = HeadingRefId(cut);

        cut.Find("[data-disconnect]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(FocusCalls(heading), Is.EqualTo(1)));
    }

    [Test]
    public void AFailedDisconnect_GivesTheFocusBackToOdpojit()
    {
        _api.AddGrant("Claude");
        _api.DisconnectException = new ApiException("Server error", 500, string.Empty, null!, null!);
        var cut = Render();
        var button = cut.Find("[data-disconnect]").GetAttribute("blazor:elementReference")!;

        cut.Find("[data-disconnect]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(FocusCalls(button), Is.EqualTo(1)));
        Assert.That(FocusCalls(HeadingRefId(cut)), Is.Zero);
    }

    [Test]
    public void AFailedLoad_ShowsTheErrorWithRetry_AndRetryLoadsTheList()
    {
        _api.AddGrant("Claude");
        _api.ListException = new ApiException("Server error", 500, string.Empty, null!, null!);
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Nepodařilo se načíst připojené aplikace"));
            Assert.That(cut.FindAll("[data-grant]"), Is.Empty);
            Assert.That(cut.FindAll("[data-connected-apps-empty]"), Is.Empty, "a failure is not an empty list");
        });

        _api.ListException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-grant]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        Assert.That(_api.ListCalls, Is.EqualTo(2));
    }

    [Test]
    public void AConnectionFailure_IsSaidToBeOne()
    {
        _api.ListException = new HttpRequestException("offline");

        var cut = Render();

        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain(ApiServerError.ConnectionFailed));
    }
}
