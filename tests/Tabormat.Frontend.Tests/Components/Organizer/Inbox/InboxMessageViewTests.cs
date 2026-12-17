using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>The body of an e-mail of the mailbox: the text by default, the formatted view only in a sandboxed frame (D-101, D-098).</summary>
[TestFixture]
public class InboxMessageBodyTests
{
    private const string SafeHtml = "<p style=\"color:#a00\">Dobrý den</p><a href=\"https://obec.test/\" target=\"_blank\">odkaz</a>";

    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxMessageBody> Render(string? text, string? html, bool allowLinks = false) =>
        _ctx.Render<InboxMessageBody>(p => p.Add(x => x.TextBody, text).Add(x => x.SafeHtml, html).Add(x => x.AllowLinks, allowLinks));

    [Test]
    public void Default_ShowsThePlainText_AndOffersNoFormattedViewWithoutHtml()
    {
        var cut = Render("Dobrý den,\nděkuji.", null);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo("Dobrý den,\nděkuji."));
            Assert.That(cut.FindAll("[data-inbox-toggle-format]"), Is.Empty);
            Assert.That(cut.FindAll("iframe"), Is.Empty);
        });
    }

    // What the sender wrote is never markup of the page: Blazor escapes it.
    [Test]
    public void PlainText_IsShownAsText_NotAsMarkup()
    {
        const string hostile = "<script>alert(1)</script><img src=x onerror=alert(2)><b>tučně</b>";

        var cut = Render(hostile, null);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo(hostile));
            Assert.That(cut.FindAll("[data-inbox-text] script, [data-inbox-text] img, [data-inbox-text] b"), Is.Empty);
        });
    }

    // The quotation of an answer is collapsed where it stands; what the sender wrote himself is in view.
    [Test]
    public void AQuotation_IsCollapsed_UnderASummaryOfItsOwn()
    {
        var cut = Render("V sobotu ráno.\n\nDne 1. 12. 2026 tábor napsal(a):\n> Kdy přijedete?\n> Děkujeme.", null);

        var quote = cut.Find("details[data-inbox-quote]");
        Assert.Multiple(() =>
        {
            Assert.That(quote.HasAttribute("open"), Is.False);
            Assert.That(quote.QuerySelector("summary")!.TextContent, Does.Contain("Citovaná zpráva"));
            Assert.That(cut.Find("[data-inbox-quote-text]").TextContent, Does.Contain("Dne 1. 12. 2026 tábor napsal(a):").And.Contain("> Kdy přijedete?"), "the whole quotation is there, with who wrote it");
            Assert.That(cut.Find("[data-inbox-text] > pre").TextContent.Trim(), Is.EqualTo("V sobotu ráno."));
        });
    }

    [Test]
    public void AMessageThatOnlyQuotes_IsOpenFromTheStart()
    {
        var cut = Render("> Kdy přijedete?", null);

        Assert.That(cut.Find("details[data-inbox-quote]").HasAttribute("open"), Is.True, "a collapsed one would look like an empty message");
    }

    [Test]
    public void EmptyText_SaysSo()
    {
        var cut = Render("  ", null);

        Assert.That(cut.Find("[data-inbox-text-empty]").TextContent, Does.Contain("Zpráva nemá žádný text."));
    }

    [Test]
    public void WithHtml_TheTextIsStillTheDefault_AndTheToggleOffersTheFormattedView()
    {
        var cut = Render("Dobrý den", SafeHtml);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("iframe"), Is.Empty);
            Assert.That(cut.Find("[data-inbox-toggle-format]").TextContent, Does.Contain("Zobrazit formátovaně"));
        });
    }

    // A sender who did not pass the check (B-281): no allow-scripts, no allow-same-origin (the document gets a throwaway origin), no allow-popups, no allow-forms.
    [Test]
    public void FormattedView_IsAFrameWithAnEmptySandbox_AndNoSource()
    {
        var cut = Render("Dobrý den", SafeHtml);

        cut.Find("[data-inbox-toggle-format]").Click();

        var frame = cut.Find("iframe[data-inbox-html-frame]");
        Assert.Multiple(() =>
        {
            Assert.That(frame.HasAttribute("sandbox"), Is.True);
            Assert.That(frame.GetAttribute("sandbox"), Is.Empty, "an empty sandbox is the strictest one");
            Assert.That(frame.HasAttribute("src"), Is.False, "the content goes in srcdoc, never from an address");
            Assert.That(frame.GetAttribute("referrerpolicy"), Is.EqualTo("no-referrer"));
            Assert.That(frame.GetAttribute("title"), Is.EqualTo("Formátovaný obsah zprávy"));
            Assert.That(cut.Find("[data-inbox-toggle-format]").TextContent, Does.Contain("Zobrazit jako text"));
            Assert.That(cut.FindAll("[data-inbox-text]"), Is.Empty);
        });
    }

    [Test]
    public void FormattedView_PutsTheSafeHtmlInADocumentThatAllowsNothingButInlineStyles()
    {
        var cut = Render("Dobrý den", SafeHtml);

        cut.Find("[data-inbox-toggle-format]").Click();

        var srcdoc = cut.Find("iframe").GetAttribute("srcdoc")!;
        Assert.Multiple(() =>
        {
            Assert.That(srcdoc, Does.Contain(SafeHtml));
            Assert.That(srcdoc, Does.Contain("Content-Security-Policy"));
            Assert.That(srcdoc, Does.Contain("default-src 'none'"));
            Assert.That(srcdoc, Does.Contain("style-src 'unsafe-inline'"));
            Assert.That(srcdoc, Does.Contain("form-action 'none'"));
        });
    }

    [Test]
    public void FormattedView_ForAnUnverifiedSender_SaysWhyLinksDoNotOpen()
    {
        var cut = Render("Dobrý den", SafeHtml);

        cut.Find("[data-inbox-toggle-format]").Click();

        var note = cut.Find("[data-inbox-frame-note]");
        Assert.Multiple(() =>
        {
            Assert.That(note.TextContent, Does.Contain("odkazy se proto z bezpečnostních důvodů neotevírají"));
            Assert.That(note.TextContent, Does.Contain("Jejich adresy najdete v textovém zobrazení."));
            Assert.That(note.TextContent, Does.Not.Contain("otevírají v novém okně"));
            Assert.That(note.GetAttribute("data-inbox-frame-links"), Is.EqualTo("blocked"));
        });
    }

    // B-281 (D-103): only a sender who passed the check (SPF, DKIM, DMARC) gets links that open, and never anything beyond popups.
    [Test]
    public void FormattedView_ForAVerifiedSender_AllowsPopupsAndNothingElse()
    {
        var cut = Render("Dobrý den", SafeHtml, allowLinks: true);

        cut.Find("[data-inbox-toggle-format]").Click();

        var frame = cut.Find("iframe[data-inbox-html-frame]");
        var sandbox = frame.GetAttribute("sandbox")!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Multiple(() =>
        {
            Assert.That(sandbox, Is.EquivalentTo(new[] { "allow-popups", "allow-popups-to-escape-sandbox" }));
            Assert.That(sandbox, Does.Not.Contain("allow-scripts"));
            Assert.That(sandbox, Does.Not.Contain("allow-same-origin"));
            Assert.That(sandbox, Does.Not.Contain("allow-forms"));
            Assert.That(frame.HasAttribute("src"), Is.False);
            Assert.That(frame.GetAttribute("referrerpolicy"), Is.EqualTo("no-referrer"));
            Assert.That(frame.GetAttribute("srcdoc"), Does.Contain("default-src 'none'"), "the policy of the document stays");
            Assert.That(frame.GetAttribute("srcdoc"), Does.Contain("form-action 'none'"));
        });
    }

    [Test]
    public void FormattedView_ForAVerifiedSender_SaysTheLinksOpenInAnotherWindow_AndAsksToCheckTheAddress()
    {
        var cut = Render("Dobrý den", SafeHtml, allowLinks: true);

        cut.Find("[data-inbox-toggle-format]").Click();

        var note = cut.Find("[data-inbox-frame-note]");
        Assert.Multiple(() =>
        {
            Assert.That(note.TextContent, Does.Contain("Odkazy se otevírají v novém okně."));
            Assert.That(note.TextContent, Does.Contain("adresu před kliknutím zkontrolujte"));
            Assert.That(note.TextContent, Does.Not.Contain("neotevírají"));
            Assert.That(note.GetAttribute("data-inbox-frame-links"), Is.EqualTo("allowed"));
        });
    }

    [Test]
    public void Toggle_GoesBackToTheText()
    {
        var cut = Render("Dobrý den", SafeHtml);
        cut.Find("[data-inbox-toggle-format]").Click();

        cut.Find("[data-inbox-toggle-format]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("iframe"), Is.Empty);
            Assert.That(cut.Find("[data-inbox-text]").TextContent, Is.EqualTo("Dobrý den"));
            Assert.That(cut.Find("[data-inbox-toggle-format]").TextContent, Does.Contain("Zobrazit formátovaně"));
        });
    }

    [Test]
    public void FrameDocument_KeepsTheContentLastInABodyOfItsOwn()
    {
        var document = InboxMessageBody.FrameDocument("<p>x</p>");

        Assert.Multiple(() =>
        {
            Assert.That(document, Does.StartWith("<!doctype html>"));
            Assert.That(document, Does.EndWith("<body><p>x</p></body></html>"));
            Assert.That(document, Does.Contain("color-scheme:light"), "an e-mail is written for white: the frame stays light in the dark theme");
        });
    }
}

/// <summary>What the organizer should know before he trusts an e-mail: the check of the sender, a repeated Message-ID, an automatic message.</summary>
[TestFixture]
public class InboxSenderNoticesTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxSenderNotices> Render(Action<InboxMessageDetailResponse>? customize = null) =>
        _ctx.Render<InboxSenderNotices>(p => p.Add(x => x.Message, InboxDetail.Received(customize)));

    private static string Kinds(IRenderedComponent<InboxSenderNotices> cut) =>
        string.Join(",", cut.FindAll("[data-inbox-notice]").Select(n => n.GetAttribute("data-inbox-notice")));

    [Test]
    public void VerifiedSender_HasNothingToWarnAbout()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-notice]"), Is.Empty);
    }

    [Test]
    public void FailedVerification_IsAnErrorWithTheReasonOfTheServer()
    {
        var cut = Render(m =>
        {
            m.SenderVerification = SenderVerificationStatus.Failed;
            m.SenderVerificationReason = "Odesílatel nebyl ověřen: DMARC selhal.";
        });

        var notice = cut.Find("[data-inbox-notice='verification-failed']");
        Assert.Multiple(() =>
        {
            Assert.That(notice.TextContent, Does.Contain("Odesílatel neprošel ověřením"));
            Assert.That(notice.TextContent, Does.Contain("Odesílatel nebyl ověřen: DMARC selhal."));
            Assert.That(notice.ClassName, Does.Contain("status-error"));
        });
    }

    [Test]
    public void FailedVerification_WithoutAReason_StillWarns()
    {
        var cut = Render(m => m.SenderVerification = SenderVerificationStatus.Failed);

        Assert.That(cut.Find("[data-inbox-notice='verification-failed']").TextContent, Does.Contain("vydávat za jiného odesílatele"));
    }

    [Test]
    public void UnverifiedSender_IsAWarning()
    {
        var cut = Render(m =>
        {
            m.SenderVerification = SenderVerificationStatus.Unverified;
            m.SenderVerificationReason = "Doména odesílatele nemá politiku DMARC.";
        });

        var notice = cut.Find("[data-inbox-notice='verification-unverified']");
        Assert.Multiple(() =>
        {
            Assert.That(notice.TextContent, Does.Contain("Odesílatel není ověřen"));
            Assert.That(notice.TextContent, Does.Contain("Doména odesílatele nemá politiku DMARC."));
            Assert.That(notice.ClassName, Does.Contain("status-warning"));
        });
    }

    [Test]
    public void UnknownVerification_SaysSomethingOnlyWhenThereIsAReason()
    {
        Assert.That(Kinds(Render(m => m.SenderVerification = SenderVerificationStatus.Unknown)), Is.Empty);

        var cut = Render(m =>
        {
            m.SenderVerification = SenderVerificationStatus.Unknown;
            m.SenderVerificationReason = "Ověření odesílatele je vypnuté.";
        });

        var notice = cut.Find("[data-inbox-notice='verification-unknown']");
        Assert.Multiple(() =>
        {
            Assert.That(notice.TextContent, Does.Contain("Ověření odesílatele je vypnuté."));
            Assert.That(notice.ClassName, Does.Contain("status-info"));
        });
    }

    [Test]
    public void RepeatedMessageId_WarnsThatTheReplyWillNotJoinTheThread()
    {
        var cut = Render(m => m.HasMessageIdConflict = true);

        var notice = cut.Find("[data-inbox-notice='message-id-conflict']");
        Assert.Multiple(() =>
        {
            Assert.That(notice.TextContent, Does.Contain("stejné Message-ID"));
            Assert.That(notice.TextContent, Does.Contain("nepřipojí k vláknu"));
            Assert.That(notice.ClassName, Does.Contain("status-warning"));
        });
    }

    [Test]
    public void AutomaticMessage_IsExplained()
    {
        var cut = Render(m => m.IsAutomatic = true);

        Assert.That(cut.Find("[data-inbox-notice='automatic']").TextContent, Does.Contain("nejde odpovědět"));
    }

    [Test]
    public void Notices_Combine_InTheOrderOfTheirWeight()
    {
        var cut = Render(m =>
        {
            m.SenderVerification = SenderVerificationStatus.Failed;
            m.HasMessageIdConflict = true;
            m.IsAutomatic = true;
        });

        Assert.That(Kinds(cut), Is.EqualTo("verification-failed,message-id-conflict,automatic"));
    }

    // Standing notes of the page, not events: a screen reader reads them in the page order, not at once.
    [Test]
    public void Notices_AreNotAnnouncedAsAlerts()
    {
        var cut = Render(m =>
        {
            m.SenderVerification = SenderVerificationStatus.Failed;
            m.HasMessageIdConflict = true;
        });

        Assert.That(cut.FindAll("[role='alert']"), Is.Empty);
    }
}
