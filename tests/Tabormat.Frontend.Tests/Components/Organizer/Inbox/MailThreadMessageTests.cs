using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>One message of a conversation, received or sent: what it says collapsed, what it says open (B-282, B-292, D-103).</summary>
[TestFixture]
public class MailThreadMessageTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.Services.AddSingleton<ITabormatApiClient>(new InboxDetailApiClient());
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        _ctx.Services.AddSingleton<IFileDownloadService>(new FakeFileDownloadService());
        _ctx.Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero)));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<MailThreadMessage> Render(MailThreadMessageResponse message, bool expanded = true, Action<ComponentParameterCollectionBuilder<MailThreadMessage>>? more = null) =>
        _ctx.Render<MailThreadMessage>(p =>
        {
            p.Add(x => x.OrganizerId, InboxDetail.OrganizerId)
                .Add(x => x.Message, message)
                .Add(x => x.ThreadSubject, "Potvrzení od lékaře")
                .Add(x => x.IsExpanded, expanded);
            more?.Invoke(p);
        });

    private static string Text(IRenderedComponent<MailThreadMessage> cut, string selector) => cut.Find(selector).TextContent.Trim();

    private static string[] Headers(IRenderedComponent<MailThreadMessage> cut) => [.. cut.FindAll("[data-inbox-headers] dt").Select(dt => dt.TextContent.Trim())];

    // ===== Collapsed =====

    [Test]
    public void Collapsed_ShowsTheSender_TheTimeOfPrague_AndTheStartOfTheText_AndNothingElse()
    {
        var cut = Render(InboxDetail.Received(), expanded: false);

        var toggle = cut.Find("[data-thread-message-toggle]");
        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-thread-message-sender]"), Is.EqualTo("Jana Nováková"));
            Assert.That(Text(cut, "[data-thread-message-date]"), Is.EqualTo("01.12.2026 15:05"));
            Assert.That(Text(cut, "[data-thread-message-preview]"), Is.EqualTo("Dobrý den, posílám potvrzení od lékaře. Jana"), "one line, whatever the line breaks");
            Assert.That(Text(cut, "[data-thread-message-files]"), Does.EndWith("1 příloha"));
            Assert.That(toggle.GetAttribute("aria-expanded"), Is.EqualTo("false"));
            Assert.That(cut.FindAll("[data-thread-message-body], [data-inbox-text], [data-inbox-attachment]"), Is.Empty);
        });
    }

    [TestCase(1, "1 příloha")]
    [TestCase(2, "2 přílohy")]
    [TestCase(4, "4 přílohy")]
    [TestCase(5, "5 příloh")]
    [TestCase(11, "11 příloh")]
    public void Collapsed_CountsTheAttachments_InCzechPlural_WithoutTheImagesOfTheText(int count, string expected)
    {
        var cut = Render(InboxDetail.Received(m => m.Attachments =
            [.. Enumerable.Range(0, count).Select(i => InboxDetail.Attachment(Guid.NewGuid(), $"{i}.pdf")), InboxDetail.Attachment(InboxDetail.InlineId, "logo.png", inline: true)]), expanded: false);

        Assert.That(Text(cut, "[data-thread-message-files]"), Does.EndWith(expected));
    }

    [Test]
    public void TheDirection_IsInTheMarkup_AndInWordsForAScreenReader()
    {
        var received = Render(InboxDetail.Received(), expanded: false);
        var sent = Render(InboxDetail.Sent(), expanded: false);

        Assert.Multiple(() =>
        {
            Assert.That(received.Find("[data-thread-message]").GetAttribute("data-direction"), Is.EqualTo("incoming"));
            Assert.That(Text(received, "[data-thread-message-toggle]"), Does.Contain("Příchozí zpráva, od:"));
            Assert.That(sent.Find("[data-thread-message]").GetAttribute("data-direction"), Is.EqualTo("outgoing"));
            Assert.That(Text(sent, "[data-thread-message-toggle]"), Does.Contain("Odchozí zpráva, odesílatel:"));
        });
    }

    [Test]
    public void ThePreview_ReadsOnlyTheStartOfALongText()
    {
        var quotation = string.Concat(Enumerable.Repeat("> Kdy přijedete?\n", 5000));

        var cut = Render(InboxDetail.Received(m => m.TextBody = quotation + "Až pod citací."), expanded: false);

        Assert.That(Text(cut, "[data-thread-message-preview]"), Does.StartWith("> Kdy přijedete?").And.Not.Contain("Až pod citací"));
    }

    [Test]
    public void ThePreview_SkipsTheQuotation_AndIsTheQuotationWhenThereIsNothingElse()
    {
        var answer = Render(InboxDetail.Received(m => m.TextBody = "Dne 1. 12. 2026 tábor napsal(a):\n> Kdy přijedete?\n\nV sobotu ráno."), expanded: false);
        var forwarded = Render(InboxDetail.Received(m => m.TextBody = "> Kdy přijedete?"), expanded: false);

        Assert.Multiple(() =>
        {
            Assert.That(Text(answer, "[data-thread-message-preview]"), Is.EqualTo("V sobotu ráno."));
            Assert.That(Text(forwarded, "[data-thread-message-preview]"), Does.Contain("Kdy přijedete?"));
        });
    }

    [TestCase(" ", "Bez textu.")]
    [TestCase(null, "Bez textu.")]
    public void ThePreview_OfAReceivedMessageWithoutText_SaysSo(string? text, string expected)
    {
        var cut = Render(InboxDetail.Received(m => m.TextBody = text!), expanded: false);

        Assert.That(Text(cut, "[data-thread-message-preview]"), Is.EqualTo(expected));
    }

    [Test]
    public void AnUnreadMessage_SaysSo_AndAReadOneDoesNot()
    {
        var unread = Render(InboxDetail.Received(m => m.IsRead = false), expanded: false);
        var read = Render(InboxDetail.Received(), expanded: false);
        var sent = Render(InboxDetail.Sent(), expanded: false);

        Assert.Multiple(() =>
        {
            Assert.That(Text(unread, "[data-thread-message-unread]"), Is.EqualTo("Nepřečteno"));
            Assert.That(read.FindAll("[data-thread-message-unread]"), Is.Empty);
            Assert.That(sent.FindAll("[data-thread-message-unread]"), Is.Empty, "a sent message has nothing to read");
        });
    }

    [Test]
    public void ArchivedAndAutomaticMessages_SaySo()
    {
        var cut = Render(InboxDetail.Received(m => { m.IsArchived = true; m.IsAutomatic = true; }), expanded: false);

        Assert.That(Text(cut, "[data-thread-message-toggle]"), Does.Contain("Archivováno").And.Contain("Automatická zpráva"));
    }

    [Test]
    public void TheToggle_StandsInAHeadingOfTheGivenLevel_AndReportsTheClick()
    {
        var clicks = 0;
        var cut = Render(InboxDetail.Received(), expanded: false, p => p.Add(x => x.HeadingLevel, 4).Add(x => x.OnToggle, EventCallback.Factory.Create(this, () => clicks++)));

        cut.Find("[role='heading'][aria-level='4'] button").Click();

        Assert.That(clicks, Is.EqualTo(1));
    }

    [Test]
    public void AnOpenMessage_NamesItsPanel_AndHasNoPreview()
    {
        var cut = Render(InboxDetail.Received());

        var toggle = cut.Find("[data-thread-message-toggle]");
        Assert.Multiple(() =>
        {
            Assert.That(toggle.GetAttribute("aria-expanded"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-thread-message-body]").Id, Is.EqualTo(toggle.GetAttribute("aria-controls")));
            Assert.That(cut.FindAll("[data-thread-message-preview]"), Is.Empty);
        });
    }

    // ===== A received message =====

    [Test]
    public void AReceivedMessage_HasItsHeaders_AndTheRestOnceTheEmailIsLoaded()
    {
        var email = InboxDetail.Message(m => { m.Cc = "otec@rodic.test"; m.SentDate = new DateTime(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc); });

        var before = Render(InboxDetail.Received(email));
        var after = Render(InboxDetail.Received(email), more: p => p.Add(x => x.Detail, email));

        Assert.Multiple(() =>
        {
            Assert.That(Headers(before), Is.EqualTo(new[] { "Od", "Komu" }));
            Assert.That(Headers(after), Is.EqualTo(new[] { "Od", "Komu", "Kopie", "Odesláno" }));
            Assert.That(Text(after, "[data-inbox-from]"), Is.EqualTo("Jana Nováková <matka@rodic.test>"));
            Assert.That(Text(after, "[data-inbox-cc]"), Is.EqualTo("otec@rodic.test"));
            Assert.That(Text(after, "[data-inbox-sent]"), Is.EqualTo("01.12.2026 14:00"));
        });
    }

    [Test]
    public void TheSubject_IsRepeatedOnlyWhenItDiffersFromTheOneOfTheConversation()
    {
        var same = Render(InboxDetail.Received());
        var other = Render(InboxDetail.Received(m => m.Subject = "Re: Potvrzení od lékaře"));

        Assert.Multiple(() =>
        {
            Assert.That(same.FindAll("[data-thread-message-subject]"), Is.Empty);
            Assert.That(Text(other, "[data-thread-message-subject]"), Is.EqualTo("Re: Potvrzení od lékaře"));
        });
    }

    // D-098: the notices are of this message; the links of its formatted view open only when its own sender passed the check.
    [TestCase(SenderVerificationStatus.Verified, "allow-popups allow-popups-to-escape-sandbox", 0)]
    [TestCase(SenderVerificationStatus.Failed, "", 1)]
    public void TheCheckOfTheSender_DecidesAboutTheNotice_AndAboutTheLinks(SenderVerificationStatus status, string sandbox, int notices)
    {
        var cut = Render(InboxDetail.Received(m => { m.SenderVerification = status; m.SafeHtml = "<p>Dobrý den</p>"; }));

        cut.Find("[data-inbox-toggle-format]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-notice]"), Has.Count.EqualTo(notices));
            Assert.That(cut.Find("iframe").GetAttribute("sandbox"), Is.EqualTo(sandbox));
            Assert.That(cut.Find("iframe").GetAttribute("title"), Is.EqualTo("Formátovaný obsah zprávy, Jana Nováková, 01.12.2026 15:05"), "two open messages must not share the name of the frame");
        });
    }

    [Test]
    public void TheAttachments_WaitForTheEmail_AndAreThenTheOnesOfTheMailbox()
    {
        var email = InboxDetail.Message();
        var loading = Render(InboxDetail.Received(email));
        var loaded = Render(InboxDetail.Received(email), more: p => p.Add(x => x.Detail, email));

        Assert.Multiple(() =>
        {
            Assert.That(Text(loading, "[data-thread-message-files-loading]"), Is.EqualTo("Načítání příloh…"));
            Assert.That(loading.FindAll("[data-inbox-attachment]"), Is.Empty);
            Assert.That(loaded.FindAll("[data-inbox-attachment]"), Has.Count.EqualTo(1));
            Assert.That(loaded.FindAll("[data-thread-message-files-loading]"), Is.Empty);
        });
    }

    [Test]
    public void AnEmailThatDidNotLoad_SaysSoAtTheAttachments_AndOffersARetry()
    {
        var retries = 0;
        var cut = Render(InboxDetail.Received(), more: p => p
            .Add(x => x.DetailError, "Zprávu se nepodařilo načíst.")
            .Add(x => x.OnDetailRetry, EventCallback.Factory.Create(this, () => retries++)));

        Assert.That(cut.Markup, Does.Contain("Zprávu se nepodařilo načíst."));
        cut.Find("[data-inline-error] button").Click();

        Assert.Multiple(() =>
        {
            Assert.That(retries, Is.EqualTo(1));
            Assert.That(Text(cut, "[data-inbox-text]"), Does.Contain("posílám potvrzení"), "the text is there all the same");
        });
    }

    // ===== A sent message =====

    [Test]
    public void ASentMessage_SaysWhoSentIt_WhomAndWhen_AndShowsItsText()
    {
        var cut = Render(InboxDetail.Sent());

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-thread-message-sender]"), Is.EqualTo("Tomáš Testovič"));
            Assert.That(Text(cut, "[data-inbox-to]"), Is.EqualTo("matka@rodic.test"));
            Assert.That(Text(cut, "[data-thread-message-date]"), Is.EqualTo("02.12.2026 09:30"));
            Assert.That(Text(cut, "[data-thread-message-subject]"), Is.EqualTo("Re: Potvrzení od lékaře"));
            Assert.That(Text(cut, "[data-inbox-text]"), Is.EqualTo("Dobrý den,\nděkujeme, potvrzení jsme přijali."));
            Assert.That(cut.FindAll("[data-inbox-from], [data-inbox-notice], [data-inbox-toggle-format]"), Is.Empty);
        });
    }

    [Test]
    public void AnEmailThePlatformSent_IsFromTheSystem_AndNamesItsKind()
    {
        var cut = Render(InboxDetail.Sent(m => { m.SentByUserName = null; m.EmailType = ApplicationEmailType.System; }));

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-thread-message-sender]"), Is.EqualTo("Systém"));
            Assert.That(Text(cut, "[data-thread-message-toggle]"), Does.Contain("Systém"));
        });
    }

    // What somebody typed is plain text: it is shown as text, whatever it looks like, collapsed and open.
    [TestCase(true, "[data-inbox-text]")]
    [TestCase(false, "[data-thread-message-preview]")]
    public void TheText_IsShownAsText_NotAsMarkup(bool expanded, string selector)
    {
        const string text = "<script>alert(1)</script><b>tučně</b>";

        var cut = Render(InboxDetail.Sent(m => m.TextBody = text), expanded);

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, selector), Is.EqualTo(text));
            Assert.That(cut.FindAll($"{selector} script, {selector} b"), Is.Empty);
        });
    }

    [TestCase(EmailDeliveryStatus.Queued, "Předáno k odeslání")]
    [TestCase(EmailDeliveryStatus.Sent, "Odesláno")]
    [TestCase(EmailDeliveryStatus.SentViaOwnSmtp, "Odesláno z vašeho serveru")]
    [TestCase(EmailDeliveryStatus.SentViaFallback, "Odesláno přes server instalace")]
    [TestCase(EmailDeliveryStatus.Failed, "Neodesláno")]
    [TestCase(EmailDeliveryStatus.Demo, "Ukázka – neodesláno")]
    public void ASentMessage_SaysWhatBecameOfIt_CollapsedToo(EmailDeliveryStatus status, string text)
    {
        var cut = Render(InboxDetail.Sent(m => m.DeliveryStatus = status), expanded: false);

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-message-delivery]"), Is.EqualTo(text));
            Assert.That(cut.Find("[data-message-delivery]").GetAttribute("data-message-delivery"), Is.EqualTo(status.ToString()));
        });
    }

    [TestCase(EmailDeliveryStatus.Failed, "E-mail se nepodařilo odeslat")]
    [TestCase(EmailDeliveryStatus.SentViaFallback, "Váš poštovní server selhal")]
    public void AFailureOrAFallback_SaysWhatToDo(EmailDeliveryStatus status, string hint)
    {
        var cut = Render(InboxDetail.Sent(m => m.DeliveryStatus = status));

        Assert.That(Text(cut, "[data-message-delivery-hint]"), Does.Contain(hint));
    }

    [Test]
    public void AMessageThatIsSent_NeedsNoHint_AndAReceivedOneHasNoDelivery()
    {
        var sent = Render(InboxDetail.Sent());
        var received = Render(InboxDetail.Received());

        Assert.Multiple(() =>
        {
            Assert.That(sent.FindAll("[data-message-delivery-hint]"), Is.Empty);
            Assert.That(received.FindAll("[data-message-delivery], [data-message-delivery-hint]"), Is.Empty);
        });
    }

    [Test]
    public void TheFilesOfASentMessage_AreNamed_WithTheSizeWhenItIsKnown_AndCannotBeDownloaded()
    {
        var cut = Render(InboxDetail.Sent(m => m.Attachments =
            [new() { FileName = "potvrzeni.pdf", Size = 2048 }, new() { FileName = "foto.jpg", Size = 3 * 1024 * 1024 }, new() { FileName = "pokyny.pdf" }]));

        var files = cut.FindAll("[data-thread-message-sent-files] li").Select(li => li.TextContent.Replace("attach_file", string.Empty).Trim());
        Assert.Multiple(() =>
        {
            Assert.That(files, Is.EqualTo(new[] { "potvrzeni.pdf (2,0 KB)", "foto.jpg (3,0 MB)", "pokyny.pdf" }));
            Assert.That(cut.FindAll("[data-thread-message-sent-files] button, [data-thread-message-sent-files] a"), Is.Empty);
            Assert.That(Text(cut, "[data-thread-message-sent-files]"), Does.Contain("aplikace neukládá"));
        });
    }

    [Test]
    public void AMessageWithoutFiles_HasNoListOfThem()
    {
        var cut = Render(InboxDetail.Sent());

        Assert.That(cut.FindAll("[data-thread-message-sent-files]"), Is.Empty);
    }

    // ===== A text that is not there =====

    // An e-mail from before 1.1.0, or an answer whose message was deleted from the mailbox: the line of the history stays, the text does not.
    [Test]
    public void AMessageWhoseTextIsNotKept_SaysSo_CollapsedAndOpen()
    {
        var message = InboxDetail.Sent(m => { m.TextBody = null; m.IsTextStored = false; });

        var collapsed = Render(message, expanded: false);
        var open = Render(message);

        Assert.Multiple(() =>
        {
            Assert.That(Text(collapsed, "[data-thread-message-preview]"), Is.EqualTo("Text není uložený."));
            Assert.That(Text(open, "[data-thread-message-not-stored]"), Does.StartWith("Text tohoto e-mailu není uložený."));
            Assert.That(open.FindAll("[data-inbox-text], [data-inbox-text-empty]"), Is.Empty, "that is not the same as an empty e-mail");
        });
    }

    // D-098: the admin sees that the organizer answered, not what he wrote.
    [Test]
    public void AnAnswerFromTheMailboxForTheAdmin_SaysThatOnlyTheOrganizerReadsIt()
    {
        var message = InboxDetail.Sent(m => m.TextBody = null);

        var collapsed = Render(message, expanded: false);
        var open = Render(message);

        Assert.Multiple(() =>
        {
            Assert.That(Text(collapsed, "[data-thread-message-preview]"), Is.EqualTo("Text vidí jen pořadatel."));
            Assert.That(Text(open, "[data-thread-message-hidden]"), Does.Contain("vidí jen pořadatel"));
            Assert.That(open.FindAll("[data-thread-message-not-stored]"), Is.Empty);
        });
    }

    // ===== Coming to the message =====

    [Test]
    public void TheLinkedMessage_IsBroughtIntoView_OnceAndOnlyWhenAsked()
    {
        var reveal = _ctx.JSInterop.SetupVoid("Tabormat.revealIfBelow", _ => true);
        reveal.SetVoidResult();

        Render(InboxDetail.Received());
        Assert.That(reveal.Invocations, Is.Empty);
        var cut = Render(InboxDetail.Received(), more: p => p.Add(x => x.Reveal, true));
        cut.Render(p => p.Add(x => x.IsExpanded, false));

        Assert.That(reveal.Invocations, Has.Count.EqualTo(1));
    }
}
