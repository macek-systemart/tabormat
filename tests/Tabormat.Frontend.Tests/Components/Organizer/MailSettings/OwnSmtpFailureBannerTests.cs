using Bunit;
using Tabormat.Frontend.Components.Organizer.MailSettings;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.MailSettings;

/// <summary>
/// The banner about the mail of the organizer (D-097): it stands only while the mail is not set up at all, or an own SMTP server is saved and has
/// not passed the test, or its last use or test failed, and it words a failure by its category, never by a text of the organizer's server.
/// </summary>
[TestFixture]
public class OwnSmtpFailureBannerTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    // "own" = an own SMTP server is saved (a host); without it the e-mails go through the server of the instance, or wait.
    private static MailSettingsResponse Settings(
        bool own = false, DateTime? verifiedAt = null, DateTime? failureAt = null, string? category = null, bool notConfigured = false, int waiting = 0) => new()
    {
        OwnSmtpAvailable = true,
        Host = own ? "smtp.orlici.example" : null,
        VerifiedAt = verifiedAt,
        LastFailureAt = failureAt,
        LastFailureCategory = category,
        MailNotConfigured = notConfigured,
        WaitingEmailCount = waiting
    };

    private IRenderedComponent<OwnSmtpFailureBanner> Render(MailSettingsResponse? settings, bool showLink = false, bool announce = false) =>
        _ctx.Render<OwnSmtpFailureBanner>(p => p
            .Add(x => x.Settings, settings)
            .Add(x => x.ShowLink, showLink)
            .Add(x => x.Announce, announce));

    private static readonly DateTime Now = new(2026, 12, 2, 10, 30, 0, DateTimeKind.Utc);

    [Test]
    public void KindOf_FollowsTheConditionsOfTheBanner()
    {
        Assert.Multiple(() =>
        {
            Assert.That(OwnSmtpFailureBanner.KindOf(null), Is.Null, "not loaded");
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings()), Is.Null, "no own server, the server of the instance sends");
            Assert.That(OwnSmtpFailureBanner.KindOf(new MailSettingsResponse { Host = "  " }), Is.Null, "a blank host is no server");
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings(own: true, verifiedAt: Now)), Is.Null, "verified, nothing wrong");
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings(own: true)), Is.EqualTo(OwnSmtpFailureBanner.UnverifiedKind));
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings(own: true, verifiedAt: Now, failureAt: Now)),
                Is.EqualTo(OwnSmtpFailureBanner.FailureKind));
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings(own: true, failureAt: Now)),
                Is.EqualTo(OwnSmtpFailureBanner.FailureKind), "a failed test of an unverified server is the failure");
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings(notConfigured: true)),
                Is.EqualTo(OwnSmtpFailureBanner.NotConfiguredKind), "no server anywhere, the e-mails wait");
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings(own: true, notConfigured: true)),
                Is.EqualTo(OwnSmtpFailureBanner.NotConfiguredKind), "an untested server does not send either: the unmet need is the first thing to say");
            Assert.That(OwnSmtpFailureBanner.KindOf(Settings(own: true, verifiedAt: Now, failureAt: Now, notConfigured: true)),
                Is.EqualTo(OwnSmtpFailureBanner.FailureKind), "the failure of a saved server is the more specific word");
        });
    }

    [Test]
    public void NothingToSay_RendersNothing()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Render(null).Markup.Trim(), Is.Empty);
            Assert.That(Render(Settings()).FindAll("[data-own-smtp-banner]"), Is.Empty, "no own server, nothing to say");
            Assert.That(Render(Settings(own: true, verifiedAt: Now)).FindAll("[data-own-smtp-banner]"), Is.Empty);
        });
    }

    [Test]
    public void Failure_WordsTheCategory_AndSaysWhen()
    {
        var cut = Render(Settings(own: true, verifiedAt: Now, failureAt: Now, category: "TlsFailed"));

        var banner = cut.Find("[data-own-smtp-banner]");
        var text = OwnSmtpFailureText.For("TlsFailed");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("failure"));
            Assert.That(banner.QuerySelector("h2")!.TextContent, Is.EqualTo("Váš vlastní SMTP server nefunguje"));
            Assert.That(banner.QuerySelector("[data-own-smtp-banner-text]")!.TextContent, Does.Contain(text.Title).And.Contain(text.Advice));
            Assert.That(banner.QuerySelector("[data-own-smtp-banner-text]")!.TextContent, Does.Contain("02.12.2026 11:30"), "Prague time");
            Assert.That(banner.QuerySelector("[data-own-smtp-banner-text]")!.TextContent, Does.Contain("zkoušejí odeslat znovu").And.Contain("přes jiný server neodejdou"));
        });
    }

    // UX review P4: a server that failed its test is not used (only a verified one is, D-097), so the e-mails do not wait for it: they go
    // through the server of the instance, or without one wait for the mail to be set up. "Tried again" is said only of a server in use.
    [TestCase(false, "odcházejí přes SMTP server této instalace")]
    [TestCase(true, "počkají, až bude pošta nastavená")]
    public void AFailedTestOfAnUnverifiedServer_SaysItIsNotUsed_AndWhereTheEmailsGo(bool notConfigured, string where)
    {
        var text = Render(Settings(own: true, failureAt: Now, category: "ConnectionFailed", notConfigured: notConfigured))
            .Find("[data-own-smtp-banner-text]").TextContent;

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Dokud test neprojde, server se nepoužívá").And.Contain(where));
            Assert.That(text, Does.Not.Contain("zkoušejí odeslat znovu"));
        });
    }

    // UX review P4: the settings page holds the form, so its banner points down to it; the Overview names the page and links to it.
    [TestCase(true, "v Nastavení pošty")]
    [TestCase(false, "níže v části Odesílání e-mailů")]
    public void NotConfigured_SaysWhereToSetTheMailUp(bool showLink, string where)
    {
        var text = Render(Settings(notConfigured: true), showLink: showLink)
            .Find("[data-own-smtp-banner-text]").TextContent;

        Assert.That(text, Does.Contain($"Nastavte vlastní SMTP server {where}."));
    }

    // UX review P5: without the key of the instance there is no form of an own server, so the banner does not send the organizer to one.
    [TestCase(true)]
    [TestCase(false)]
    public void NotConfigured_WithoutTheKey_SaysWhoSetsTheMailUp_InsteadOfSendingToTheForm(bool showLink)
    {
        var settings = Settings(notConfigured: true);
        settings.OwnSmtpAvailable = false;

        var text = Render(settings, showLink: showLink).Find("[data-own-smtp-banner-text]").TextContent;

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Neztratí se, počkají"));
            Assert.That(text, Does.Not.Contain("Nastavte vlastní SMTP server"));
            Assert.That(text, Does.EndWith("Vlastní SMTP server tu teď nastavit nejde, poštu musí nastavit ten, kdo instalaci Tabormatu spravuje."));
        });
    }

    [Test]
    public void Unverified_SaysTheServerIsNotUsedYet()
    {
        var cut = Render(Settings(own: true));

        var banner = cut.Find("[data-own-smtp-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("unverified"));
            Assert.That(banner.QuerySelector("h2")!.TextContent, Is.EqualTo("Váš vlastní SMTP server zatím není ověřený"));
            Assert.That(banner.QuerySelector("[data-own-smtp-banner-text]")!.TextContent, Does.Contain("Dokud ho neotestujete, server se nepoužívá"));
        });
    }

    [Test]
    public void NotConfigured_SaysTheEmailsWaitAndCountsThem()
    {
        var cut = Render(Settings(notConfigured: true, waiting: 3), showLink: true);

        var banner = cut.Find("[data-own-smtp-banner]");
        var text = banner.QuerySelector("[data-own-smtp-banner-text]")!.TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("notConfigured"));
            Assert.That(banner.QuerySelector("h2")!.TextContent, Is.EqualTo("Pošta není nastavená"));
            Assert.That(text, Does.Contain("Neztratí se, počkají").And.Contain("Teď čeká 3 e-maily."));
            Assert.That(banner.QuerySelector("a[data-own-smtp-banner-link]")!.GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
        });
    }

    [TestCase(0, "Teď čeká")]
    [TestCase(1, "Teď čeká 1 e-mail.")]
    [TestCase(5, "Teď čeká 5 e-mailů.")]
    public void NotConfigured_CountsTheWaitingEmailsInCzech_AndSaysNothingOfAnEmptyQueue(int waiting, string expected)
    {
        var text = Render(Settings(notConfigured: true, waiting: waiting))
            .Find("[data-own-smtp-banner-text]").TextContent;

        if (waiting == 0)
        {
            Assert.That(text, Does.Not.Contain(expected));
        }
        else
        {
            Assert.That(text, Does.Contain(expected));
        }
    }

    [Test]
    public void TheLink_IsOnlyWhereAskedFor()
    {
        var settings = Settings(own: true);

        Assert.Multiple(() =>
        {
            Assert.That(Render(settings, showLink: true).Find("a[data-own-smtp-banner-link]").GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
            Assert.That(Render(settings, showLink: false).FindAll("a"), Is.Empty);
        });
    }

    [Test]
    public void Announce_MakesItAnAlert_OtherwiseItIsAStandingNote()
    {
        var settings = Settings(own: true, failureAt: Now, category: "AuthenticationFailed");

        Assert.Multiple(() =>
        {
            Assert.That(Render(settings, announce: true).Find("[data-own-smtp-banner]").GetAttribute("role"), Is.EqualTo("alert"));
            Assert.That(Render(settings).Find("[data-own-smtp-banner]").GetAttribute("role"), Is.Null);
        });
    }

    [Test]
    public void TheBanner_IsNamedByItsHeading()
    {
        var banner = Render(Settings(own: true)).Find("[data-own-smtp-banner]");

        var labelledBy = banner.GetAttribute("aria-labelledby");
        Assert.That(banner.QuerySelector($"#{labelledBy}")!.TextContent, Is.EqualTo("Váš vlastní SMTP server zatím není ověřený"));
    }
}
