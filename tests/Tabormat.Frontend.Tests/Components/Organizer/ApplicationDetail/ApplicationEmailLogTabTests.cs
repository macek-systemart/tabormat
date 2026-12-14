using System.Text.RegularExpressions;
using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>
/// E-maily (ApplicationEmailLogTab): the conversation about the application, the sent e-mails (with what the e-mail worker reported)
/// and the e-mails of the organizer's mailbox assigned to it in one time line, newest first; a received e-mail shows its preview, opens
/// to its whole text and is answered in place (B-292, D-103).
/// </summary>
[TestFixture]
public class ApplicationEmailLogTabTests : ApplicationDetailTestBase
{
    private IRenderedComponent<ApplicationDetailPage> RenderEmailsTab()
    {
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("E-maily")).Click();
        return cut;
    }

    private static ApplicationEmailLogResponse Sent(
        string subject,
        DateTime sentAt,
        ApplicationEmailType type = ApplicationEmailType.System,
        string? sentBy = null,
        EmailDeliveryStatus delivery = EmailDeliveryStatus.Unknown) => new()
    {
        Id = Guid.NewGuid(),
        Subject = subject,
        BodyPreview = "Text e-mailu.",
        EmailType = type,
        SentAt = sentAt,
        SentByUserName = sentBy,
        DeliveryStatus = delivery,
    };

    private static InboxListItemResponse Received(
        string subject,
        DateTime receivedAt,
        string fromAddress = "rodic@example.com",
        string fromName = "",
        bool isRead = true,
        bool isArchived = false,
        bool isAutomatic = false,
        int attachments = 0,
        string preview = "") => new()
    {
        Id = Guid.NewGuid(),
        Subject = subject,
        Preview = preview,
        ReceivedAt = receivedAt,
        FromAddress = fromAddress,
        FromName = fromName,
        IsRead = isRead,
        IsArchived = isArchived,
        IsAutomatic = isAutomatic,
        AttachmentCount = attachments,
        ApplicationId = TestApplicationId,
    };

    private static IReadOnlyList<string> EntrySubjects(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.FindAll("[data-conversation-entry]").Select(e => e.QuerySelector("p.font-medium")!.TextContent.Trim()).ToList();

    // ============================================================
    // EMPTY, LOADING, LAZY LOAD
    // ============================================================

    [Test]
    public void EmailsTab_ShowsEmptyState_WhenNoEmails()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse>();
        var cut = RenderEmailsTab();

        Assert.That(cut.Markup, Does.Contain("Žádné e-maily"));
        Assert.That(cut.Markup, Does.Contain("K přihlášce zatím nebyl odeslán ani přijat žádný e-mail."));
        Assert.That(cut.FindAll("[data-conversation-entry]"), Is.Empty);
    }

    [TestCase("history")]
    [TestCase("mailbox")]
    public void EmailsTab_ShowsLoadingSkeleton_WhileEitherHalfLoads(string slowHalf)
    {
        var gate = new TaskCompletionSource();
        if (slowHalf == "history") _apiClient.EmailLogsGate = gate; else _apiClient.InboxGate = gate;
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[role='status'][aria-busy='true']"), Has.Count.EqualTo(1));
        Assert.That(cut.Markup, Does.Not.Contain("Žádné e-maily"));

        gate.SetResult();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Žádné e-maily")));
        Assert.That(cut.FindAll("[role='status'][aria-busy='true']"), Is.Empty);
    }

    [Test]
    public void EmailsTab_LazyLoads_OnTabSwitch()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Lazy loaded email", DateTime.UtcNow) };
        var cut = Render();

        // Before clicking emails tab, neither half is asked for and the e-mail is not visible
        Assert.That(cut.Markup, Does.Not.Contain("Lazy loaded email"));
        Assert.That(_apiClient.EmailLogsCallCount, Is.Zero);
        Assert.That(_apiClient.InboxCalls, Is.Empty);

        cut.FindAll("button").First(b => b.TextContent.Contains("E-maily")).Click();

        Assert.That(cut.Markup, Does.Contain("Lazy loaded email"));
    }

    // ============================================================
    // THE CONVERSATION: BOTH DIRECTIONS IN ONE TIME LINE
    // ============================================================

    [Test]
    public void EmailsTab_MergesSentAndReceived_InOneTimeLine_NewestFirst()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse>
        {
            Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)),
            Sent("Odpověď pořadatele", new DateTime(2025, 6, 17, 10, 0, 0, DateTimeKind.Utc), ApplicationEmailType.Custom, "organizer@example.com"),
        };
        _apiClient.InboxResult = new List<InboxListItemResponse>
        {
            Received("Dotaz na stravu", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc)),
            Received("Poděkování", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc)),
        };
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Poděkování", "Odpověď pořadatele", "Dotaz na stravu", "Přihláška přijata" }));
        Assert.That(cut.FindAll("[data-conversation-entry]").Select(e => e.GetAttribute("data-direction")),
            Is.EqualTo(new[] { "incoming", "outgoing", "incoming", "outgoing" }));
        Assert.That(cut.Find("[data-conversation]").TagName, Is.EqualTo("OL"), "a time line is an ordered list");
    }

    [Test]
    public void EmailsTab_AskedForTheMailboxAndTheArchiveOfTheApplication_ByTheSignedInOrganizer()
    {
        RenderEmailsTab();

        Assert.That(_apiClient.InboxCalls, Has.Count.EqualTo(2));
        Assert.That(_apiClient.InboxCalls.Select(c => c.Archived), Is.EquivalentTo(new bool?[] { false, true }),
            "the archive is a view of its own: without it an archived e-mail would drop out of the conversation");
        Assert.That(_apiClient.InboxCalls.All(c => c.OrganizerId == TestOrganizerId && c.ApplicationId == TestApplicationId), Is.True);
        Assert.That(_apiClient.InboxCalls.All(c => c.Page == 1 && c.PageSize == 100), Is.True);
    }

    [Test]
    public void EmailsTab_ArchivedMessage_StaysInTheConversationMarkedAsArchived()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Nový dotaz", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc)) };
        _apiClient.InboxArchivedResult = new List<InboxListItemResponse> { Received("Starý dotaz", new DateTime(2025, 6, 10, 8, 0, 0, DateTimeKind.Utc), isArchived: true) };
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Nový dotaz", "Starý dotaz" }));
        var archived = cut.FindAll("[data-conversation-entry]")[1];
        Assert.That(archived.TextContent, Does.Contain("Archivováno"));
        Assert.That(cut.FindAll("[data-conversation-entry]")[0].TextContent, Does.Not.Contain("Archivováno"));
    }

    [Test]
    public void EmailsTab_MoreMessagesThanOnePage_LoadsThemAll()
    {
        _apiClient.InboxResult = Enumerable.Range(0, 150)
            .Select(i => Received($"Zpráva {i}", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i)))
            .ToList();
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-conversation-entry]"), Has.Count.EqualTo(150));
        Assert.That(_apiClient.InboxCalls.Where(c => c.Archived == false).Select(c => c.Page), Is.EqualTo(new int?[] { 1, 2 }));
        Assert.That(_apiClient.InboxCalls.Count(c => c.Archived == true), Is.EqualTo(1), "an empty archive is one request");
    }

    [Test]
    public void EmailsTab_ReceivedMessage_ShowsSenderAttachmentsAndALinkToTheMailbox()
    {
        var message = Received("Potvrzení od lékaře", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc),
            fromAddress: "jana@example.com", fromName: "Jana Nováková", isRead: false, attachments: 2);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        var cut = RenderEmailsTab();

        var entry = cut.Find("[data-conversation-entry][data-direction='incoming']");
        Assert.That(entry.TextContent, Does.Contain("Příchozí"));
        Assert.That(entry.TextContent, Does.Contain("Od: Jana Nováková (jana@example.com)"));
        // Received times are UTC instants shown in Prague time (summer: UTC+2).
        Assert.That(entry.TextContent, Does.Contain("16.06.2025 10:00"));
        Assert.That(entry.TextContent, Does.Contain("Nepřečteno"));
        Assert.That(entry.QuerySelector("[data-attachment-count]")!.TextContent.Trim(), Does.Contain("2 přílohy"));
        var link = entry.QuerySelector("a[data-open-in-inbox]")!;
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/inbox/{message.Id}"));
        Assert.That(link.TextContent.Trim(), Is.EqualTo("Otevřít v Poště"));
    }

    [Test]
    public void EmailsTab_ReceivedMessage_ReadWithoutNameOrAttachments_ShowsOnlyTheAddress()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("", DateTime.UtcNow, fromAddress: "rodic@example.com") };
        var cut = RenderEmailsTab();

        var entry = cut.Find("[data-conversation-entry]");
        Assert.That(entry.TextContent, Does.Contain("Od: rodic@example.com"));
        Assert.That(entry.TextContent, Does.Contain("(bez předmětu)"));
        Assert.That(entry.TextContent, Does.Not.Contain("Nepřečteno"));
        Assert.That(entry.QuerySelector("[data-attachment-count]"), Is.Null);
    }

    [Test]
    public void EmailsTab_ReceivedAutomaticMessage_IsMarked()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Out of office", DateTime.UtcNow, isAutomatic: true) };
        var cut = RenderEmailsTab();

        Assert.That(cut.Find("[data-conversation-entry]").TextContent, Does.Contain("Automatická zpráva"));
    }

    [TestCase(1, "1 příloha")]
    [TestCase(2, "2 přílohy")]
    [TestCase(4, "4 přílohy")]
    [TestCase(5, "5 příloh")]
    [TestCase(11, "11 příloh")]
    public void EmailsTab_AttachmentCount_IsInCzechPlural(int count, string expected)
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("S přílohou", DateTime.UtcNow, attachments: count) };
        var cut = RenderEmailsTab();

        Assert.That(cut.Find("[data-attachment-count]").TextContent.Trim(), Does.Contain(expected));
    }

    // ============================================================
    // SENT E-MAILS
    // ============================================================

    [Test]
    public void EmailsTab_ShowsTheSentEmails()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse>
        {
            Sent("Potvrzení přihlášky", new DateTime(2025, 6, 15, 10, 30, 0, DateTimeKind.Utc)),
            Sent("Faktura INV-001", new DateTime(2025, 6, 16, 14, 0, 0, DateTimeKind.Utc), ApplicationEmailType.Invoice, "organizer@example.com"),
        };
        var cut = RenderEmailsTab();

        Assert.That(cut.Markup, Does.Contain("E-maily k přihlášce"));
        Assert.That(cut.Markup, Does.Contain("Potvrzení přihlášky"));
        Assert.That(cut.Markup, Does.Contain("Faktura INV-001"));
        Assert.That(cut.FindAll("[data-conversation-entry][data-direction='outgoing']"), Has.Count.EqualTo(2));
        // Sent times are UTC instants shown in Prague time (summer: UTC+2).
        Assert.That(cut.Markup, Does.Contain("15.06.2025 12:30"));
        Assert.That(cut.Markup, Does.Contain("16.06.2025 16:00"));
        Assert.That(cut.Markup, Does.Not.Contain("15.06.2025 10:30"));
    }

    [TestCase(ApplicationEmailType.System, "Systém")]
    [TestCase(ApplicationEmailType.Invoice, "Fakturace")]
    [TestCase(ApplicationEmailType.Custom, "Vlastní")]
    public void EmailsTab_ShowsTheTypeBadge(ApplicationEmailType type, string expected)
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Test", DateTime.UtcNow, type) };
        var cut = RenderEmailsTab();

        Assert.That(cut.Find("[data-conversation-entry]").QuerySelector("span.rounded-full")!.TextContent.Trim(), Is.EqualTo(expected));
    }

    [Test]
    public void EmailsTab_ShowsSystemAsSender_WhenNoUser()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Test", DateTime.UtcNow, sentBy: null) };
        var cut = RenderEmailsTab();

        var entries = cut.FindAll("[data-conversation-entry]");
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].TextContent, Does.Contain("Odesílatel: Systém"));
    }

    [Test]
    public void EmailsTab_ShowsUserName_WhenProvided()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Test", DateTime.UtcNow, ApplicationEmailType.Custom, "admin@tabormat.cz") };
        var cut = RenderEmailsTab();

        Assert.That(cut.Find("[data-conversation-entry]").TextContent, Does.Contain("Odesílatel: admin@tabormat.cz"));
    }

    // ============================================================
    // DELIVERY STATUS OF THE SENT E-MAILS (D-097)
    // ============================================================

    [TestCase(EmailDeliveryStatus.Queued, "Předáno k odeslání")]
    [TestCase(EmailDeliveryStatus.Sent, "Odesláno")]
    [TestCase(EmailDeliveryStatus.SentViaOwnSmtp, "Odesláno z vašeho serveru")]
    [TestCase(EmailDeliveryStatus.SentViaFallback, "Odesláno přes server instalace")]
    [TestCase(EmailDeliveryStatus.Failed, "Neodesláno")]
    [TestCase(EmailDeliveryStatus.Demo, "Ukázka – neodesláno")]
    public void EmailsTab_ShowsTheDeliveryStatusInCzech(EmailDeliveryStatus status, string expected)
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Test", DateTime.UtcNow, delivery: status) };
        var cut = RenderEmailsTab();

        var badge = cut.Find($"[data-delivery-status='{status}']");
        Assert.That(badge.TextContent.Trim(), Is.EqualTo(expected));
        var entry = cut.Find("[data-conversation-entry]");
        Assert.That(entry.TextContent, Does.Not.Contain("Doručeno"),
            "the report says the server took the e-mail over, not that it arrived");
        // UX review E3: the direction is "Odchozí", so the state of delivery is the only "Odesláno" in the row.
        Assert.That(entry.TextContent, Does.Contain("Odchozí"));
        Assert.That(Regex.Matches(entry.TextContent, "Odesláno").Count, Is.EqualTo(expected.StartsWith("Odesláno", StringComparison.Ordinal) ? 1 : 0));
    }

    [Test]
    public void EmailsTab_UnknownDeliveryStatus_ShowsNoDeliveryBadge()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Starý e-mail", DateTime.UtcNow, delivery: EmailDeliveryStatus.Unknown) };
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-delivery-status]"), Is.Empty);
        Assert.That(cut.FindAll("[data-delivery-hint]"), Is.Empty);
    }

    [TestCase(EmailDeliveryStatus.SentViaFallback, "Váš poštovní server selhal, e-mail proto odešel přes SMTP server této instalace.")]
    [TestCase(EmailDeliveryStatus.Failed, "E-mail se nepodařilo odeslat. Zkontrolujte adresu příjemce, případně rodiče kontaktujte jinak.")]
    [TestCase(EmailDeliveryStatus.Demo, "V ukázce se e-maily neodesílají. Najdete ho v Odeslané poště (ukázka).")]
    public void EmailsTab_FallbackAndFailure_SayWhatHappenedAndWhatToDo(EmailDeliveryStatus status, string hint)
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Test", DateTime.UtcNow, delivery: status) };
        var cut = RenderEmailsTab();

        Assert.That(cut.Find("[data-delivery-hint]").TextContent.Trim(), Is.EqualTo(hint));
    }

    [TestCase(EmailDeliveryStatus.Queued)]
    [TestCase(EmailDeliveryStatus.Sent)]
    [TestCase(EmailDeliveryStatus.SentViaOwnSmtp)]
    public void EmailsTab_StatesThatNeedNoAction_HaveNoHint(EmailDeliveryStatus status)
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Test", DateTime.UtcNow, delivery: status) };
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-delivery-hint]"), Is.Empty);
    }

    [Test]
    public void EmailsTab_ReceivedMessage_HasNoDeliveryStatus()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow) };
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-delivery-status]"), Is.Empty);
    }

    // ============================================================
    // FAILURES
    // ============================================================

    [Test]
    public void EmailsTab_ApiError_ShowsErrorInsteadOfNoEmails()
    {
        _apiClient.EmailLogsFailure = new ApiException("The HTTP status code of the response was not expected (500).", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Assert.That(cut.Markup, Does.Not.Contain("Žádné e-maily"));
        Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1));
    }

    // GetFromJsonAsync made every 4xx/5xx a HttpRequestException (blamed the connection); the client reports the answer,
    // and only a real network failure still says so.
    [Test]
    public void EmailsTab_ErrorStatus_SaysWhatTheServerAnswered_NetworkFailureSaysTheConnection()
    {
        _apiClient.EmailLogsFailure = new ApiException("The HTTP status code of the response was not expected (500).", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Chyba serveru. Zkuste to prosím znovu."));
        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Not.Contain("připojit k serveru"));

        _apiClient.EmailLogsFailure = new HttpRequestException("offline");
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Nepodařilo se připojit k serveru.")));
    }

    [Test]
    public void EmailsTab_MailboxFails_AndNothingWasSent_ShowsTheErrorNotAnEmptyConversation()
    {
        _apiClient.InboxFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Assert.That(cut.Markup, Does.Not.Contain("Žádné e-maily"));
        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Přijaté e-maily se nepodařilo načíst."));
    }

    [Test]
    public void EmailsTab_MailboxFails_KeepsTheSentEmails_AndSaysWhatIsMissing_RetryLoadsAgain()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Potvrzení přihlášky", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        _apiClient.InboxFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Potvrzení přihlášky" }));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty, "the sent e-mails are not hidden by the failure of the other half");
        var inline = cut.Find("[data-inline-error]");
        Assert.That(inline.TextContent, Does.Contain("Přijaté e-maily se nepodařilo načíst."));
        Assert.That(inline.GetAttribute("role"), Is.EqualTo("alert"));

        _apiClient.InboxFailure = null;
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc)) };
        cut.Find("[data-inline-retry]").Click();

        cut.WaitForAssertion(() => Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Dotaz", "Potvrzení přihlášky" })));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }

    [Test]
    public void EmailsTab_MailboxFailsOnALaterPage_DropsTheHalfThatCame()
    {
        // A half of the mailbox under the error would read as the whole conversation.
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Odeslaný", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        _apiClient.InboxResult = Enumerable.Range(0, 150).Select(i => Received($"Zpráva {i}", DateTime.UtcNow)).ToList();
        _apiClient.InboxFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        _apiClient.InboxFailureFromPage = 2;
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Odeslaný" }));
        Assert.That(cut.Find("[data-inline-error]").TextContent, Does.Contain("Přijaté e-maily se nepodařilo načíst."));
    }

    [Test]
    public void EmailsTab_HistoryFails_KeepsTheReceivedEmails_AndSaysWhatIsMissing()
    {
        _apiClient.EmailLogsFailure = new HttpRequestException("offline");
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc)) };
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Dotaz" }));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        Assert.That(cut.Find("[data-inline-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void EmailsTab_BothFail_ShowsOneError()
    {
        _apiClient.EmailLogsFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        _apiClient.InboxFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-conversation-entry]"), Is.Empty);
    }

    // ============================================================
    // THE PREVIEW AND THE WHOLE TEXT OF A RECEIVED E-MAIL (B-292)
    // ============================================================

    private static void Expand(IRenderedComponent<ApplicationDetailPage> cut, int index = 0) =>
        cut.FindAll("[data-conversation-entry][data-direction='incoming'] [data-expand-text]")[index].Click();

    private static string Preview(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.Find("[data-conversation-entry][data-direction='incoming'] [data-incoming-preview]").TextContent.Trim();

    [Test]
    public void ReceivedMessage_ShowsThePreview_AndAnEmptyOneShowsNoLine()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse>
        {
            Received("Dotaz na stravu", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc), preview: "Dobrý den, má syn bezlepkovou dietu."),
            Received("Bez textu", new DateTime(2025, 6, 17, 8, 0, 0, DateTimeKind.Utc)),
        };
        var cut = RenderEmailsTab();

        var entries = cut.FindAll("[data-conversation-entry][data-direction='incoming']");
        Assert.That(entries[0].QuerySelector("[data-incoming-preview]")!.TextContent.Trim(), Is.EqualTo("Dobrý den, má syn bezlepkovou dietu."));
        Assert.That(entries[1].QuerySelector("[data-incoming-preview]"), Is.Null, "nothing to show, no empty line");
        Assert.That(_apiClient.InboxDetailCalls, Is.Empty, "the preview needs no request of its own");
    }

    [Test]
    public void ReceivedMessage_PreviewIsPlainText_NeverMarkup()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow, preview: "<b>tučně</b> <script>alert(1)</script>") };
        var cut = RenderEmailsTab();

        var preview = cut.Find("[data-incoming-preview]");
        Assert.That(preview.TextContent.Trim(), Is.EqualTo("<b>tučně</b> <script>alert(1)</script>"));
        Assert.That(preview.QuerySelector("b, script"), Is.Null);
    }

    [Test]
    public void SentEmail_HasNoPreviewAndNoExpandButton()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Potvrzení přihlášky", DateTime.UtcNow) };
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-incoming-preview]"), Is.Empty);
        Assert.That(cut.FindAll("[data-expand-text]"), Is.Empty);
    }

    [Test]
    public void Expand_ShowsTheWholeText_InPlaceOfThePreview_AndTogglesBack()
    {
        var message = Received("Dotaz na stravu", DateTime.UtcNow, preview: "Dobrý den, má syn");
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        _apiClient.InboxDetails[message.Id] = new InboxMessageDetailResponse
        {
            Id = message.Id, FromAddress = message.FromAddress, Subject = message.Subject, IsRead = true, CanReply = true, ReplyAddress = message.FromAddress,
            TextBody = "Dobrý den,\nmá syn bezlepkovou dietu.\nDěkuji, Jana",
        };
        var cut = RenderEmailsTab();
        var button = cut.Find("[data-expand-text]");
        Assert.That(button.GetAttribute("aria-expanded"), Is.EqualTo("false"));
        Assert.That(button.TextContent, Does.Contain("Zobrazit celý text"));

        button.Click();

        Assert.That(_apiClient.InboxDetailCalls, Is.EqualTo(new[] { message.Id }));
        Assert.That(cut.Find("[data-incoming-text]").TextContent, Is.EqualTo("Dobrý den,\nmá syn bezlepkovou dietu.\nDěkuji, Jana"));
        Assert.That(cut.FindAll("[data-incoming-preview]"), Is.Empty, "the whole text replaces the start of it");
        button = cut.Find("[data-expand-text]");
        Assert.That(button.GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(button.TextContent, Does.Contain("Skrýt text"));
        Assert.That(cut.Find($"#{button.GetAttribute("aria-controls")}"), Is.Not.Null, "the button names the region it opens");

        button.Click();

        Assert.That(cut.FindAll("[data-incoming-expanded]"), Is.Empty);
        Assert.That(Preview(cut), Is.EqualTo("Dobrý den, má syn"));
        Assert.That(cut.Find("[data-expand-text]").GetAttribute("aria-expanded"), Is.EqualTo("false"));
    }

    [Test]
    public void Expand_TheTextIsPlainText_NeverMarkup()
    {
        var message = Received("Dotaz", DateTime.UtcNow);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        _apiClient.InboxDetails[message.Id] = new InboxMessageDetailResponse
        {
            Id = message.Id, FromAddress = message.FromAddress, IsRead = true, CanReply = true, ReplyAddress = message.FromAddress,
            TextBody = "<img src=x onerror=alert(1)> <script>alert(1)</script>", SafeHtml = "<p>html</p>",
        };
        var cut = RenderEmailsTab();

        Expand(cut);

        var text = cut.Find("[data-incoming-text]");
        Assert.That(text.TextContent, Is.EqualTo("<img src=x onerror=alert(1)> <script>alert(1)</script>"));
        Assert.That(text.QuerySelector("img, script"), Is.Null);
        Assert.That(cut.FindAll("iframe"), Is.Empty, "the formatted view stays in the mailbox");
    }

    [Test]
    public void Expand_WhileLoading_ShowsAStatus_ThenTheText()
    {
        var message = Received("Dotaz", DateTime.UtcNow);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        var cut = RenderEmailsTab();
        _apiClient.InboxDetailGate = new TaskCompletionSource();

        Expand(cut);

        var loading = cut.Find("[data-incoming-loading]");
        Assert.That(loading.GetAttribute("role"), Is.EqualTo("status"));
        Assert.That(loading.GetAttribute("aria-busy"), Is.EqualTo("true"));
        Assert.That(cut.FindAll("[data-incoming-text]"), Is.Empty);

        _apiClient.InboxDetailGate.SetResult();
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-incoming-text]").TextContent, Does.Contain("Celý text zprávy Dotaz.")));
        Assert.That(cut.FindAll("[data-incoming-loading]"), Is.Empty);
    }

    [Test]
    public void Expand_Failure_SaysSo_AndRetryLoadsTheText()
    {
        var message = Received("Dotaz", DateTime.UtcNow);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        _apiClient.InboxDetailFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Expand(cut);

        var panel = cut.Find("[data-incoming-expanded]");
        Assert.That(panel.QuerySelector("[data-inline-error]")!.TextContent, Does.Contain("Zprávu se nepodařilo načíst."));
        Assert.That(panel.QuerySelector("[data-inbox-reply]"), Is.Null, "no form for a message that did not load");
        Assert.That(cut.FindAll("[data-conversation-entry]"), Has.Count.EqualTo(1), "the conversation stays");

        _apiClient.InboxDetailFailure = null;
        cut.Find("[data-incoming-expanded] [data-inline-retry]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-incoming-text]").TextContent, Does.Contain("Celý text zprávy Dotaz.")));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }

    [Test]
    public void Expand_NetworkFailure_SaysTheConnection()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow) };
        _apiClient.InboxDetailFailure = new HttpRequestException("offline");
        var cut = RenderEmailsTab();

        Expand(cut);

        Assert.That(cut.Find("[data-incoming-expanded] [data-inline-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void Expand_OfAMessageThatIsGone_SaysItWasDeleted()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow) };
        _apiClient.InboxDetailFailure = new ApiException("Not Found", 404, "{\"error\":\"Zpráva nebyla nalezena.\"}", null!, null!);
        var cut = RenderEmailsTab();

        Expand(cut);

        Assert.That(cut.Find("[data-incoming-expanded] [data-inline-error]").TextContent, Does.Contain("Zpráva už neexistuje, mohla být smazána."));
    }

    [Test]
    public void Expand_AMessageWithoutText_SaysSo_AndPointsToTheMailbox()
    {
        var message = Received("Jen příloha", DateTime.UtcNow);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        _apiClient.InboxDetails[message.Id] = new InboxMessageDetailResponse
        {
            Id = message.Id, FromAddress = message.FromAddress, IsRead = true, CanReply = true, ReplyAddress = message.FromAddress, TextBody = string.Empty,
        };
        var cut = RenderEmailsTab();

        Expand(cut);

        Assert.That(cut.Find("[data-incoming-text-empty]").TextContent, Does.Contain("Zpráva nemá žádný text."));
        Assert.That(cut.FindAll("[data-incoming-text]"), Is.Empty);
    }

    [Test]
    public void Expand_OfAnUnreadMessage_MarksItRead_AsOpeningItInTheMailboxDoes()
    {
        var message = Received("Dotaz", DateTime.UtcNow, isRead: false);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        var cut = RenderEmailsTab();
        Assert.That(cut.Find("[data-conversation-entry]").TextContent, Does.Contain("Nepřečteno"));

        Expand(cut);

        Assert.That(_apiClient.InboxUpdates, Has.Count.EqualTo(1));
        Assert.That(_apiClient.InboxUpdates[0].EmailId, Is.EqualTo(message.Id));
        Assert.That(_apiClient.InboxUpdates[0].Request.IsRead, Is.True);
        Assert.That(cut.Find("[data-conversation-entry]").TextContent, Does.Not.Contain("Nepřečteno"));
        Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>().Any(a => a.Force), Is.True, "the unread count of the menu is fetched again");
    }

    [Test]
    public void Expand_OfAReadMessage_ChangesNothingInTheMailbox()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow, isRead: true) };
        var cut = RenderEmailsTab();

        Expand(cut);

        Assert.That(_apiClient.InboxUpdates, Is.Empty);
        Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>(), Is.Empty);
    }

    [Test]
    public void Expand_WhenMarkingItReadFails_StillShowsTheText_AndTheMessageStaysUnread()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow, isRead: false) };
        _apiClient.InboxUpdateFailure = new HttpRequestException("offline");
        var cut = RenderEmailsTab();

        Expand(cut);

        Assert.That(cut.Find("[data-incoming-text]").TextContent, Does.Contain("Celý text zprávy Dotaz."));
        Assert.That(cut.Find("[data-conversation-entry]").TextContent, Does.Contain("Nepřečteno"), "it is still unread in the mailbox");
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty, "not worth a message");
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void Expand_TwoMessages_OpenIndependently()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse>
        {
            Received("První", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc)),
            Received("Druhý", new DateTime(2025, 6, 17, 8, 0, 0, DateTimeKind.Utc)),
        };
        var cut = RenderEmailsTab();

        Expand(cut, 1);

        Assert.That(cut.FindAll("[data-incoming-text]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-incoming-text]").TextContent, Does.Contain("Druhý"));
        Assert.That(cut.FindAll("[data-conversation-entry]")[0].QuerySelector("[data-incoming-expanded]"), Is.Null);
    }

    // ============================================================
    // THE ANSWER IN PLACE (B-292, B-282)
    // ============================================================

    private static void Reply(IRenderedComponent<ApplicationDetailPage> cut, string text)
    {
        cut.Find("[data-inbox-reply] textarea").Input(text);
        cut.Find("[data-inbox-reply-send]").Click();
    }

    [Test]
    public void Expand_OffersTheReplyForm_WithTheAddressItGoesTo()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow, fromAddress: "jana@example.com") };
        var cut = RenderEmailsTab();
        Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty, "the form comes with the text, not before");

        Expand(cut);

        var form = cut.Find("[data-incoming-expanded] [data-inbox-reply]");
        Assert.That(form.QuerySelector("h3")!.TextContent.Trim(), Is.EqualTo("Odpovědět"), "under the h2 of the tab");
        Assert.That(form.QuerySelector("[data-inbox-reply-address]")!.TextContent, Is.EqualTo("jana@example.com"));
        Assert.That(form.QuerySelector("[data-inbox-reply-send]"), Is.Not.Null);
    }

    [Test]
    public void Expand_OfAnAutomaticMessage_HasNoReply()
    {
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Out of office", DateTime.UtcNow, isAutomatic: true) };
        var cut = RenderEmailsTab();

        Expand(cut);

        Assert.That(cut.Find("[data-incoming-text]"), Is.Not.Null, "it can be read");
        Assert.That(cut.Find("[data-inbox-reply-disabled]").TextContent, Does.Contain("Na automatickou zprávu nejde odpovědět."));
        Assert.That(cut.FindAll("[data-inbox-reply-send]"), Is.Empty);
        Assert.That(cut.FindAll("[data-inbox-reply] textarea"), Is.Empty);
    }

    [Test]
    public void Expand_ShowsTheAnswersAlreadySent()
    {
        var message = Received("Dotaz", DateTime.UtcNow);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        _apiClient.InboxDetails[message.Id] = new InboxMessageDetailResponse
        {
            Id = message.Id, FromAddress = message.FromAddress, IsRead = true, CanReply = true, ReplyAddress = message.FromAddress, TextBody = "Dotaz.",
            Replies = [new InboxSentReplyResponse { Id = Guid.NewGuid(), SentAt = new DateTime(2025, 6, 19, 8, 0, 0, DateTimeKind.Utc), Recipient = message.FromAddress, Subject = "Re: Dotaz", Body = "Dobrý den, bezlepkové jídlo zajistíme." }],
        };
        var cut = RenderEmailsTab();

        Expand(cut);

        var reply = cut.Find("[data-incoming-expanded] [data-inbox-replies] [data-inbox-reply-item]");
        Assert.That(reply.QuerySelector("[data-inbox-reply-body]")!.TextContent, Is.EqualTo("Dobrý den, bezlepkové jídlo zajistíme."));
        Assert.That(reply.QuerySelector("[data-inbox-reply-recipient]")!.TextContent, Is.EqualTo(message.FromAddress));
        // Inside the card of the tab (its h2 "E-maily k přihlášce"): the replies and the form are no cards of their own and have h3s.
        var panel = cut.Find("[data-incoming-expanded]");
        Assert.That(panel.QuerySelectorAll("h2"), Is.Empty);
        Assert.That(panel.QuerySelectorAll("h3").Select(h => h.TextContent), Is.EqualTo(new[] { "Odeslané odpovědi", "Odpovědět" }));
    }

    [Test]
    public void Reply_IsSentToTheMailboxEndpoint_AndTheFormSaysWhereItWent()
    {
        var message = Received("Dotaz", DateTime.UtcNow, fromAddress: "jana@example.com");
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        var cut = RenderEmailsTab();
        Expand(cut);

        Reply(cut, "Dobrý den, bezlepkové jídlo zajistíme.");

        Assert.That(_replyClient.Sent, Has.Count.EqualTo(1));
        Assert.That(_replyClient.Sent[0].OrganizerId, Is.EqualTo(TestOrganizerId));
        Assert.That(_replyClient.Sent[0].EmailId, Is.EqualTo(message.Id));
        Assert.That(_replyClient.Sent[0].Body, Is.EqualTo("Dobrý den, bezlepkové jídlo zajistíme."));
        Assert.That(cut.Find("[data-inbox-reply-sent]").TextContent, Does.Contain("Odpověď byla odeslána na adresu matka@rodic.test."));
    }

    [Test]
    public void Reply_RefreshesTheConversation_SoTheAnswerShowsInTheTimeLineAndUnderTheMessage()
    {
        var message = Received("Dotaz", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc), fromAddress: "jana@example.com");
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        var cut = RenderEmailsTab();
        Expand(cut);
        Assert.That(cut.FindAll("[data-inbox-replies]"), Is.Empty);
        var historyCalls = _apiClient.EmailLogsCallCount;
        var inboxCalls = _apiClient.InboxCalls.Count;
        var detailCalls = _apiClient.InboxDetailCalls.Count;

        // What the server knows after the answer: the sent e-mail in the history of the application and the answer under the message.
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse>
        {
            Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)),
            Sent("Re: Dotaz", new DateTime(2025, 6, 19, 8, 0, 0, DateTimeKind.Utc), ApplicationEmailType.Custom, "organizer@example.com"),
        };
        _apiClient.InboxDetails[message.Id] = new InboxMessageDetailResponse
        {
            Id = message.Id, FromAddress = message.FromAddress, IsRead = true, CanReply = true, ReplyAddress = message.FromAddress, TextBody = "Dotaz.",
            Replies = [new InboxSentReplyResponse { Id = Guid.NewGuid(), SentAt = new DateTime(2025, 6, 19, 8, 0, 0, DateTimeKind.Utc), Recipient = "jana@example.com", Subject = "Re: Dotaz", Body = "Zajistíme." }],
        };
        Reply(cut, "Zajistíme.");

        Assert.That(_apiClient.EmailLogsCallCount, Is.EqualTo(historyCalls + 1), "the history is read again");
        Assert.That(_apiClient.InboxCalls.Count, Is.GreaterThan(inboxCalls), "and the mailbox");
        Assert.That(_apiClient.InboxDetailCalls.Count, Is.EqualTo(detailCalls + 1), "and the e-mail itself");
        Assert.That(EntrySubjects(cut), Does.Contain("Re: Dotaz"));
        Assert.That(cut.Find("[data-incoming-expanded] [data-inbox-reply-item] [data-inbox-reply-body]").TextContent, Is.EqualTo("Zajistíme."));
        Assert.That(cut.Find("[data-inbox-reply-sent]"), Is.Not.Null, "the confirmation of the form stays: the tab did not reload under it");
        Assert.That(cut.FindAll("[role='status'][aria-busy='true']"), Is.Empty, "no skeleton replaced the tab");
        Assert.That(cut.Find("[data-incoming-text]"), Is.Not.Null, "the message stays open");
    }

    [Test]
    public void Reply_WhenTheRefreshFails_KeepsWhatWasShown_AndSaysNothingMore()
    {
        var message = Received("Dotaz", DateTime.UtcNow);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        var cut = RenderEmailsTab();
        Expand(cut);
        var subjects = EntrySubjects(cut);

        _apiClient.EmailLogsFailure = new HttpRequestException("offline");
        _apiClient.InboxDetailFailure = new HttpRequestException("offline");
        Reply(cut, "Zajistíme.");

        Assert.That(cut.Find("[data-inbox-reply-sent]"), Is.Not.Null);
        Assert.That(EntrySubjects(cut), Is.EqualTo(subjects));
        Assert.That(cut.Find("[data-incoming-text]"), Is.Not.Null);
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void Reply_Failure_ShowsTheError_AndRefreshesNothing()
    {
        var message = Received("Dotaz", DateTime.UtcNow);
        _apiClient.InboxResult = new List<InboxListItemResponse> { message };
        var cut = RenderEmailsTab();
        Expand(cut);
        _replyClient.Outcome = new InboxReplyOutcome(null, "Odpověď se nepodařilo odeslat.");
        var historyCalls = _apiClient.EmailLogsCallCount;

        Reply(cut, "Zajistíme.");

        Assert.That(cut.Find("[data-inbox-reply-error]").TextContent, Does.Contain("Odpověď se nepodařilo odeslat."));
        Assert.That(_apiClient.EmailLogsCallCount, Is.EqualTo(historyCalls));
    }

    // ============================================================
    // THE ADMIN READS NO MAILBOX (D-098)
    // ============================================================

    [Test]
    public void Admin_SeesNoReceivedEmails_NoPreview_NoText_AndNoReply_AndAsksForNone()
    {
        // The admin has no OrganizerId: the tab never asks for the mailbox, so there is nothing to preview, expand or answer, and no way to
        // request the content of a message (the endpoints refuse him as well, which the authorization matrix of the API proves).
        _authState.Value = _authState.Value with { OrganizerId = null, Role = "Admin" };
        _apiClient.InboxResult = new List<InboxListItemResponse> { Received("Dotaz", DateTime.UtcNow, preview: "Důvěrný text zprávy") };
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Potvrzení přihlášky", DateTime.UtcNow) };
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Potvrzení přihlášky" }));
        Assert.That(cut.FindAll("[data-conversation-entry][data-direction='incoming']"), Is.Empty);
        Assert.That(cut.FindAll("[data-incoming-preview], [data-expand-text], [data-incoming-expanded], [data-inbox-reply]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Důvěrný text zprávy"));
        Assert.That(_apiClient.InboxCalls, Is.Empty);
        Assert.That(_apiClient.InboxDetailCalls, Is.Empty);
        Assert.That(_apiClient.InboxUpdates, Is.Empty);
        Assert.That(_replyClient.Sent, Is.Empty);
    }

    // ============================================================
    // WITHOUT A MAILBOX
    // ============================================================

    [Test]
    public void EmailsTab_WithoutAnOrganizer_ShowsTheSentEmailsAndDoesNotAskForAMailbox()
    {
        // The admin has no mailbox and the API refuses him it (D-098); his UI never gets here, but the tab must not fail for it.
        _authState.Value = _authState.Value with { OrganizerId = null };
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Potvrzení přihlášky", DateTime.UtcNow) };
        var cut = RenderEmailsTab();

        Assert.That(_apiClient.InboxCalls, Is.Empty);
        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Potvrzení přihlášky" }));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }
}
