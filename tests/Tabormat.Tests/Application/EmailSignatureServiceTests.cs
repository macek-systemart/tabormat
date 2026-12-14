using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>D-107: the default signature, the block of the event above it, the sanitizing of everything that leaves, and what is kept for the request.</summary>
[TestFixture]
public class EmailSignatureServiceTests
{
    private Mock<IOrganizerMailSettingsRepository> _settings = null!;
    private Mock<IOrganizerBillingRepository> _billing = null!;
    private Mock<ICampRepository> _camps = null!;
    private FakeTimeProvider _time = null!;
    private Organizer _organizer = null!;
    private OrganizerBillingInfo _billingInfo = null!;
    private Camp _camp = null!;

    [SetUp]
    public void Setup()
    {
        _settings = new Mock<IOrganizerMailSettingsRepository>();
        _billing = new Mock<IOrganizerBillingRepository>();
        _camps = new Mock<ICampRepository>();
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));

        _organizer = TestEntities.Organizer(Guid.NewGuid(), organizationName: "Orlíci z. s.", contactEmail: "info@orlici.example");
        _organizer.Website = "https://www.orlici.example/";
        _organizer.ContactPhone = "+420 777 111 222";
        _billingInfo = TestEntities.BillingInfo(_organizer.Id);
        _billingInfo.Street = "Hlavní 1";
        _billingInfo.PostalCode = "110 00";
        _billingInfo.City = "Praha";
        _camp = TestEntities.Camp(Guid.NewGuid(), _organizer, "Letní tábor", new DateTime(2027, 7, 1));
        _camp.EndDate = new DateTime(2027, 7, 14);
        _camp.Location = "Sázava";

        _billing.Setup(b => b.GetByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_billingInfo);
        _camps.Setup(c => c.GetByIdWithOrganizerAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
    }

    private EmailSignatureService Create() => new(_settings.Object, _billing.Object, _camps.Object, _time);

    private void Saved(string? html, bool includeEventBlock = true, MailReplyMode replyMode = MailReplyMode.ContactEmail) =>
        _settings.Setup(s => s.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerMailSettings { OrganizerId = _organizer.Id, SignatureHtml = html, IncludeEventBlock = includeEventBlock, ReplyMode = replyMode });

    // === The default signature ===

    [Test]
    public void BuildDefault_HasADividerTheNameInBoldTheAddressAndTheContactLine()
    {
        var html = Create().BuildDefault(_organizer, _billingInfo);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("<hr"));
            Assert.That(html, Does.Contain("<strong style=\"color:#1f2937;\">Orlíci z. s.</strong>"));
            Assert.That(html, Does.Contain("Hlavní 1, 110 00 Praha"));
            Assert.That(html, Does.Contain("W: <a href=\"https://www.orlici.example/\""));
            Assert.That(html, Does.Contain(">www.orlici.example</a>"), "the text of the link is the address as a person writes it");
            Assert.That(html, Does.Contain("E: <a href=\"mailto:info@orlici.example\""));
            Assert.That(html, Does.Contain("T: <a href=\"tel:+420777111222\""));
            Assert.That(html, Does.Contain(">+420 777 111 222</a>"));
            Assert.That(html.IndexOf("W:", StringComparison.Ordinal), Is.LessThan(html.IndexOf("E:", StringComparison.Ordinal)));
            Assert.That(html.IndexOf("E:", StringComparison.Ordinal), Is.LessThan(html.IndexOf("T:", StringComparison.Ordinal)));
            Assert.That(html, Does.Contain(" | "));
        });
    }

    [Test]
    public void BuildDefault_LeavesOutWhatIsNotFilledIn()
    {
        _organizer.Website = null;
        _organizer.ContactPhone = "  ";
        _organizer.ContactEmail = "info@orlici.example";

        var html = Create().BuildDefault(_organizer, null);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Not.Contain("W:"));
            Assert.That(html, Does.Not.Contain("T:"));
            Assert.That(html, Does.Contain("E: <a href=\"mailto:info@orlici.example\""));
            Assert.That(html, Does.Not.Contain(" | "), "one item has nothing to be separated from");
            Assert.That(html, Does.Not.Contain("Hlavní"), "no billing details, no address line");
        });
    }

    [Test]
    public void BuildDefault_WithNothingButTheName_IsTheDividerAndTheName()
    {
        _organizer.Website = null;
        _organizer.ContactPhone = null;
        _organizer.ContactEmail = string.Empty;

        var html = Create().BuildDefault(_organizer, null);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("Orlíci z. s."));
            Assert.That(html, Does.Not.Contain("E:"));
            Assert.That(html, Does.Not.Contain("W:"));
            Assert.That(html, Does.Not.Contain("T:"));
        });
    }

    [Test]
    public void BuildDefault_AWebsiteWithoutASchemeLinksToHttps()
    {
        _organizer.Website = "www.orlici.example";

        var html = Create().BuildDefault(_organizer, null);

        Assert.That(html, Does.Contain("<a href=\"https://www.orlici.example\"").And.Contain(">www.orlici.example</a>"));
    }

    [TestCase("javascript:alert(1)")]
    [TestCase("ftp://orlici.example")]
    public void BuildDefault_AWebsiteThatIsNotHttpIsLeftOut(string website)
    {
        _organizer.Website = website;

        var html = Create().BuildDefault(_organizer, null);

        Assert.That(html, Does.Not.Contain("W:").And.Not.Contain("javascript").And.Not.Contain("ftp"));
    }

    [Test]
    public void BuildDefault_EncodesWhatTheOrganizerTyped()
    {
        _organizer.OrganizationName = "<script>alert(1)</script>Orlíci & spol.";
        _organizer.ContactEmail = "a\"onmouseover=\"x@orlici.example";
        _billingInfo.Street = "<img src=x onerror=alert(1)>";

        var html = Create().BuildDefault(_organizer, _billingInfo);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Not.Contain("<script"));
            Assert.That(html, Does.Not.Contain("<img"));
            Assert.That(html, Does.Not.Contain("onmouseover=\"x"));
            Assert.That(html, Does.Contain("Orlíci &amp; spol."));
        });
    }

    [Test]
    public void BuildDefault_APhoneWithoutDigitsIsShownWithoutALink()
    {
        _organizer.ContactPhone = "po domluvě";

        var html = Create().BuildDefault(_organizer, null);

        Assert.That(html, Does.Contain("T: po domluvě").And.Not.Contain("tel:"));
    }

    // The billing details of an organizer may be half filled in (an old profile, a foreign address): the line has what there is, with no stray comma.
    [TestCase("Hlavní 1", "110 00", "Praha", "Hlavní 1, 110 00 Praha")]
    [TestCase("Hlavní 1", "", "Praha", "Hlavní 1, Praha")]
    [TestCase("Hlavní 1", "110 00", "", "Hlavní 1, 110 00")]
    [TestCase("Hlavní 1", "", "", "Hlavní 1")]
    [TestCase("", "110 00", "Praha", "110 00 Praha")]
    [TestCase("  ", "", "Praha", "Praha")]
    [TestCase("", "110 00", "", "110 00")]
    public void BuildDefault_IncompleteBillingDetails_AreAnAddressLineWithoutStrayCommas(string street, string postalCode, string city, string expected)
    {
        _billingInfo.Street = street;
        _billingInfo.PostalCode = postalCode;
        _billingInfo.City = city;

        var html = Create().BuildDefault(_organizer, _billingInfo);

        Assert.That(html, Does.Contain($"<p style=\"margin:0 0 2px 0;\">{expected}</p>"));
    }

    [Test]
    public void BuildDefault_BillingDetailsWithoutAnythingInThem_HaveNoAddressLine()
    {
        _billingInfo.Street = string.Empty;
        _billingInfo.PostalCode = " ";
        _billingInfo.City = string.Empty;

        var html = Create().BuildDefault(_organizer, _billingInfo);

        Assert.That(html, Does.Not.Contain("<p style=\"margin:0 0 2px 0;\"></p>").And.Not.Contain("<p style=\"margin:0 0 2px 0;\"> </p>"));
        Assert.That(html.Split("<p ").Length - 1, Is.EqualTo(2), "the name and the contact line, nothing else");
    }

    // === The signature of an e-mail ===

    [Test]
    public async Task RenderAsync_WithoutSavedSettings_IsTheDefaultSignatureWithTheBlockOfTheEvent()
    {
        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.Multiple(() =>
        {
            Assert.That(signature.Html, Does.Contain("Orlíci z. s."));
            Assert.That(signature.Html, Does.Contain("Letní tábor"));
            Assert.That(signature.Html.IndexOf("Letní tábor", StringComparison.Ordinal), Is.LessThan(signature.Html.IndexOf("Orlíci z. s.", StringComparison.Ordinal)),
                "the block of the event stands above the signature");
        });
    }

    [Test]
    public async Task RenderAsync_TheBlockOfTheEventHasTheNameTheTermThePlaceAndThePhone_AndNoAddress()
    {
        var signature = await Create().RenderAsync(_organizer, _camp);

        var block = signature.Html[..signature.Html.IndexOf("<hr", StringComparison.Ordinal)];
        Assert.Multiple(() =>
        {
            Assert.That(signature.Html, Does.Contain("<strong style=\"color:#1f2937;\">Letní tábor</strong>"));
            Assert.That(signature.Html, Does.Contain("Termín: 01.07.2027 – 14.07.2027"));
            Assert.That(signature.Html, Does.Contain("Místo: Sázava"));
            Assert.That(signature.Html, Does.Contain("T: <a href=\"tel:+420777111222\""));
            Assert.That(block, Does.Not.Contain("E:"), "the e-mails of the event have no address of their own, the replies go to the one of the organizer");
            Assert.That(block, Does.Not.Contain("mailto:"));
            Assert.That(signature.Html, Does.Contain("E: <a href=\"mailto:info@orlici.example\""), "the signature itself keeps the contact e-mail of the organizer");
        });
    }

    [Test]
    public async Task RenderAsync_WithoutAPhone_TheBlockOfTheEventHasNoContactLine()
    {
        _organizer.ContactPhone = null;

        var signature = await Create().RenderAsync(_organizer, _camp);

        var block = signature.Html[..signature.Html.IndexOf("<hr", StringComparison.Ordinal)];
        Assert.Multiple(() =>
        {
            Assert.That(block, Does.Contain("Letní tábor").And.Contain("Termín:"));
            Assert.That(block, Does.Not.Contain("E:"));
            Assert.That(block, Does.Not.Contain("T:"));
        });
    }

    // B-334 (D-110), now for every organizer: the block never names an address, whichever mailbox the replies go to (the phone stays).
    [TestCase(MailReplyMode.ContactEmail)]
    [TestCase(MailReplyMode.OwnMailbox)]
    public async Task RenderAsync_WhereverTheRepliesGo_TheBlockOfTheEventHasNoAddressButKeepsThePhone(MailReplyMode replyMode)
    {
        Saved(null, replyMode: replyMode);

        var signature = await Create().RenderAsync(_organizer, _camp);

        var block = signature.Html[..signature.Html.IndexOf("<hr", StringComparison.Ordinal)];
        Assert.Multiple(() =>
        {
            Assert.That(block, Does.Contain("Letní tábor").And.Contain("Termín:").And.Contain("T: <a href=\"tel:+420777111222\""));
            Assert.That(block, Does.Not.Contain("E:"));
            Assert.That(signature.Html, Does.Contain("E: <a href=\"mailto:info@orlici.example\""), "the signature itself keeps the contact e-mail of the organizer");
        });
    }

    [Test]
    public async Task RenderAsync_AnEventWithoutAPlace_HasNoPlaceLine()
    {
        _camp.Location = null;

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.That(signature.Html, Does.Not.Contain("Místo:"));
    }

    [Test]
    public async Task RenderAsync_AOneDayEvent_HasOneDate()
    {
        _camp.EndDate = _camp.StartDate;

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.That(signature.Html, Does.Contain("Termín: 01.07.2027").And.Not.Contain("–"));
    }

    [Test]
    public async Task RenderAsync_WithoutACamp_HasNoBlockOfTheEvent()
    {
        var signature = await Create().RenderAsync(_organizer, null);

        Assert.That(signature.Html, Does.Not.Contain("Termín:").And.Contain("Orlíci z. s."));
    }

    [Test]
    public async Task RenderAsync_WithTheBlockSwitchedOff_HasOnlyTheSignature()
    {
        Saved(null, includeEventBlock: false);

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.That(signature.Html, Does.Not.Contain("Letní tábor").And.Not.Contain("Termín:").And.Contain("Orlíci z. s."));
    }

    [Test]
    public async Task RenderAsync_ASavedSignature_ReplacesTheDefault()
    {
        Saved("<p>Mějte se krásně,<br><strong>Pepa z Orlíků</strong></p>");

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.Multiple(() =>
        {
            Assert.That(signature.Html, Does.Contain("<strong>Pepa z Orlíků</strong>"));
            Assert.That(signature.Html, Does.Not.Contain("Hlavní 1"), "the default is not built when the organizer has his own");
            Assert.That(signature.Html, Does.Contain("Letní tábor"), "the block of the event stays above it");
        });
        _billing.Verify(b => b.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RenderAsync_TheBlockOfTheEvent_KeepsADistanceFromASavedSignatureThatStartsWithText()
    {
        // UX review P: an own signature without a divider stood right under the line of the block and read as a part of it.
        Saved("<p>Pepa z Orlíků</p>");

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.That(signature.Html, Does.Contain("margin:16px 0 12px 0;padding:4px 0 4px 12px;border-left:3px solid #1e3a5f;"),
            "the block has a margin below it, not only above");
    }

    [Test]
    public async Task RenderAsync_AnEmptySavedSignature_IsNoSignatureAndOnlyTheBlockOfTheEventIsLeft()
    {
        Saved(string.Empty);

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.Multiple(() =>
        {
            Assert.That(signature.Html, Does.Contain("Letní tábor"));
            Assert.That(signature.Html, Does.Not.Contain("Orlíci z. s."));
        });
    }

    [Test]
    public async Task RenderAsync_AnEmptySavedSignatureWithoutABlock_IsNothing()
    {
        Saved(string.Empty, includeEventBlock: false);

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.That(signature, Is.SameAs(Tabormat.Application.Models.EmailSignature.None));
    }

    [Test]
    public async Task RenderAsync_SanitizesASavedSignatureAgain()
    {
        // Saved before a rule of the sanitizer was tightened, or written to the database some other way.
        Saved("<p onclick=\"x()\">Podpis</p><script>alert(1)</script><a href=\"javascript:alert(1)\">odkaz</a><iframe src=\"https://evil.example\"></iframe>");

        var signature = await Create().RenderAsync(_organizer, null);

        Assert.Multiple(() =>
        {
            Assert.That(signature.Html, Does.Contain("Podpis"));
            Assert.That(signature.Html, Does.Not.Contain("onclick"));
            Assert.That(signature.Html, Does.Not.Contain("<script"));
            Assert.That(signature.Html, Does.Not.Contain("javascript:"));
            Assert.That(signature.Html, Does.Not.Contain("<iframe"));
        });
    }

    [Test]
    public async Task RenderAsync_TheNameOfTheEventIsEncoded()
    {
        _camp.Name = "<b>Tábor</b> & \"spol.\"";

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.That(signature.Html, Does.Contain("&lt;b&gt;Tábor&lt;/b&gt; &amp; &quot;spol.&quot;"));
    }

    [Test]
    public async Task RenderAsync_ForTheSameOrganizerAndEvent_ReadsOnce()
    {
        var service = Create();

        var first = await service.RenderAsync(_organizer, _camp);
        var second = await service.RenderAsync(_organizer, _camp);

        Assert.That(second, Is.SameAs(first));
        _settings.Verify(s => s.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task RenderAsync_AnotherEventOfTheSameOrganizer_HasItsOwnBlock()
    {
        var service = Create();
        var other = TestEntities.Camp(Guid.NewGuid(), _organizer, "Zimní tábor");

        var summer = await service.RenderAsync(_organizer, _camp);
        var winter = await service.RenderAsync(_organizer, other);

        Assert.Multiple(() =>
        {
            Assert.That(summer.Html, Does.Contain("Letní tábor").And.Not.Contain("Zimní tábor"));
            Assert.That(winter.Html, Does.Contain("Zimní tábor").And.Not.Contain("Letní tábor"));
        });
    }

    [Test]
    public async Task RenderAsync_ACampWithoutItsOrganizerLoaded_StillHasItsBlock()
    {
        _camp.Organizer = null!;

        var signature = await Create().RenderAsync(_organizer, _camp);

        Assert.That(signature.Html, Does.Contain("Letní tábor").And.Contain("T: <a href=\"tel:+420777111222\""), "the organizer is the one given, not the one of the camp");
    }

    // === By the id of the camp ===

    [Test]
    public async Task RenderForCampAsync_ReadsTheCampAndItsOrganizer()
    {
        var signature = await Create().RenderForCampAsync(_camp.Id);

        Assert.That(signature.Html, Does.Contain("Letní tábor").And.Contain("Orlíci z. s."));
    }

    [Test]
    public async Task RenderForCampAsync_AnUnknownCamp_IsNoSignature()
    {
        var signature = await Create().RenderForCampAsync(Guid.NewGuid());

        Assert.That(signature, Is.SameAs(Tabormat.Application.Models.EmailSignature.None));
    }

    [Test]
    public async Task RenderForCampAsync_ABulkChangeReadsTheCampOnce()
    {
        var service = Create();

        for (var i = 0; i < 5; i++)
        {
            await service.RenderForCampAsync(_camp.Id);
        }

        _camps.Verify(c => c.GetByIdWithOrganizerAsync(_camp.Id, It.IsAny<CancellationToken>()), Times.Once);
        _settings.Verify(s => s.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    // === The preview ===

    [Test]
    public void RenderPreview_ShowsASampleEventAboveTheSignature()
    {
        var html = Create().RenderPreview(_organizer, _billingInfo, "<p>Podpis</p>", includeEventBlock: true);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain(EmailSignatureService.SampleEventName));
            Assert.That(html, Does.Contain("Termín: 01.07.2027 – 15.07.2027"));
            Assert.That(html, Does.Contain("Místo: " + EmailSignatureService.SampleEventLocation));
            Assert.That(html, Does.Contain("T: <a href=\"tel:+420777111222\""), "the phone of the organizer, as in the e-mails");
            Assert.That(html, Does.Not.Contain("nazev-akce"), "the block of an e-mail has no address of the event, and neither has the preview");
            Assert.That(html.IndexOf(EmailSignatureService.SampleEventName, StringComparison.Ordinal), Is.LessThan(html.IndexOf("Podpis", StringComparison.Ordinal)));
        });
    }

    // The sample term is the nearest July to come, taken from the clock: a year written into the code would read as a past event once it is over.
    [TestCase(2026, 1, 15, "01.07.2026 – 15.07.2026")]
    [TestCase(2026, 6, 30, "01.07.2026 – 15.07.2026")]
    [TestCase(2026, 7, 1, "01.07.2027 – 15.07.2027")]
    [TestCase(2026, 12, 31, "01.07.2027 – 15.07.2027")]
    [TestCase(2031, 3, 10, "01.07.2031 – 15.07.2031")]
    public void RenderPreview_TheSampleTerm_IsTheNearestJulyToCome(int year, int month, int day, string term)
    {
        _time = new FakeTimeProvider(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero));

        var html = Create().RenderPreview(_organizer, _billingInfo, "<p>Podpis</p>", includeEventBlock: true);

        Assert.That(html, Does.Contain("Termín: " + term));
    }

    [Test]
    public void RenderPreview_WithoutASignatureText_PreviewsTheDefault()
    {
        var html = Create().RenderPreview(_organizer, _billingInfo, null, includeEventBlock: false);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("Hlavní 1, 110 00 Praha"));
            Assert.That(html, Does.Not.Contain(EmailSignatureService.SampleEventName));
        });
    }

    [Test]
    public void RenderPreview_SanitizesWhatIsPreviewed()
    {
        var html = Create().RenderPreview(_organizer, _billingInfo, "<p onclick=\"x()\">Podpis</p><script>alert(1)</script>", includeEventBlock: false);

        Assert.That(html, Does.Contain("Podpis").And.Not.Contain("onclick").And.Not.Contain("<script"));
    }

    [Test]
    public void RenderPreview_AnEmptySignatureWithoutABlock_IsEmpty()
    {
        Assert.That(Create().RenderPreview(_organizer, _billingInfo, string.Empty, includeEventBlock: false), Is.Empty);
    }

    // === The plain-text part ===

    // The text part of an e-mail is made from the HTML of the signature as the service writes it, not from a copy of it: a change of the markup there
    // that the conversion does not follow (a divider with a style, a link whose text is its address) shows here.
    [Test]
    public async Task TheSignatureOfAnEmail_ReadsAsLinesInThePlainTextPartToo()
    {
        var signature = await Create().RenderAsync(_organizer, _camp);

        var lines = SmtpEmailSender.HtmlToPlainText(signature.Html).Split('\n');

        Assert.That(lines, Is.EqualTo(new[]
        {
            "Letní tábor", "Termín: 01.07.2027 – 14.07.2027", "Místo: Sázava",
            "T: +420 777 111 222",
            string.Empty, "---",
            "Orlíci z. s.", "Hlavní 1, 110 00 Praha",
            "W: www.orlici.example | E: info@orlici.example | T: +420 777 111 222"
        }));
    }
}
