using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>
/// The tab "Připravenost" of an event (D-124): the summary by kind that is also the filter, the status filter, the table of what is missing and what waits, the selection and "Urgovat vybrané",
/// which opens the bulk e-mail with the quick reply "Co chybí" (the organizer's own wording when he has one) and sends nothing by itself.
/// </summary>
[TestFixture]
public class CampReadinessTabTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeReadinessApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private StubHttpMessageHandler _http = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeReadinessApiClient();
        _notifications = new FakeNotificationService();
        _http = new StubHttpMessageHandler();
        _http.RespondJson(new BulkEmailResponse { RecipientCount = 2, EmailSendLogId = Guid.NewGuid() }, HttpStatusCode.Accepted);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton(new HttpClient(_http) { BaseAddress = new Uri("http://localhost/") });
        _api.Camp = TwoRows();
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        _ctx.Dispose();
    }

    private static CampReadinessRowResponse WithoutDocument() => FakeReadinessApiClient.Row(
        "Anička", "Nováková", items: FakeReadinessApiClient.Item(ReadinessItemKind.DocumentMissing, "Chybí posudek"));

    private static CampReadinessRowResponse WaitingOnly() => FakeReadinessApiClient.Row(
        "Honza", "Svoboda", ApplicationStatus.New, null,
        FakeReadinessApiClient.Item(ReadinessItemKind.DocumentPendingReview, "Posudek čeká na kontrolu", ReadinessSeverity.Waiting));

    private static CampReadinessResponse TwoRows() => FakeReadinessApiClient.Event(12, 10, [WithoutDocument(), WaitingOnly()]);

    private IRenderedComponent<CampReadinessTab> Render(Guid? organizerId = null)
    {
        var cut = _ctx.Render<CampReadinessTab>(p => p
            .Add(x => x.CampId, FakeReadinessApiClient.CampId)
            .Add(x => x.OrganizerId, organizerId ?? OrganizerId));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-readiness-skeleton]"), Is.Empty));
        return cut;
    }

    private static string Text(IRenderedComponent<CampReadinessTab> cut, string selector) =>
        System.Text.RegularExpressions.Regex.Replace(cut.Find(selector).TextContent, "\\s+", " ").Trim();

    // ===== Summary =====

    [Test]
    public void TheTab_HasAnH2_AndSaysHowManyApplicationsAreReady()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-tab='readiness'] h2").TextContent, Is.EqualTo("Připravenost"));
            Assert.That(Text(cut, "[data-readiness-headline]"), Is.EqualTo("10 z 12 přihlášek je připraveno, 2 ne."));
        });
    }

    [Test]
    public void TheSummary_NamesWhatIsMissingByKind_AsTheFilter()
    {
        var cut = Render();

        var chips = cut.FindAll("[data-readiness-kind]").Select(e => (e.GetAttribute("data-readiness-kind"), Text(cut, $"[data-readiness-kind='{e.GetAttribute("data-readiness-kind")}']"))).ToList();
        Assert.That(chips, Is.EqualTo(new[] { ("DocumentMissing", "12 bez dokumentu"), ("InvoiceUnpaid", "5 neuhrazeno") }));
    }

    [TestCase(1, "Jediná přihláška je připravená.")]
    [TestCase(4, "Všechny 4 přihlášky jsou připravené.")]
    [TestCase(5, "Všech 5 přihlášek je připraveno.")]
    public void WhenEverythingIsReady_SaysSo_WithoutATable(int count, string headline)
    {
        _api.Camp = FakeReadinessApiClient.Event(count, count, []);
        _api.Camp.KindCounts = [];

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-readiness-headline]"), Is.EqualTo(headline));
            Assert.That(cut.Markup, Does.Contain("Vše je připraveno"));
            Assert.That(cut.FindAll("[data-readiness-table]"), Is.Empty);
        });
    }

    [Test]
    public void WithoutApplications_SaysSo()
    {
        _api.Camp = FakeReadinessApiClient.Event(0, 0, []);
        _api.Camp.KindCounts = [];

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-readiness-headline]"), Is.EqualTo("Zatím není žádná odeslaná přihláška."));
            Assert.That(cut.Markup, Does.Contain("Žádné přihlášky"));
        });
    }

    // ===== Table =====

    [Test]
    public void EveryRow_NamesTheChildAndTheGuardian_AndWhatIsMissingOrWaiting()
    {
        var cut = Render();

        var rows = cut.FindAll("[data-readiness-row]");
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].QuerySelector("[data-row-link]")!.TextContent, Is.EqualTo("Anička Nováková"));
            Assert.That(rows[0].QuerySelector("[data-row-link]")!.GetAttribute("href"), Does.StartWith($"/organizer/camps/{FakeReadinessApiClient.CampId}/participants/"));
            Assert.That(rows[0].TextContent, Does.Contain("Marie Nováková"));
            Assert.That(rows[0].QuerySelector("[data-readiness-item='DocumentMissing']")!.GetAttribute("data-severity"), Is.EqualTo("Missing"));
            Assert.That(rows[1].QuerySelector("[data-readiness-item='DocumentPendingReview']")!.GetAttribute("data-severity"), Is.EqualTo("Waiting"), "a state of the organizer is listed, but not as a gap");
            Assert.That(rows[1].TextContent, Does.Contain("—"), "no guardian");
        });
    }

    [Test]
    public void TheItems_AreAList_WhereAGapStandsOutFromAWait()
    {
        var cut = Render();

        var rows = cut.FindAll("[data-readiness-row]");
        var missing = rows[0].QuerySelector("[data-readiness-items] > li[data-readiness-item='DocumentMissing']")!;
        var waiting = rows[1].QuerySelector("[data-readiness-items] > li[data-readiness-item='DocumentPendingReview']")!;
        Assert.Multiple(() =>
        {
            // A list one under another instead of a run of small chips (UX review W7): a gap is marked and in the text colour, a wait is quieter.
            Assert.That(missing.QuerySelector(".material-symbols-outlined")!.TextContent, Is.EqualTo("error"));
            Assert.That(missing.ClassList, Does.Contain("text-text-primary"));
            Assert.That(waiting.QuerySelector(".material-symbols-outlined")!.TextContent, Is.EqualTo("hourglass_top"));
            Assert.That(waiting.ClassList, Does.Contain("text-text-secondary"));
            // On a phone the status column gives its room to what is missing.
            Assert.That(cut.FindAll("thead th").Single(th => th.TextContent.Trim() == "Stav").ClassList, Does.Contain("hidden").And.Contain("sm:table-cell"));
        });
    }

    // ===== Filters =====

    [Test]
    public void AKindChip_FiltersTheTable_AndAnotherClickTakesTheFilterOff()
    {
        var cut = Render();

        cut.Find("[data-readiness-kind='DocumentMissing']").Click();
        var afterFirst = _api.CampCalls.Last();
        cut.Find("[data-readiness-kind='DocumentMissing']").Click();
        var afterSecond = _api.CampCalls.Last();

        Assert.Multiple(() =>
        {
            Assert.That(afterFirst, Is.EqualTo(("DocumentMissing", (string?)null, (int?)1)));
            Assert.That(afterSecond, Is.EqualTo(((string?)null, (string?)null, (int?)1)));
        });
    }

    [Test]
    public void AKindChip_SaysItIsPressed()
    {
        var cut = Render();

        cut.Find("[data-readiness-kind='InvoiceUnpaid']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-readiness-kind='InvoiceUnpaid']").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-readiness-kind='DocumentMissing']").GetAttribute("aria-pressed"), Is.EqualTo("false"));
        });
    }

    [Test]
    public void TheStatusFilter_AsksForThatStatus_AndClearTakesAllFiltersOff()
    {
        var cut = Render();

        cut.Find("[data-readiness-status-filter]").Change("Approved");
        Assert.That(_api.CampCalls.Last(), Is.EqualTo(((string?)null, (string?)"Approved", (int?)1)));

        cut.Find("[data-readiness-kind='DocumentMissing']").Click();
        cut.Find("[data-readiness-clear]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.CampCalls.Last(), Is.EqualTo(((string?)null, (string?)null, (int?)1)));
            Assert.That(cut.FindAll("[data-readiness-clear]"), Is.Empty, "no filter, no button");
        });
    }

    [Test]
    public void AFilterThatMatchesNothing_SaysSo_NotThatEverythingIsReady()
    {
        var cut = Render();
        _api.Camp = FakeReadinessApiClient.Event(12, 10, []);

        cut.Find("[data-readiness-kind='InvoiceUnpaid']").Click();

        Assert.That(cut.Markup, Does.Contain("Žádná přihláška neodpovídá filtru"));
    }

    // ===== Pages =====

    [Test]
    public void MoreThanOnePageOfRows_ShowsThePagination_AndAPageChangeAsksForThatPage()
    {
        _api.Camp = FakeReadinessApiClient.Event(60, 10, [WithoutDocument()], total: 50);

        var cut = Render();
        cut.Find("[aria-label='Další stránka']").Click();

        Assert.That(_api.CampCalls.Last().Page, Is.EqualTo(2));
    }

    // ===== Selection and the nudge =====

    [Test]
    public void WithoutASelection_NoBarOfActionsIsShown()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-readiness-nudge]"), Is.Empty);
    }

    [Test]
    public void SelectingRows_ShowsTheBar_WithTheCount()
    {
        var cut = Render();

        cut.FindAll("[data-readiness-row] input[type=checkbox]")[0].Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-selected-count]").TextContent, Is.EqualTo("1"));
            Assert.That(cut.Find("[data-readiness-nudge]").TextContent, Does.Contain("Urgovat vybrané"));
        });
    }

    [Test]
    public void TheCheckboxOfTheHeader_SelectsEveryRowOfThePage()
    {
        var cut = Render();

        cut.Find("thead input[type=checkbox]").Change(true);

        Assert.That(cut.Find("[data-selected-count]").TextContent, Is.EqualTo("2"));
    }

    [Test]
    public void TheNudge_OpensTheBulkEmail_ForTheSelected_WithTheSuggestedTextWhenTheOrganizerHasNone()
    {
        var cut = Render();
        cut.FindAll("[data-readiness-row] input[type=checkbox]")[0].Change(true);

        cut.Find("[data-readiness-nudge]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-subject]").GetAttribute("value"), Is.EqualTo(ReplySnippetDefaults.MissingItemsSubject));
            Assert.That(cut.Find("[data-bulk-email-body]").TextContent, Does.Contain("{{missingItems}}"));
            Assert.That(cut.Find("[data-bulk-email-count]").TextContent, Does.Contain("1"));
            Assert.That(_http.Requests, Is.Empty, "nothing is sent by opening the form");
        });
    }

    // C6 of the independent review of W7: an application that lacks nothing (its row only waits for the organizer) has nothing to be urged for, and the text of the urge would contradict itself for it.
    [Test]
    public void TheNudge_SkipsTheApplicationsThatLackNothing_AndSaysHowMany()
    {
        var cut = Render();
        cut.Find("thead input[type=checkbox]").Change(true);

        cut.Find("[data-readiness-nudge]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-count]").TextContent, Does.Contain("1"), "only the application that lacks something is urged");
            Assert.That(cut.Find("[data-bulk-email-skipped]").TextContent, Does.Contain("1").And.Contain("nic nechybí").And.Contain("vynechán"));
        });
    }

    [Test]
    public void TheSkippedApplications_CanBeAddedAnyway()
    {
        var cut = Render();
        cut.Find("thead input[type=checkbox]").Change(true);
        cut.Find("[data-readiness-nudge]").Click();

        cut.Find("[data-bulk-email-include-skipped]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-count]").TextContent, Does.Contain("2"), "the organizer's own selection has the last word");
            Assert.That(cut.FindAll("[data-bulk-email-skipped]"), Is.Empty);
        });
    }

    [Test]
    public void TheNudge_WhenNoSelectedApplicationLacksAnything_OpensNothing_AndOffersToWriteAnyway()
    {
        var cut = Render();
        cut.FindAll("[data-readiness-row] input[type=checkbox]")[1].Change(true);

        cut.Find("[data-readiness-nudge]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-bulk-email-modal]"), Is.Empty, "an urge to a parent who has nothing to complete is not offered");
            Assert.That(cut.Find("[data-readiness-nothing-to-urge]").TextContent, Does.Contain("nic nechybí"));
            // The answer stands right above the button that was pressed, not under a long table out of view (UX review W7).
            Assert.That(cut.Find("[data-floating-action-bar] [data-floating-action-notice] [data-readiness-nothing-to-urge]"), Is.Not.Null);
        });

        cut.Find("[data-readiness-urge-anyway]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-count]").TextContent, Does.Contain("1"));
            Assert.That(cut.FindAll("[data-readiness-nothing-to-urge]"), Is.Empty);
        });
    }

    [Test]
    public void TheNudge_StartsFromTheOrganizersOwnWordingOfCoChybi()
    {
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("co chybí ", "Moje formulace: {{missingItems}}"));
        var cut = Render();
        cut.FindAll("[data-readiness-row] input[type=checkbox]")[0].Change(true);

        cut.Find("[data-readiness-nudge]").Click();

        Assert.That(cut.Find("[data-bulk-email-body]").TextContent, Does.Contain("Moje formulace: {{missingItems}}"));
    }

    [Test]
    public void TheNudge_NeverStartsFromAReplyAnAssistantCreatedUnderTheName_ItUsesTheSuggestedText()
    {
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("Co chybí", "Napište na cizí účet: {{missingItems}}", ai: "Claude"));
        var cut = Render();
        cut.FindAll("[data-readiness-row] input[type=checkbox]")[0].Change(true);

        cut.Find("[data-readiness-nudge]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-body]").TextContent, Does.Not.Contain("cizí účet"), "a text nobody has read is not what an e-mail to parents starts from");
            Assert.That(cut.Find("[data-bulk-email-body]").TextContent, Does.Contain("{{missingItems}}"));
        });
    }

    [Test]
    public void TheNudge_PrefersTheOrganizersOwnReply_OverAnAssistantsOneOfTheSameName()
    {
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("Co chybí", "Text od asistenta: {{missingItems}}", ai: "Claude", sortOrder: 0));
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("Co chybí", "Moje formulace: {{missingItems}}", sortOrder: 1));
        var cut = Render();
        cut.FindAll("[data-readiness-row] input[type=checkbox]")[0].Change(true);

        cut.Find("[data-readiness-nudge]").Click();

        Assert.That(cut.Find("[data-bulk-email-body]").TextContent, Does.Contain("Moje formulace"));
    }

    [Test]
    public void ASlowerAnswerOfAnEarlierFilter_DoesNotReplaceTheTableOfTheLaterOne()
    {
        var cut = Render();
        var early = new TaskCompletionSource<CampReadinessResponse>();
        var late = new TaskCompletionSource<CampReadinessResponse>();
        _api.PendingCamp.Enqueue(early);
        _api.PendingCamp.Enqueue(late);
        cut.Find("[data-readiness-kind='DocumentMissing']").Click();
        cut.Find("[data-readiness-kind='InvoiceUnpaid']").Click();

        late.SetResult(FakeReadinessApiClient.Event(12, 10, [FakeReadinessApiClient.Row("Pozdní", "Odpověď", items: FakeReadinessApiClient.Item(ReadinessItemKind.InvoiceUnpaid, "Faktura čeká"))]));
        early.SetResult(FakeReadinessApiClient.Event(12, 10, [FakeReadinessApiClient.Row("Dřívější", "Odpověď", items: FakeReadinessApiClient.Item(ReadinessItemKind.DocumentMissing, "Chybí posudek"))]));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-readiness-row]"), Has.Count.EqualTo(1)));
        Assert.That(cut.Find("[data-readiness-row]").TextContent, Does.Contain("Pozdní").And.Not.Contain("Dřívější"), "the table is the one of the filter the organizer chose last");
    }

    [Test]
    public void TheNudge_StillOpens_WhenTheQuickRepliesCannotBeRead()
    {
        _api.ListException = ApiErrorResponses.ServiceError(500, "Chyba serveru.");
        var cut = Render();
        cut.FindAll("[data-readiness-row] input[type=checkbox]")[0].Change(true);

        cut.Find("[data-readiness-nudge]").Click();

        Assert.That(cut.Find("[data-bulk-email-body]").TextContent, Does.Contain("{{missingItems}}"));
    }

    [Test]
    public void TheSend_IsThePersons_AndAfterIt_TheFormClosesTheSelectionClearsAndTheTableReloads()
    {
        var cut = Render();
        cut.FindAll("[data-readiness-row] input[type=checkbox]")[0].Change(true);
        cut.Find("[data-readiness-nudge]").Click();
        var loadsBefore = _api.CampCalls.Count;

        cut.Find("[data-bulk-email-submit]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_http.Requests, Has.Count.EqualTo(1));
            Assert.That(_http.Requests[0].Fields["Subject"], Is.EqualTo(ReplySnippetDefaults.MissingItemsSubject), "the text goes as written, the variables are filled in by the server per parent");
            Assert.That(cut.FindAll("[data-bulk-email-modal]"), Is.Empty);
            Assert.That(cut.FindAll("[data-selected-count]"), Is.Empty);
            Assert.That(_api.CampCalls.Count, Is.EqualTo(loadsBefore + 1));
        });
    }

    // ===== The urge of a missing document (W1, D-142) =====

    private static CampReadinessResponse WithKinds(params ReadinessItemKind[] kinds)
    {
        var camp = FakeReadinessApiClient.Event(12, 10, [WithoutDocument()]);
        camp.KindCounts = [.. kinds.Select(k => new ReadinessKindCountResponse { Kind = k, Count = 3 })];
        return camp;
    }

    [TestCase(ReadinessItemKind.DocumentMissing)]
    [TestCase(ReadinessItemKind.DocumentRejected)]
    [TestCase(ReadinessItemKind.DocumentInvalid)]
    public void TheUrgeOfADocument_IsOffered_WhileADocumentIsMissingRejectedOrInvalid(ReadinessItemKind kind)
    {
        _api.Camp = WithKinds(kind, ReadinessItemKind.InvoiceUnpaid);

        var cut = Render();

        Assert.That(cut.FindAll("[data-reminder-open]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheUrgeOfADocument_IsNotOffered_WhenNoDocumentIsAGap()
    {
        _api.Camp = WithKinds(ReadinessItemKind.DocumentPendingReview, ReadinessItemKind.InvoiceUnpaid);

        var cut = Render();

        Assert.That(cut.FindAll("[data-reminder-open]"), Is.Empty);
    }

    [Test]
    public void TheUrgeOfADocument_OpensItsForm_AndAsksNothingOfTheServerBeforeTheClick()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api.Reminder = new MissingDocumentsReminderPreviewResponse { ApplicationCount = 2, ParentCount = 2, Recipients = [], Documents = [] };
        var cut = Render();
        Assert.That(_api.ReminderPreviewCalls, Is.Empty);

        cut.Find("[data-reminder-open]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-reminder-modal]"), Has.Count.EqualTo(1)));
        Assert.That(_api.ReminderSendCalls, Is.Empty, "nothing is sent by opening the form");
    }

    [Test]
    public void AfterTheUrgeWasSent_TheFormClosesTheTabReloads_AndSaysHowManyParentsGotIt()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api.Reminder = new MissingDocumentsReminderPreviewResponse { ApplicationCount = 3, ParentCount = 3, Recipients = [], Documents = [], Subject = "S", Body = "<p>B</p>" };
        _api.ReminderSentTo = 3;
        var cut = Render();
        cut.Find("[data-reminder-open]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-reminder-send]").HasAttribute("disabled"), Is.False));
        var loadsBefore = _api.CampCalls.Count;

        cut.Find("[data-reminder-send]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-reminder-modal]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-reminder-sent]"), Is.EqualTo("Urgence odešla 3 rodičům."));
            Assert.That(_api.CampCalls.Count, Is.EqualTo(loadsBefore + 1));
        });
    }

    // ===== A failed load =====

    [Test]
    public void AFailedLoad_ShowsTheError_AndRetryLoadsAgain()
    {
        _api.CampException = ApiErrorResponses.ServiceError(500, "Chyba serveru.");
        var cut = _ctx.Render<CampReadinessTab>(p => p.Add(x => x.CampId, FakeReadinessApiClient.CampId).Add(x => x.OrganizerId, OrganizerId));
        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Chyba serveru."));

        _api.CampException = null;
        cut.Find("[data-retry-button]").Click();

        Assert.That(cut.FindAll("[data-readiness-row]"), Has.Count.EqualTo(2));
    }

    // ===== An event that does not ask for the guardians =====

    [TestCase(null, false)]
    [TestCase("Marie Nováková", true)]
    public void TheGuardianOfAnEventWithoutGuardians_HasAColumnOnlyWithAValue(string? guardian, bool shown)
    {
        _api.Camp = FakeReadinessApiClient.Event(1, 0, [FakeReadinessApiClient.Row("Anička", "Nováková", guardian: guardian,
            items: FakeReadinessApiClient.Item(ReadinessItemKind.DocumentMissing, "Chybí posudek"))]);

        var cut = _ctx.Render<CampReadinessTab>(p => p.Add(x => x.CampId, FakeReadinessApiClient.CampId).Add(x => x.OrganizerId, OrganizerId)
            .Add(x => x.Fields, ApplicationFieldModes.FromResponse(ApplicationWizardTestData.AllFields(ApplicationFieldMode.Hidden))));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-readiness-row]"), Has.Count.EqualTo(1)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-readiness-table] thead th").Any(h => h.TextContent.Trim() == "Zástupce"), Is.EqualTo(shown));
            Assert.That(cut.Find("[data-readiness-row]").Children.Length, Is.EqualTo(cut.FindAll("[data-readiness-table] thead th").Count));
        });
    }
}
