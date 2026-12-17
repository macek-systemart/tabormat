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
/// E-maily (ApplicationEmailLogTab): the mail about the application by conversations, the newest first; a conversation says what it is about and what became of the sent e-mails (with what the e-mail
/// worker reported), and opens to its messages and the reply form, the same component as in the mailbox (B-292, D-103). What the conversation itself does is in MailThreadConversationTests.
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
        EmailDeliveryStatus delivery = EmailDeliveryStatus.Unknown,
        Guid? threadId = null) => new()
    {
        Id = Guid.NewGuid(),
        Subject = subject,
        BodyPreview = subject,
        BodyText = $"Text e-mailu {subject}.",
        IsBodyStored = true,
        ThreadId = threadId ?? Guid.NewGuid(),
        EmailType = type,
        SentAt = sentAt,
        SentByUserName = sentBy,
        DeliveryStatus = delivery,
    };

    private MailThreadMessageResponse Received(
        string subject,
        DateTime receivedAt,
        string fromAddress = "rodic@example.com",
        string fromName = "",
        bool isRead = true,
        bool isArchived = false,
        bool isAutomatic = false,
        int attachments = 0,
        string? text = null,
        Guid? threadId = null)
    {
        var message = new MailThreadMessageResponse
        {
            Id = Guid.NewGuid(),
            Direction = MailDirection.Received,
            Subject = subject,
            TextBody = text ?? $"Celý text zprávy {subject}.",
            IsTextStored = true,
            At = receivedAt,
            FromAddress = fromAddress,
            FromName = fromName,
            IsRead = isRead,
            IsArchived = isArchived,
            IsAutomatic = isAutomatic,
            CanReply = !isAutomatic,
            ReplyAddress = fromAddress,
            SenderVerification = SenderVerificationStatus.Verified,
            Attachments = [.. Enumerable.Range(0, attachments).Select(i => new MailThreadAttachmentResponse { Id = Guid.NewGuid(), FileName = $"priloha-{i}.pdf", ContentType = "application/pdf", Size = 2048 })],
            ApplicationId = TestApplicationId,
        };
        _apiClient.MailMessages.Add((threadId ?? Guid.NewGuid(), message));
        return message;
    }

    private static IReadOnlyList<string> EntrySubjects(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.FindAll("[data-conversation-entry] [data-conversation-subject]").Select(e => e.TextContent.Trim()).ToList();

    private static void Open(IRenderedComponent<ApplicationDetailPage> cut, int index = 0) => cut.FindAll("[data-conversation-toggle]")[index].Click();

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
    [TestCase("conversations")]
    public void EmailsTab_ShowsLoadingSkeleton_WhileEitherHalfLoads(string slowHalf)
    {
        var gate = new TaskCompletionSource();
        if (slowHalf == "history") _apiClient.EmailLogsGate = gate; else _apiClient.ThreadsGate = gate;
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
        Assert.That(_apiClient.ThreadsCalls, Is.Empty);

        cut.FindAll("button").First(b => b.TextContent.Contains("E-maily")).Click();

        Assert.That(cut.Markup, Does.Contain("Lazy loaded email"));
    }

    // ============================================================
    // THE LIST OF CONVERSATIONS
    // ============================================================

    [Test]
    public void EmailsTab_ListsConversations_SentAndReceived_NewestFirst()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse>
        {
            Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)),
            Sent("Pokyny k odjezdu", new DateTime(2025, 6, 17, 10, 0, 0, DateTimeKind.Utc), ApplicationEmailType.Custom, "organizer@example.com"),
        };
        Received("Dotaz na stravu", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc));
        Received("Poděkování", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc));
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Poděkování", "Pokyny k odjezdu", "Dotaz na stravu", "Přihláška přijata" }));
        Assert.That(cut.Find("[data-conversations]").TagName, Is.EqualTo("OL"), "a time line is an ordered list");
        Assert.That(cut.FindAll("[data-conversation-toggle]").All(b => b.GetAttribute("aria-expanded") == "false"), Is.True);
        Assert.That(cut.FindAll("[data-thread-message]"), Is.Empty);
    }

    // The e-mail of the platform, the parent's answer to it and the organizer's answer are one conversation: one line, every text once.
    [Test]
    public void EmailsTab_AnsweredEmail_IsOneConversation_WithEveryMessageOnce()
    {
        var thread = Guid.NewGuid();
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse>
        {
            Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc), threadId: thread),
            // The answer from the mailbox is in the history of the application too.
            Sent("Re: Přihláška přijata", new DateTime(2025, 6, 17, 10, 0, 0, DateTimeKind.Utc), ApplicationEmailType.Custom, "organizer@example.com", threadId: thread),
        };
        Received("Re: Přihláška přijata", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc), threadId: thread);
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Přihláška přijata" }), "the subject the conversation began with");
        Assert.That(cut.Find("[data-conversation-count]").TextContent, Is.EqualTo("3 zprávy"));

        Open(cut);

        Assert.That(cut.FindAll("[data-thread-message]").Select(m => m.GetAttribute("data-direction")), Is.EqualTo(new[] { "outgoing", "incoming", "outgoing" }));
        Assert.That(cut.FindAll("[data-inbox-text]").Select(t => t.TextContent), Is.EqualTo(new[] { "Text e-mailu Re: Přihláška přijata." }), "the newest is open");
    }

    [Test]
    public void EmailsTab_AsksForTheConversationsOfTheApplication_Once()
    {
        RenderEmailsTab();

        Assert.That(_apiClient.ThreadsCalls, Is.EqualTo(new[] { (TestApplicationId, (int?)1, (int?)100) }));
        Assert.That(_apiClient.EmailLogsCallCount, Is.EqualTo(1));
    }

    [Test]
    public void EmailsTab_ArchivedConversation_StaysInTheListMarkedAsArchived()
    {
        Received("Nový dotaz", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc));
        Received("Starý dotaz", new DateTime(2025, 6, 10, 8, 0, 0, DateTimeKind.Utc), isArchived: true);
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Nový dotaz", "Starý dotaz" }));
        Assert.That(cut.FindAll("[data-conversation-entry]")[1].TextContent, Does.Contain("Archivováno"));
        Assert.That(cut.FindAll("[data-conversation-entry]")[0].TextContent, Does.Not.Contain("Archivováno"));
    }

    [Test]
    public void EmailsTab_MoreConversationsThanOnePage_LoadsThemAll()
    {
        for (var i = 0; i < 150; i++)
        {
            Received($"Zpráva {i}", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
        }

        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-conversation-entry]"), Has.Count.EqualTo(150));
        Assert.That(_apiClient.ThreadsCalls.Select(c => c.Page), Is.EqualTo(new int?[] { 1, 2 }));
    }

    [Test]
    public void EmailsTab_Conversation_SaysWithWhomItIs_WhatIsUnread_AndThatItHasAttachments()
    {
        var message = Received("Potvrzení od lékaře", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc), fromAddress: "jana@example.com", fromName: "Jana Nováková", isRead: false, attachments: 2);
        var cut = RenderEmailsTab();

        var entry = cut.Find("[data-conversation-entry]");
        Assert.That(entry.QuerySelector("[data-conversation-with]")!.TextContent, Is.EqualTo("S kým: Jana Nováková"));
        // Received times are UTC instants shown in Prague time (summer: UTC+2).
        Assert.That(entry.TextContent, Does.Contain("16.06.2025 10:00"));
        Assert.That(entry.QuerySelector("[data-conversation-unread]")!.TextContent.Trim(), Is.EqualTo("1 nepřečtená"));
        Assert.That(entry.GetAttribute("data-unread"), Is.EqualTo("true"));
        Assert.That(entry.QuerySelector("[data-conversation-attachments]")!.TextContent, Does.Contain("S přílohami"));

        Open(cut);

        var link = cut.Find("[data-thread-message][data-direction='incoming'] a[data-open-in-inbox]");
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/inbox/{message.Id}"));
        Assert.That(link.TextContent, Does.Contain("Otevřít v Poště"));
        Assert.That(cut.FindAll("[data-thread-message] [data-inbox-attachment]"), Has.Count.EqualTo(2), "the attachments are at their message and can be saved from here");
    }

    [Test]
    public void EmailsTab_ReceivedMessage_ReadWithoutNameOrAttachments_ShowsOnlyTheAddress()
    {
        Received("", DateTime.UtcNow, fromAddress: "rodic@example.com");
        var cut = RenderEmailsTab();

        var entry = cut.Find("[data-conversation-entry]");
        Assert.That(entry.QuerySelector("[data-conversation-with]")!.TextContent, Is.EqualTo("S kým: rodic@example.com"));
        Assert.That(entry.TextContent, Does.Contain("(bez předmětu)"));
        Assert.That(entry.QuerySelector("[data-conversation-unread], [data-conversation-attachments]"), Is.Null);
    }

    [Test]
    public void EmailsTab_ReceivedAutomaticMessage_IsMarked()
    {
        Received("Out of office", DateTime.UtcNow, isAutomatic: true);
        var cut = RenderEmailsTab();

        Assert.That(cut.Find("[data-conversation-entry]").TextContent, Does.Contain("Automatická zpráva"));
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
        Assert.That(cut.FindAll("[data-conversation-entry]"), Has.Count.EqualTo(2));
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

        Open(cut);

        Assert.That(cut.Find("[data-thread-message-sender]").TextContent, Is.EqualTo("Systém"));
    }

    [Test]
    public void EmailsTab_ShowsUserName_WhenProvided()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Test", DateTime.UtcNow, ApplicationEmailType.Custom, "admin@tabormat.cz") };
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-thread-message-sender]").TextContent, Is.EqualTo("admin@tabormat.cz"));
    }

    [Test]
    public void EmailsTab_ASentEmail_OpensToTheTextTheParentGot_AndHasNoReply()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Potvrzení přihlášky", DateTime.UtcNow) };
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo("Text e-mailu Potvrzení přihlášky."));
        Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty, "there is no message of the parent to answer");
    }

    // An e-mail from before 1.1.0 has no text: it says so, instead of looking empty.
    [Test]
    public void EmailsTab_ASentEmailWithoutAStoredText_SaysSo()
    {
        var old = Sent("Starý e-mail", DateTime.UtcNow);
        old.BodyText = null;
        old.IsBodyStored = false;
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { old };
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-thread-message-not-stored]").TextContent, Does.Contain("Text tohoto e-mailu není uložený."));
    }

    [Test]
    public void EmailsTab_TheFilesOfASentEmail_AreNamed()
    {
        var invoice = Sent("Faktura", DateTime.UtcNow, ApplicationEmailType.Invoice);
        invoice.AttachmentNames = ["faktura-1.pdf"];
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { invoice };
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-thread-message-sent-files] li").TextContent, Does.Contain("faktura-1.pdf"));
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
        // UX review E3: the preview says "Odchozí", so the state of delivery is the only "Odesláno" in the row.
        Assert.That(entry.QuerySelector("[data-conversation-preview]")!.TextContent, Does.StartWith("Odchozí: "));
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

    // A conversation whose last e-mail went out fine may still have one that did not: that is the one the organizer has to know about.
    [Test]
    public void EmailsTab_AConversationWithAFailedEmail_SaysSo_EvenWhenANewerOneWent()
    {
        var thread = Guid.NewGuid();
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse>
        {
            Sent("První", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc), delivery: EmailDeliveryStatus.Failed, threadId: thread),
            Sent("Druhý", new DateTime(2025, 6, 16, 10, 0, 0, DateTimeKind.Utc), delivery: EmailDeliveryStatus.Sent, threadId: thread),
        };
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-conversation-entry] [data-delivery-status]").Select(b => b.GetAttribute("data-delivery-status")), Is.EqualTo(new[] { "Failed" }));
    }

    [Test]
    public void EmailsTab_ReceivedMessage_HasNoDeliveryStatus()
    {
        Received("Dotaz", DateTime.UtcNow);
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
    public void EmailsTab_ConversationsFail_AndNothingWasSent_ShowsTheErrorNotAnEmptyTab()
    {
        _apiClient.ThreadsFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Assert.That(cut.Markup, Does.Not.Contain("Žádné e-maily"));
        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Přijaté e-maily se nepodařilo načíst."));
    }

    [Test]
    public void EmailsTab_ConversationsFail_KeepsTheSentEmails_WithTheirTexts_AndSaysWhatIsMissing_RetryLoadsAgain()
    {
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Potvrzení přihlášky", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        _apiClient.ThreadsFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        Received("Dotaz", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc));
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Potvrzení přihlášky" }));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty, "the sent e-mails are not hidden by the failure of the other half");
        var inline = cut.Find("[data-inline-error]");
        Assert.That(inline.TextContent, Does.Contain("Přijaté e-maily se nepodařilo načíst."));
        Assert.That(inline.GetAttribute("role"), Is.EqualTo("alert"));
        Open(cut);
        Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo("Text e-mailu Potvrzení přihlášky."));
        Assert.That(_apiClient.ThreadReads, Is.Empty, "the conversation is put together from the history");

        _apiClient.ThreadsFailure = null;
        cut.Find("[data-inline-retry]").Click();

        cut.WaitForAssertion(() => Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Dotaz", "Potvrzení přihlášky" })));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }

    [Test]
    public void EmailsTab_ConversationsFailOnALaterPage_DropsTheHalfThatCame()
    {
        // A half of the conversations under the error would read as all of them.
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Odeslaný", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        for (var i = 0; i < 150; i++)
        {
            Received($"Zpráva {i}", DateTime.UtcNow);
        }

        _apiClient.ThreadsFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        _apiClient.ThreadsFailureFromPage = 2;
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Odeslaný" }));
        Assert.That(cut.Find("[data-inline-error]").TextContent, Does.Contain("Přijaté e-maily se nepodařilo načíst."));
    }

    [Test]
    public void EmailsTab_HistoryFails_KeepsTheConversations_AndSaysWhatIsMissing()
    {
        _apiClient.EmailLogsFailure = new HttpRequestException("offline");
        Received("Dotaz", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc));
        var cut = RenderEmailsTab();

        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Dotaz" }));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        Assert.That(cut.Find("[data-inline-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void EmailsTab_BothFail_ShowsOneError()
    {
        _apiClient.EmailLogsFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        _apiClient.ThreadsFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-conversation-entry]"), Is.Empty);
    }

    // ============================================================
    // THE PREVIEW AND THE WHOLE TEXT (B-292)
    // ============================================================

    [Test]
    public void Conversation_ShowsThePreviewOfItsLastMessage_AndAnEmptyOneShowsNoLine()
    {
        Received("Dotaz na stravu", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc), text: "Dobrý den, má syn bezlepkovou dietu.");
        Received("Bez textu", new DateTime(2025, 6, 17, 8, 0, 0, DateTimeKind.Utc), text: string.Empty);
        var cut = RenderEmailsTab();

        var entries = cut.FindAll("[data-conversation-entry]");
        Assert.That(entries[0].QuerySelector("[data-conversation-preview]")!.TextContent.Trim(), Is.EqualTo("Dobrý den, má syn bezlepkovou dietu."));
        Assert.That(entries[1].QuerySelector("[data-conversation-preview]"), Is.Null, "nothing to show, no empty line");
        Assert.That(_apiClient.InboxDetailCalls, Is.Empty, "the preview needs no request of its own");
        Assert.That(_apiClient.ThreadReads, Is.Empty);
    }

    [TestCase(false, "[data-conversation-preview]")]
    [TestCase(true, "[data-inbox-text]")]
    public void TheTextOfAMessage_IsPlainText_NeverMarkup(bool open, string selector)
    {
        const string hostile = "<b>tučně</b> <img src=x onerror=alert(1)> <script>alert(1)</script>";
        Received("Dotaz", DateTime.UtcNow, text: hostile);
        var cut = RenderEmailsTab();
        if (open)
        {
            Open(cut);
        }

        var text = cut.Find(selector);
        Assert.That(text.TextContent.Trim(), Is.EqualTo(hostile));
        Assert.That(text.QuerySelector("b, img, script"), Is.Null);
    }

    [Test]
    public void Open_ShowsTheWholeText_InPlaceOfThePreview_AndTogglesBack()
    {
        Received("Dotaz na stravu", DateTime.UtcNow, text: "Dobrý den,\nmá syn bezlepkovou dietu.\nDěkuji, Jana");
        var cut = RenderEmailsTab();
        var button = cut.Find("[data-conversation-toggle]");
        Assert.That(button.GetAttribute("aria-expanded"), Is.EqualTo("false"));

        button.Click();

        Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo("Dobrý den,\nmá syn bezlepkovou dietu.\nDěkuji, Jana"));
        Assert.That(cut.FindAll("[data-conversation-preview]"), Is.Empty, "the whole text replaces the start of it");
        button = cut.Find("[data-conversation-toggle]");
        Assert.That(button.GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(cut.Find($"#{button.GetAttribute("aria-controls")}"), Is.Not.Null, "the button names the region it opens");

        button.Click();

        Assert.That(cut.FindAll("[data-conversation-panel]"), Is.Empty);
        Assert.That(cut.FindAll("[data-conversation-preview]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-conversation-toggle]").GetAttribute("aria-expanded"), Is.EqualTo("false"));
    }

    [Test]
    public void Open_Failure_SaysSo_AndRetryLoadsTheConversation()
    {
        Received("Dotaz", DateTime.UtcNow);
        _apiClient.ThreadFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderEmailsTab();

        Open(cut);

        var panel = cut.Find("[data-conversation-panel]");
        Assert.That(panel.QuerySelector("[data-inline-error]")!.TextContent, Does.Contain("Konverzaci se nepodařilo načíst."));
        Assert.That(panel.QuerySelector("[data-inbox-reply]"), Is.Null, "no form for a conversation that did not load");
        Assert.That(cut.FindAll("[data-conversation-entry]"), Has.Count.EqualTo(1), "the list stays");

        _apiClient.ThreadFailure = null;
        cut.Find("[data-conversation-panel] [data-inline-retry]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-inbox-text]").TextContent, Does.Contain("Celý text zprávy Dotaz.")));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }

    [Test]
    public void Open_NetworkFailure_SaysTheConnection()
    {
        Received("Dotaz", DateTime.UtcNow);
        _apiClient.ThreadFailure = new HttpRequestException("offline");
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-conversation-panel] [data-inline-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // The e-mail was deleted from the mailbox after the conversation was read: its text is here already, what needs the mailbox says why it is not.
    [Test]
    public void Open_OfAMessageThatIsGone_SaysItWasDeleted()
    {
        Received("Dotaz", DateTime.UtcNow);
        _apiClient.InboxDetailFailure = new ApiException("Not Found", 404, "{\"error\":\"Zpráva nebyla nalezena.\"}", null!, null!);
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-conversation-panel] [data-inline-error]").TextContent, Does.Contain("Zpráva už neexistuje, mohla být smazána."));
    }

    [Test]
    public void Open_AMessageWithoutText_SaysSo()
    {
        Received("Jen příloha", DateTime.UtcNow, text: string.Empty);
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-inbox-text-empty]").TextContent, Does.Contain("Zpráva nemá žádný text."));
        Assert.That(cut.FindAll("[data-inbox-text]"), Is.Empty);
    }

    [Test]
    public void Open_OfAnUnreadMessage_MarksItRead_AsOpeningItInTheMailboxDoes()
    {
        var message = Received("Dotaz", DateTime.UtcNow, isRead: false);
        var cut = RenderEmailsTab();
        Assert.That(cut.FindAll("[data-conversation-unread]"), Has.Count.EqualTo(1));
        Assert.That(_apiClient.InboxUpdates, Is.Empty, "coming to the tab reads nothing");

        Open(cut);

        Assert.That(_apiClient.InboxUpdates, Has.Count.EqualTo(1));
        Assert.That(_apiClient.InboxUpdates[0].EmailId, Is.EqualTo(message.Id));
        Assert.That(_apiClient.InboxUpdates[0].Request.IsRead, Is.True);
        Assert.That(cut.FindAll("[data-conversation-unread], [data-thread-message-unread]"), Is.Empty);
        Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>().Any(a => a.Force), Is.True, "the unread count of the menu is fetched again");
    }

    [Test]
    public void Open_OfAReadMessage_ChangesNothingInTheMailbox()
    {
        Received("Dotaz", DateTime.UtcNow, isRead: true);
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(_apiClient.InboxUpdates, Is.Empty);
        Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>(), Is.Empty);
    }

    [Test]
    public void Open_WhenMarkingItReadFails_StillShowsTheText_AndTheMessageStaysUnread()
    {
        Received("Dotaz", DateTime.UtcNow, isRead: false);
        _apiClient.InboxUpdateFailure = new HttpRequestException("offline");
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-inbox-text]").TextContent, Does.Contain("Celý text zprávy Dotaz."));
        Assert.That(cut.FindAll("[data-conversation-unread]"), Has.Count.EqualTo(1), "it is still unread in the mailbox");
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty, "not worth a message");
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void Open_TwoConversations_OpenIndependently()
    {
        Received("První", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc));
        Received("Druhý", new DateTime(2025, 6, 17, 8, 0, 0, DateTimeKind.Utc));
        var cut = RenderEmailsTab();

        Open(cut, 1);

        Assert.That(cut.Find("[data-inbox-text]").TextContent, Does.Contain("Druhý"));
        Assert.That(cut.FindAll("[data-conversation-entry]")[0].QuerySelector("[data-conversation-panel]"), Is.Null);

        Open(cut, 0);

        Assert.That(cut.FindAll("[data-conversation-panel]"), Has.Count.EqualTo(2));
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
    public void Open_OffersTheReplyForm_WithTheAddressItGoesTo()
    {
        Received("Dotaz", DateTime.UtcNow, fromAddress: "jana@example.com");
        var cut = RenderEmailsTab();
        Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty, "the form comes with the text, not before");

        Open(cut);

        var form = cut.Find("[data-conversation-panel] [data-inbox-reply]");
        Assert.That(form.QuerySelector("h4")!.TextContent.Trim(), Is.EqualTo("Odpovědět"), "under the heading of the conversation");
        Assert.That(form.QuerySelector("[data-inbox-reply-address]")!.TextContent, Is.EqualTo("jana@example.com"));
        Assert.That(form.QuerySelector("[data-inbox-reply-send]"), Is.Not.Null);
    }

    [Test]
    public void Open_OfAnAutomaticMessage_HasNoReply()
    {
        Received("Out of office", DateTime.UtcNow, isAutomatic: true);
        var cut = RenderEmailsTab();

        Open(cut);

        Assert.That(cut.Find("[data-inbox-text]"), Is.Not.Null, "it can be read");
        Assert.That(cut.Find("[data-inbox-reply-disabled]").TextContent, Does.Contain("Na automatickou zprávu nejde odpovědět."));
        Assert.That(cut.FindAll("[data-inbox-reply-send]"), Is.Empty);
        Assert.That(cut.FindAll("[data-inbox-reply] textarea"), Is.Empty);
    }

    // The headings of an open conversation: the h2 of the tab, level 3 the conversation, level 4 its messages and the reply.
    [Test]
    public void Open_TheHeadingsGoDownByOne()
    {
        Received("Dotaz", DateTime.UtcNow);
        var cut = RenderEmailsTab();

        Open(cut);

        var entry = cut.Find("[data-conversation-entry]");
        Assert.That(entry.QuerySelector("[role='heading']")!.GetAttribute("aria-level"), Is.EqualTo("3"));
        Assert.That(entry.QuerySelectorAll("[data-conversation-panel] [role='heading']").Select(h => h.GetAttribute("aria-level")), Is.All.EqualTo("4"));
        Assert.That(entry.QuerySelectorAll("h1, h2, h3"), Is.Empty);
    }

    [Test]
    public void Reply_IsSentToTheMailboxEndpoint_AndTheFormSaysWhereItWent()
    {
        var message = Received("Dotaz", DateTime.UtcNow, fromAddress: "jana@example.com");
        var cut = RenderEmailsTab();
        Open(cut);

        Reply(cut, "Dobrý den, bezlepkové jídlo zajistíme.");

        Assert.That(_replyClient.Sent, Has.Count.EqualTo(1));
        Assert.That(_replyClient.Sent[0].OrganizerId, Is.EqualTo(TestOrganizerId));
        Assert.That(_replyClient.Sent[0].EmailId, Is.EqualTo(message.Id));
        Assert.That(_replyClient.Sent[0].Body, Is.EqualTo("Dobrý den, bezlepkové jídlo zajistíme."));
        Assert.That(cut.Find("[data-inbox-reply-sent]").TextContent, Does.Contain("Odpověď byla odeslána na adresu matka@rodic.test."));
    }

    [Test]
    public void Reply_ReadsTheConversationAgain_SoTheAnswerIsItsNewestMessage_AndTheLineFollows()
    {
        var thread = Guid.NewGuid();
        Received("Dotaz", new DateTime(2025, 6, 18, 8, 0, 0, DateTimeKind.Utc), fromAddress: "jana@example.com", threadId: thread);
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        var cut = RenderEmailsTab();
        Open(cut);
        var historyCalls = _apiClient.EmailLogsCallCount;

        // What the server knows after the answer: the sent e-mail in the conversation and in the history of the application.
        _apiClient.EmailLogsResult =
        [
            .. _apiClient.EmailLogsResult,
            Sent("Re: Dotaz", new DateTime(2025, 6, 19, 8, 0, 0, DateTimeKind.Utc), ApplicationEmailType.Custom, "organizer@example.com", EmailDeliveryStatus.Queued, thread),
        ];
        Reply(cut, "Zajistíme.");

        Assert.That(_apiClient.ThreadReads, Is.EqualTo(new[] { thread, thread }), "the conversation is read again");
        Assert.That(_apiClient.EmailLogsCallCount, Is.EqualTo(historyCalls + 1), "and the history, for the delivery");
        Assert.That(cut.FindAll("[data-thread-message]").Select(m => m.GetAttribute("data-expanded")), Is.EqualTo(new[] { "true", "true" }), "the message stays open, the answer opens");
        Assert.That(cut.FindAll("[data-inbox-text]").Select(t => t.TextContent), Is.EqualTo(new[] { "Celý text zprávy Dotaz.", "Text e-mailu Re: Dotaz." }), "each once");
        Assert.That(cut.Find("[data-conversation-count]").TextContent, Is.EqualTo("2 zprávy"));
        Assert.That(cut.FindAll("[data-conversation-entry]")[0].QuerySelector("[data-delivery-status='Queued']"), Is.Not.Null);
        Assert.That(cut.Find("[data-inbox-reply-sent]"), Is.Not.Null, "the confirmation of the form stays: the tab did not reload under it");
        Assert.That(cut.FindAll("[role='status'][aria-busy='true']"), Is.Empty, "no skeleton replaced the tab");
    }

    [Test]
    public void Reply_WhenTheRefreshFails_KeepsWhatWasShown_AndSaysNothingMore()
    {
        Received("Dotaz", DateTime.UtcNow);
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc)) };
        var cut = RenderEmailsTab();
        Open(cut);
        var subjects = EntrySubjects(cut);

        _apiClient.EmailLogsFailure = new HttpRequestException("offline");
        _apiClient.ThreadFailure = new HttpRequestException("offline");
        Reply(cut, "Zajistíme.");

        Assert.That(cut.Find("[data-inbox-reply-sent]"), Is.Not.Null);
        Assert.That(EntrySubjects(cut), Is.EqualTo(subjects));
        Assert.That(cut.Find("[data-inbox-text]"), Is.Not.Null);
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void Reply_Failure_ShowsTheError_AndRefreshesNothing()
    {
        Received("Dotaz", DateTime.UtcNow);
        var cut = RenderEmailsTab();
        Open(cut);
        _replyClient.Outcome = new InboxReplyOutcome(null, "Odpověď se nepodařilo odeslat.");
        var historyCalls = _apiClient.EmailLogsCallCount;

        Reply(cut, "Zajistíme.");

        Assert.That(cut.Find("[data-inbox-reply-error]").TextContent, Does.Contain("Odpověď se nepodařilo odeslat."));
        Assert.That(_apiClient.EmailLogsCallCount, Is.EqualTo(historyCalls));
        Assert.That(_apiClient.ThreadReads, Has.Count.EqualTo(1));
    }

    // ============================================================
    // THE ADMIN READS NO MAILBOX (D-098)
    // ============================================================

    [Test]
    public void Admin_SeesNoReceivedEmails_NoPreview_NoText_AndNoReply_AndAsksForNone()
    {
        // The admin has no OrganizerId: the tab never asks for the conversations, so there is nothing to preview, open or answer, and no way to
        // request the content of a message (the endpoints refuse him as well, which the authorization matrix of the API proves).
        _authState.Value = _authState.Value with { OrganizerId = null, Role = "Admin" };
        Received("Dotaz", DateTime.UtcNow, text: "Důvěrný text zprávy");
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { Sent("Potvrzení přihlášky", DateTime.UtcNow) };
        var cut = RenderEmailsTab();
        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Potvrzení přihlášky" }));

        Open(cut);

        Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo("Text e-mailu Potvrzení přihlášky."), "what the platform sent is about the application");
        Assert.That(cut.FindAll("[data-direction='incoming'], [data-inbox-reply], [data-open-in-inbox]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Důvěrný text zprávy"));
        Assert.That(_apiClient.ThreadsCalls, Is.Empty);
        Assert.That(_apiClient.ThreadReads, Is.Empty);
        Assert.That(_apiClient.InboxDetailCalls, Is.Empty);
        Assert.That(_apiClient.InboxUpdates, Is.Empty);
        Assert.That(_replyClient.Sent, Is.Empty);
    }

    // The history of an application says that the organizer answered; what he wrote is his mail (the API leaves the text out).
    [Test]
    public void Admin_SeesThatTheOrganizerAnswered_NotWhatHeWrote()
    {
        _authState.Value = _authState.Value with { OrganizerId = null, Role = "Admin" };
        var thread = Guid.NewGuid();
        var answer = Sent("Re: Přihláška přijata", new DateTime(2025, 6, 17, 10, 0, 0, DateTimeKind.Utc), ApplicationEmailType.Custom, "organizer@example.com", threadId: thread);
        answer.BodyText = null;
        _apiClient.EmailLogsResult = new List<ApplicationEmailLogResponse> { answer, Sent("Přihláška přijata", new DateTime(2025, 6, 15, 10, 0, 0, DateTimeKind.Utc), threadId: thread) };
        var cut = RenderEmailsTab();
        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Přihláška přijata" }), "one conversation");
        Assert.That(cut.Find("[data-conversation-count]").TextContent, Is.EqualTo("2 zprávy"));

        Open(cut);

        Assert.That(cut.Find("[data-thread-message-hidden]").TextContent, Does.Contain("vidí jen pořadatel"));
        Assert.That(cut.FindAll("[data-thread-message-not-stored]"), Is.Empty);

        cut.FindAll("[data-thread-message-toggle]")[0].Click();
        Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo("Text e-mailu Přihláška přijata."));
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

        Assert.That(_apiClient.ThreadsCalls, Is.Empty);
        Assert.That(EntrySubjects(cut), Is.EqualTo(new[] { "Potvrzení přihlášky" }));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }
}
