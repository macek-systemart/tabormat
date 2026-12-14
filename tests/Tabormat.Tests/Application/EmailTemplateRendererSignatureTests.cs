using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>D-107: where the signature of the organizer goes in a rendered e-mail - the placeholder, the append, the subject, and where it is not.</summary>
[TestFixture]
public class EmailTemplateRendererSignatureTests
{
    private const string Signature = "<div><strong>Orlíci z. s.</strong></div>";

    private Mock<IEmailTemplateRepository> _templates = null!;
    private Mock<ICampEmailTemplateRepository> _campTemplates = null!;
    private Mock<IEmailSignatureService> _signatures = null!;
    private EmailTemplateRendererService _service = null!;

    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _systemTemplateId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        _templates = new Mock<IEmailTemplateRepository>();
        _campTemplates = new Mock<ICampEmailTemplateRepository>();
        _campTemplates.Setup(c => c.GetByCampIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<CampEmailTemplate>());
        _signatures = new Mock<IEmailSignatureService>();
        _signatures.Setup(s => s.RenderForCampAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(new EmailSignature(Signature));
        _service = new EmailTemplateRendererService(
            _templates.Object, _campTemplates.Object, Mock.Of<IApplicationRepository>(), _signatures.Object, Mock.Of<IBrandingService>(),
            Options.Create(new FrontendSettings { BaseUrl = "http://localhost:5081" }));
    }

    private void SystemTemplate(string subject, string body) =>
        _templates.Setup(t => t.GetByCodeAsync("signed", It.IsAny<CancellationToken>())).ReturnsAsync(new EmailTemplate
        {
            Id = _systemTemplateId, Code = "signed", Name = "signed", Subject = subject, Body = body, IsSystem = true,
            CreatedAt = TestEntities.Anchor, UpdatedAt = TestEntities.Anchor
        });

    // The camp template overrides the system one of the same id; a test that needs a system template of its own sets it after this.
    private void CampTemplate(string subject, string body, bool isHtmlMode)
    {
        SystemTemplate("Předmět", "<p>systémová</p>");
        _campTemplates.Setup(c => c.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(new List<CampEmailTemplate>
        {
            new()
            {
                Id = Guid.NewGuid(), CampId = _campId, EmailTemplateId = _systemTemplateId, Subject = subject, Body = body, IsHtmlMode = isHtmlMode,
                IsActive = true, CreatedAt = TestEntities.Anchor, UpdatedAt = TestEntities.Anchor
            }
        });
    }

    private static Dictionary<string, string> Values() => new() { ["childName"] = "Jan" };

    // === The placeholder ===

    [Test]
    public async Task Render_ThePlaceholderIsFilledWithTheSignatureAsHtml()
    {
        SystemTemplate("Předmět", "<html><body><p>{{childName}}</p><div>{{signature}}</div></body></html>");

        var (response, error, status) = await _service.RenderAsync("signed", _campId, Values());

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Body, Is.EqualTo($"<html><body><p>Jan</p><div>{Signature}</div></body></html>"));
        });
    }

    [Test]
    public async Task Render_TheSignatureIsNotAMissingVariable()
    {
        SystemTemplate("Předmět", "<p>{{signature}}</p>");

        var (_, error, status) = await _service.RenderAsync("signed", _campId, new Dictionary<string, string>());

        Assert.That(status, Is.EqualTo(200), error);
    }

    [Test]
    public async Task Render_APlaceholderTypedIntoTheSignatureIsNotReplacedNorReported()
    {
        _signatures.Setup(s => s.RenderForCampAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSignature("<p>{{childName}} {{unknown}}</p>"));
        SystemTemplate("Předmět", "<div>{{signature}}</div>");

        var (response, _, status) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo("<div><p>{{childName}} {{unknown}}</p></div>"));
    }

    [Test]
    public async Task Render_ThePlaceholderInTheSubjectIsEmpty()
    {
        SystemTemplate("Zpráva {{signature}}od pořadatele", "<p>{{signature}}</p>");

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Subject, Is.EqualTo("Zpráva od pořadatele"));
    }

    [Test]
    public async Task Render_ThePlaceholderWithoutACamp_IsEmptyAndTheServiceIsNotAsked()
    {
        SystemTemplate("Předmět", "<p>A</p>{{signature}}<p>B</p>");

        var (response, _, status) = await _service.RenderAsync("signed", Guid.Empty, new Dictionary<string, string>());

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo("<p>A</p><p>B</p>"));
        _signatures.Verify(s => s.RenderForCampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Render_ACampTemplateThatHasThePlaceholder_GetsTheSignatureOnce()
    {
        CampTemplate("Předmět", "<p>Dobrý den</p>{{signature}}", isHtmlMode: true);

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo($"<p>Dobrý den</p>{Signature}"));
    }

    // === A template of the organizer's own without the placeholder ===

    [Test]
    public async Task Render_AnHtmlCampTemplateWithoutThePlaceholder_GetsTheSignatureAtTheEnd()
    {
        CampTemplate("Předmět", "<p>Dobrý den, {{childName}}</p>", isHtmlMode: true);

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo($"<p>Dobrý den, Jan</p>{Signature}"));
    }

    [Test]
    public async Task Render_AnHtmlCampTemplateThatIsAWholeDocument_GetsTheSignatureBeforeTheClosingBody()
    {
        CampTemplate("Předmět", "<html><body><p>Dobrý den</p></body></html>", isHtmlMode: true);

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo($"<html><body><p>Dobrý den</p>{Signature}</body></html>"));
    }

    [Test]
    public async Task Render_ATextCampTemplateWithoutThePlaceholder_GetsTheSignatureAfterABlankLine()
    {
        CampTemplate("Předmět", "Dobrý den,\nděkujeme.", isHtmlMode: false);

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo($"Dobrý den,<br>\nděkujeme.<br>\n<br>\n{Signature}"));
    }

    [Test]
    public async Task Render_TheAppendedSignatureIsAddedAfterTheValuesAreIn()
    {
        _signatures.Setup(s => s.RenderForCampAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSignature("<p>{{childName}}</p>"));
        CampTemplate("Předmět", "<p>{{childName}}</p>", isHtmlMode: true);

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo("<p>Jan</p><p>{{childName}}</p>"));
    }

    // B-333: a template that kept the old footer (the migration did not recognize it) still renders: its placeholders are values every sender passes.
    [Test]
    public async Task Render_ACampTemplateWithTheOldFooterPlaceholders_RendersAndGetsTheSignatureAtTheEnd()
    {
        CampTemplate("Předmět", "<p>Dobrý den</p><p>{{organizerName}}, E-mail: {{organizerEmail}}, Tel.: {{organizerPhone}}</p>", isHtmlMode: true);
        var values = Values();
        values["organizerName"] = "Orlíci z. s.";
        values["organizerEmail"] = "info@orlici.example";
        values["organizerPhone"] = "+420 777 111 222";

        var (response, error, status) = await _service.RenderAsync("signed", _campId, values);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200), error);
            Assert.That(response!.Body, Is.EqualTo($"<p>Dobrý den</p><p>Orlíci z. s., E-mail: info@orlici.example, Tel.: +420 777 111 222</p>{Signature}"));
        });
    }

    [Test]
    public async Task Render_ACampTemplateWhenTheOrganizerHasNoSignature_IsLeftAsItIs()
    {
        _signatures.Setup(s => s.RenderForCampAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(EmailSignature.None);
        CampTemplate("Předmět", "<p>Dobrý den</p>", isHtmlMode: true);

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo("<p>Dobrý den</p>"));
    }

    // === Where the signature is not appended ===

    [Test]
    public async Task Render_ASystemTemplateWithoutThePlaceholderAndWithoutACampTemplate_IsNotSigned()
    {
        SystemTemplate("Předmět", "<p>E-mail platformy</p>");

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo("<p>E-mail platformy</p>"));
        _signatures.Verify(s => s.RenderForCampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Render_ACampTemplateWithoutACamp_IsNotSigned()
    {
        // The account and system e-mails have no camp: nobody's signature goes into them.
        _campTemplates.Setup(c => c.GetByCampIdAsync(Guid.Empty, It.IsAny<CancellationToken>())).ReturnsAsync(new List<CampEmailTemplate>
        {
            new() { EmailTemplateId = _systemTemplateId, Subject = "S", Body = "<p>x</p>", IsHtmlMode = true, IsActive = true }
        });
        SystemTemplate("Předmět", "<p>x</p>");

        var (response, _, _) = await _service.RenderAsync("signed", Guid.Empty, new Dictionary<string, string>());

        Assert.That(response!.Body, Is.EqualTo("<p>x</p>"));
        _signatures.Verify(s => s.RenderForCampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Render_AnInactiveCampTemplate_FallsBackToTheSystemOneWithoutAppending()
    {
        _campTemplates.Setup(c => c.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(new List<CampEmailTemplate>
        {
            new() { EmailTemplateId = _systemTemplateId, Subject = "S", Body = "<p>vlastní</p>", IsHtmlMode = true, IsActive = false }
        });
        SystemTemplate("Předmět", "<p>systémová</p>{{signature}}");

        var (response, _, _) = await _service.RenderAsync("signed", _campId, Values());

        Assert.That(response!.Body, Is.EqualTo($"<p>systémová</p>{Signature}"));
    }

    [Test]
    public async Task Render_ATextCampTemplateThatHasThePlaceholder_GetsTheSignatureAsHtmlOnce_AndNothingIsAppended()
    {
        CampTemplate("Předmět", "Dobrý den,\n{{signature}}", isHtmlMode: false);

        var (response, _, status) = await _service.RenderAsync("signed", _campId, Values());

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Body, Is.EqualTo($"Dobrý den,<br>\n{Signature}"), "the signature stays HTML (its tags are not encoded) and no blank line is added");
            Assert.That(response.Body.Split(Signature).Length - 1, Is.EqualTo(1), "exactly once");
        });
    }

    [Test]
    public async Task Render_ASignatureThatTheCallerPassesIsSanitized_WhereverItGoes()
    {
        // The value is HTML from outside the service (a caller can pass anything): it is cleaned both where the placeholder is replaced and where it is appended.
        var passed = new Dictionary<string, string> { ["signature"] = "<p onclick=\"x()\">Ahoj</p><script>alert(1)</script>" };
        SystemTemplate("Předmět", "<div>{{signature}}</div>");
        var (placeholder, _, _) = await _service.RenderAsync("signed", _campId, new Dictionary<string, string>(passed));
        CampTemplate("Předmět", "<p>Dobrý den</p>", isHtmlMode: true);

        var (appended, _, _) = await _service.RenderAsync("signed", _campId, new Dictionary<string, string>(passed));

        Assert.Multiple(() =>
        {
            Assert.That(placeholder!.Body, Is.EqualTo("<div><p>Ahoj</p></div>"));
            Assert.That(appended!.Body, Is.EqualTo("<p>Dobrý den</p><p>Ahoj</p>"));
        });
        _signatures.Verify(s => s.RenderForCampAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // === The fallback of the callers ===

    [Test]
    public async Task GetSignatureHtml_IsTheHtmlOfTheSignatureOfTheCamp()
    {
        Assert.That(await _service.GetSignatureHtmlAsync(_campId), Is.EqualTo(Signature));
    }

    [Test]
    public async Task AppendSignature_PutsItBelowAFallbackTextAfterABlankLine()
    {
        var body = await _service.AppendSignatureAsync("Dobrý den,<br>\nvaše přihláška byla přijata.", _campId);

        Assert.That(body, Is.EqualTo($"Dobrý den,<br>\nvaše přihláška byla přijata.<br>\n<br>\n{Signature}"));
    }

    [Test]
    public async Task AppendSignature_WhenThereIsNoSignature_LeavesTheFallbackAsItIs()
    {
        _signatures.Setup(s => s.RenderForCampAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(EmailSignature.None);

        Assert.That(await _service.AppendSignatureAsync("Text", _campId), Is.EqualTo("Text"));
    }

    // === EmailSignatureHtml.Append ===

    [TestCase("<p>x</p>", "<s/>", false, "<p>x</p><s/>")]
    [TestCase("<p>x</p>", "<s/>", true, "<p>x</p><br>\n<br>\n<s/>")]
    [TestCase("<body><p>x</p></body>", "<s/>", false, "<body><p>x</p><s/></body>")]
    [TestCase("<BODY><p>x</p></BODY>", "<s/>", true, "<BODY><p>x</p><br>\n<br>\n<s/></BODY>")]
    [TestCase("<p>x</p>", "", true, "<p>x</p>")]
    [TestCase("<p>x</p>", null, true, "<p>x</p>")]
    [TestCase("", "<s/>", false, "<s/>")]
    public void Append_PutsTheSignatureAtTheEndOrBeforeTheClosingBody(string body, string? signature, bool separate, string expected)
    {
        Assert.That(EmailSignatureHtml.Append(body, signature, separate), Is.EqualTo(expected));
    }

    [Test]
    public void Append_TheLastClosingBodyWins()
    {
        // A "</body>" quoted inside the content of the first part is not where the document ends.
        var body = "<body><pre>&lt;/body&gt;</pre></body>";

        Assert.That(EmailSignatureHtml.Append(body, "<s/>", false), Is.EqualTo("<body><pre>&lt;/body&gt;</pre><s/></body>"));
    }
}
