using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Ai;

// "Poslední akce AI" on the tab of the AI assistant (D-108, D-120, B-359): the latest calls of the tools that write, the application, the tool in the user's words, when, and how
// it ended; the twenty latest, no paging, nothing of the arguments of a call.
[TestFixture]
public class AiRecentActionsTests
{
    private BunitContext _ctx = null!;
    private FakeGrantsApiClient _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeGrantsApiClient();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<AiRecentActions> Render() => _ctx.Render<AiRecentActions>();

    [Test]
    public void WhileLoading_ShowsAPlaceholderAndNeitherListNorEmptyState()
    {
        _api.AuditGate = new TaskCompletionSource();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=status][aria-busy=true]"), Is.Not.Empty);
            Assert.That(cut.FindAll("[data-action]"), Is.Empty);
            Assert.That(cut.FindAll("[data-recent-actions-empty]"), Is.Empty);
        });

        _api.AuditGate.SetResult();
        cut.WaitForState(() => cut.FindAll("[role=status][aria-busy=true]").Count == 0);
        Assert.That(cut.FindAll("[data-recent-actions-empty]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void WithoutAnyAction_SaysSo_AndNothingElse()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Poslední akce AI"));
            Assert.That(cut.Find("[data-recent-actions-empty]").TextContent, Does.Contain("AI zatím nic nezměnila").And.Contain("oprávněním ke čtení i zápisu"));
            Assert.That(cut.FindAll("[data-action]"), Is.Empty);
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        });
    }

    [Test]
    public void TheSectionIsNamedByItsHeading()
    {
        var cut = Render();

        var section = cut.Find("[data-recent-actions]");
        Assert.That(cut.Find($"#{section.GetAttribute("aria-labelledby")}").TextContent, Is.EqualTo("Poslední akce AI"));
    }

    [Test]
    public void AsksForTheTwentyLatest_OnTheFirstPage()
    {
        Render();

        Assert.That((_api.AuditCalls, _api.AuditPage, _api.AuditPageSize), Is.EqualTo((1, 1, AiConnect.RecentActionsCount)));
        Assert.That(AiConnect.RecentActionsCount, Is.EqualTo(20), "B-359");
    }

    [Test]
    public void ListsEachAction_WithTheToolInTheWordsOfTheUser_TheApplicationAndThePragueTime_InTheOrderTheServerGives()
    {
        _api.AddAuditEntry("send_invoices", "Odeslat faktury", clientName: "Claude Code", createdAt: new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc));
        _api.AddAuditEntry("update_camp_custom_field", "Upravit vlastní pole", clientName: "Claude", createdAt: new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc));

        var cut = Render();

        var rows = cut.FindAll("[data-action]");
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].GetAttribute("data-action-tool"), Is.EqualTo("send_invoices"));
            Assert.That(rows[0].QuerySelector("[data-action-name]")!.TextContent, Is.EqualTo("Odeslat faktury"));
            Assert.That(rows[0].QuerySelector("[data-action-client]")!.TextContent, Is.EqualTo("Claude Code"));
            Assert.That(rows[0].QuerySelector("[data-action-time]")!.TextContent, Is.EqualTo("05.12.2026 13:05"), "winter time in Prague");
            Assert.That(rows[1].QuerySelector("[data-action-name]")!.TextContent, Is.EqualTo("Upravit vlastní pole"));
            Assert.That(rows[1].QuerySelector("[data-action-time]")!.TextContent, Is.EqualTo("01.07.2026 12:00"), "summer time in Prague");
        });
    }

    [Test]
    public void AToolTheServerDoesNotHaveAnyMore_IsShownByItsTechnicalName()
    {
        _api.AddAuditEntry("old_tool", toolTitle: null);

        var cut = Render();

        Assert.That(cut.Find("[data-action-name]").TextContent, Is.EqualTo("old_tool"));
    }

    [Test]
    public void ADoneAction_IsSaidToBeDone_AndAGreenBadge()
    {
        _api.AddAuditEntry();

        var cut = Render();

        var result = cut.Find("[data-action-result]");
        Assert.Multiple(() =>
        {
            Assert.That(result.TextContent.Trim(), Is.EqualTo("Hotovo"));
            Assert.That(result.InnerHtml, Does.Contain("status-success"));
            Assert.That(cut.Find("[data-action]").GetAttribute("data-action-outcome"), Is.EqualTo("Ok"));
        });
    }

    [Test]
    public void AnActionThatChangedSeveralThings_SaysHowMany()
    {
        _api.AddAuditEntry("send_invoices", "Odeslat faktury", affected: 12);

        var cut = Render();

        Assert.That(cut.Find("[data-action-result]").TextContent.Trim(), Is.EqualTo("Hotovo, změněno položek: 12"));
    }

    [Test]
    public void APreview_SaysNothingChanged_AndIsNotGreen()
    {
        _api.AddAuditEntry("send_invoices", "Odeslat faktury", reason: "dry_run");

        var cut = Render();

        var result = cut.Find("[data-action-result]");
        Assert.Multiple(() =>
        {
            Assert.That(result.TextContent.Trim(), Is.EqualTo("Jen náhled"));
            Assert.That(result.InnerHtml, Does.Contain("status-neutral").And.Not.Contain("status-success"));
        });
    }

    [Test]
    public void AFailedAction_SaysToCheckTheState_NotThatNothingChanged_BecauseACallThatFailedHalfWayMayHaveChangedSomething()
    {
        _api.AddAuditEntry(outcome: McpAuditOutcome.Error);

        var cut = Render();

        var result = cut.Find("[data-action-result]");
        Assert.Multiple(() =>
        {
            Assert.That(result.TextContent.Trim(), Is.EqualTo("Nepovedlo se. Zkontrolujte stav v aplikaci."));
            Assert.That(result.TextContent, Does.Not.Contain("nic se nezměnilo"));
            Assert.That(result.InnerHtml, Does.Contain("status-error"));
        });
    }

    [Test]
    public void ADoneActionThatChangedNothing_SaysSo()
    {
        _api.AddAuditEntry("send_invoices", "Odeslat faktury", affected: 0);

        var cut = Render();

        Assert.That(cut.Find("[data-action-result]").TextContent.Trim(), Is.EqualTo("Nic se nezměnilo"));
    }

    [Test]
    public void AReplyThatWasSavedAsADraft_SaysSo_AndIsDone()
    {
        const string text = "Uloženo jako koncept";
        _api.AddAuditEntry("reply_to_inbox_message", "Odpovědět na zprávu", reason: "draft");

        var cut = Render();

        var result = cut.Find("[data-action-result]");
        Assert.Multiple(() =>
        {
            Assert.That(result.TextContent.Trim(), Is.EqualTo(text));
            Assert.That(result.InnerHtml, Does.Contain("status-success"));
        });
    }

    // The wording of every reason the server writes (the list in Tabormat.Shared, which the backend writes from) is on the page: a reason added on one side only reads as "nepovolená akce".
    [Test]
    public void EveryReasonOfARefusal_HasASentenceOfItsOwn()
    {
        var fallback = AiConnect.RefusalReason("a_reason_nobody_knows");
        var sentences = McpAuditReasons.Refused.Select(AiConnect.RefusalReason).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(McpAuditReasons.Refused, Is.Not.Empty);
            Assert.That(sentences, Does.Not.Contain(fallback), "a reason of the server that the page does not know");
            Assert.That(sentences, Is.Unique, "two reasons with the same words");
        });
    }

    [Test]
    public void EveryReasonOfADoneCall_HasASentenceOfItsOwn_AndNoneIsTheOrdinaryHotovo()
    {
        foreach (var reason in McpAuditReasons.Done)
        {
            var entry = new McpAuditEntryResponse { Outcome = McpAuditOutcome.Ok, Reason = reason, Affected = 1 };

            Assert.That(AiConnect.ActionResult(entry), Is.Not.EqualTo("Hotovo"), reason);
        }
    }

    [Test]
    public void TheReasonsOfTheBackend_AreTheListThePageIsHeldTo()
    {
        var constants = typeof(McpAuditReasons).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();

        Assert.That(McpAuditReasons.All, Is.EquivalentTo(constants), "a constant that is in neither list is a reason without a sentence");
    }

    [TestCase("scope", "Odmítnuto: aplikace má jen čtení")]
    [TestCase("role", "Odmítnuto: váš účet tento nástroj nesmí použít")]
    [TestCase("budget", "Odmítnuto: příliš mnoho změn za krátkou dobu")]
    [TestCase("no_grant", "Odmítnuto: připojení aplikace už neplatí")]
    [TestCase("email_budget", "Odmítnuto: příliš mnoho e-mailů za krátkou dobu")]
    [TestCase("empty_list", "Odmítnuto: nebyla zadána žádná položka")]
    [TestCase("bulk_cap", "Odmítnuto: příliš mnoho položek najednou")]
    [TestCase("birth_number", "Odmítnuto: text obsahuje rodné číslo, to se zadává jen v aplikaci")]
    [TestCase("foreign_account", "Odmítnuto: text obsahuje cizí číslo účtu")]
    [TestCase("foreign_link", "Odmítnuto: text obsahuje odkaz na jiný web")]
    [TestCase("approval_forbidden", "Odmítnuto: dokument schvaluje jen člověk v aplikaci")]
    [TestCase("foreign_sender", "Odmítnuto: přílohu od jiného odesílatele ukládá jen člověk v aplikaci")]
    [TestCase("preview_required", "Odmítnuto: hromadná akce bez náhledu")]
    [TestCase("preview_changed", "Odmítnuto: stav se od náhledu změnil")]
    [TestCase("preview_used", "Odmítnuto: náhled už byl jednou použit")]
    [TestCase("unknown_tool", "Odmítnuto: nástroj, který aplikace nezná")]
    [TestCase("something_new", "Odmítnuto: nepovolená akce")]
    [TestCase(null, "Odmítnuto: nepovolená akce")]
    public void ARefusedAction_SaysWhy_AndAWarningBadge(string? reason, string text)
    {
        _api.AddAuditEntry(outcome: McpAuditOutcome.Rejected, reason: reason);

        var cut = Render();

        var result = cut.Find("[data-action-result]");
        Assert.Multiple(() =>
        {
            Assert.That(result.TextContent.Trim(), Is.EqualTo(text));
            Assert.That(result.InnerHtml, Does.Contain("status-warning"));
        });
    }

    // UX review M3: the result is a sentence, so it is coloured text with an icon outside the text of the result, not a pill that broke into a blob of two lines on a phone.
    [Test]
    public void TheResult_IsTextWithAnIconBesideIt_NotABadge()
    {
        _api.AddAuditEntry(outcome: McpAuditOutcome.Rejected, reason: "role");

        var cut = Render();

        var result = cut.Find("[data-action-result]");
        var icon = result.ParentElement!.QuerySelector(".material-symbols-outlined")!;
        Assert.Multiple(() =>
        {
            Assert.That(result.QuerySelector(".rounded-full"), Is.Null);
            Assert.That(result.QuerySelector(".material-symbols-outlined"), Is.Null, "the ligature of the icon is not part of the sentence");
            Assert.That(icon.GetAttribute("aria-hidden"), Is.EqualTo("true"));
            Assert.That(icon.TextContent, Is.EqualTo("block"));
            Assert.That(icon.ClassList, Does.Contain("text-status-warning-text"));
        });
    }

    [Test]
    public void AHundredLettersOfAName_AreBrokenInsteadOfPushingTheRowWider()
    {
        _api.AddAuditEntry(clientName: new string('x', 100));

        var cut = Render();

        Assert.That(cut.Find("[data-action-client]").ParentElement!.ClassList, Does.Contain("break-words"));
    }

    private void AddActions(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _api.AddAuditEntry(createdAt: new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc).AddMinutes(-i));
        }
    }

    // B-401: the tab is not taken over by twenty rows: the five newest are shown and the rest (they are loaded) are one click away.
    [Test]
    public void ShowsTheFiveNewestFirst_AndOffersTheRest()
    {
        AddActions(20);

        var cut = Render();

        var toggle = cut.Find("[data-recent-actions-toggle]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(5));
            Assert.That(toggle.TextContent.Trim(), Is.EqualTo("Zobrazit dalších 15"));
            Assert.That(toggle.GetAttribute("aria-expanded"), Is.EqualTo("false"));
            Assert.That(cut.Find($"#{toggle.GetAttribute("aria-controls")}"), Is.Not.Null, "the button controls the list");
            Assert.That(cut.FindAll("[data-recent-actions-more]"), Is.Empty, "nothing is said about the rest of the audit until the loaded ones are open");
        });
    }

    [Test]
    public void TheToggle_OpensAllTheLoadedActions_AndClosesThemAgain_WithTheFocusStayingOnIt()
    {
        AddActions(20);
        var cut = Render();

        cut.Find("[data-recent-actions-toggle]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(20));
            Assert.That(cut.Find("[data-recent-actions-toggle]").TextContent.Trim(), Is.EqualTo("Zobrazit méně"));
            Assert.That(cut.Find("[data-recent-actions-toggle]").GetAttribute("aria-expanded"), Is.EqualTo("true"));
        });

        cut.Find("[data-recent-actions-toggle]").Click();

        Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(5));
    }

    [Test]
    public void WithAtMostFiveActions_ThereIsNothingToOpen()
    {
        AddActions(5);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(5));
            Assert.That(cut.FindAll("[data-recent-actions-toggle]"), Is.Empty);
        });
    }

    [Test]
    public void WithMoreThanTheLatestTwenty_SaysHowManyAreShown_WhenTheyAreOpen()
    {
        AddActions(23);
        var cut = Render();

        cut.Find("[data-recent-actions-toggle]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(20));
            Assert.That(cut.Find("[data-recent-actions-more]").TextContent, Is.EqualTo("Zobrazuje se 20 nejnovějších akcí z 23."));
        });
    }

    [Test]
    public void WithAtMostTwentyActions_SaysNothingAboutTheRest()
    {
        AddActions(20);
        var cut = Render();

        cut.Find("[data-recent-actions-toggle]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(20));
            Assert.That(cut.FindAll("[data-recent-actions-more]"), Is.Empty);
        });
    }

    [Test]
    public void ALongNameOfTheApplication_IsCutToFortyCharacters_AndTheWholeNameIsItsTitle()
    {
        var name = new string('x', 100);
        _api.AddAuditEntry(clientName: name);

        var cut = Render();

        var client = cut.Find("[data-action-client]");
        Assert.Multiple(() =>
        {
            Assert.That(client.TextContent, Is.EqualTo(new string('x', 40) + "…"));
            Assert.That(client.GetAttribute("title"), Is.EqualTo(name));
        });
    }

    [Test]
    public void AShortName_IsShownWhole_WithoutATitle()
    {
        _api.AddAuditEntry(clientName: "Claude Code");

        var cut = Render();

        var client = cut.Find("[data-action-client]");
        Assert.Multiple(() =>
        {
            Assert.That(client.TextContent, Is.EqualTo("Claude Code"));
            Assert.That(client.HasAttribute("title"), Is.False);
        });
    }

    [Test]
    public void TheMarkup_HoldsNothingButTheWordsOfTheRow_NoIdentifierOrStatusCode()
    {
        var entry = _api.AddAuditEntry("update_camp_custom_field", "Upravit vlastní pole");
        entry.TargetType = "Camp";
        entry.TargetId = Guid.NewGuid();
        entry.StatusCode = 200;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Not.Contain(entry.TargetId.ToString()!));
            Assert.That(cut.Markup, Does.Not.Contain(entry.Id.ToString()));
        });
    }

    [Test]
    public void AFailedLoad_ShowsTheErrorWithRetry_AndRetryLoadsTheList()
    {
        _api.AddAuditEntry();
        _api.AuditException = new ApiException("Server error", 500, string.Empty, null!, null!);
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-error-state] h3").TextContent, Is.EqualTo("Nepodařilo se načíst poslední akce"));
            Assert.That(cut.Find("[data-error-state] p").TextContent, Is.EqualTo("Zkuste to prosím za chvíli znovu."), "the message says what to do, not the title again (UX review M3)");
            Assert.That(cut.FindAll("[data-action]"), Is.Empty);
            Assert.That(cut.FindAll("[data-recent-actions-empty]"), Is.Empty, "a failure is not an empty list");
        });

        _api.AuditException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-action]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        Assert.That(_api.AuditCalls, Is.EqualTo(2));
    }

    [Test]
    public void AConnectionFailure_IsSaidToBeOne()
    {
        _api.AuditException = new HttpRequestException("offline");

        var cut = Render();

        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain(ApiServerError.ConnectionFailed));
    }
}
