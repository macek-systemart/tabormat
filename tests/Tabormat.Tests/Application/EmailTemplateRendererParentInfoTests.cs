using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>D-123: <c>{{campParentInfo}}</c> is an HTML variable: it goes into the body sanitized, never into the subject, and it is no missing variable.</summary>
[TestFixture]
public class EmailTemplateRendererParentInfoTests
{
    private Mock<IEmailTemplateRepository> _templates = null!;
    private EmailTemplateRendererService _service = null!;

    private const string ParentInfoVariable = "campParentInfo";

    private readonly Guid _campId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        _templates = new Mock<IEmailTemplateRepository>();
        var campTemplates = new Mock<ICampEmailTemplateRepository>();
        campTemplates.Setup(c => c.GetByCampIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new List<CampEmailTemplate>());
        var signatures = new Mock<IEmailSignatureService>();
        signatures.Setup(s => s.RenderForCampAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(new EmailSignature(string.Empty));
        _service = new EmailTemplateRendererService(
            _templates.Object, campTemplates.Object, Mock.Of<IApplicationRepository>(), signatures.Object, Mock.Of<IBrandingService>(),
            Options.Create(new FrontendSettings { BaseUrl = "http://localhost:5081" }));
    }

    private void Template(string subject, string body) =>
        _templates.Setup(t => t.GetByCodeAsync("info", It.IsAny<CancellationToken>())).ReturnsAsync(new EmailTemplate
        {
            Id = Guid.NewGuid(), Code = "info", Name = "info", Subject = subject, Body = body, IsSystem = true,
            CreatedAt = TestEntities.Anchor, UpdatedAt = TestEntities.Anchor
        });

    private Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> RenderAsync(string? parentInfo)
    {
        var values = new Dictionary<string, string> { ["childName"] = "Jan" };
        if (parentInfo is not null)
        {
            values[ParentInfoVariable] = parentInfo;
        }

        return _service.RenderAsync("info", _campId, values);
    }

    [Test]
    public async Task TheVariable_IsInsertedAsHtml_AndSanitized()
    {
        Template("Předmět", "<div>{{campParentInfo}}</div>");

        var (response, error, status) = await RenderAsync("<p>Sraz v <b>8:00</b> u školy.</p><script>alert(1)</script>");

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Body, Does.Contain("<p>Sraz v <b>8:00</b> u školy.</p>"), "the HTML of the organizer is HTML, not text");
            Assert.That(response.Body, Does.Not.Contain("<script").And.Not.Contain("alert(1)"));
        });
    }

    [Test]
    public async Task AnEmptyText_LeavesNothingInTheEmail()
    {
        Template("Předmět", "<p>Dobrý den</p><div>{{campParentInfo}}</div>");

        var (response, _, status) = await RenderAsync(string.Empty);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo("<p>Dobrý den</p><div></div>"));
    }

    [Test]
    public async Task TheVariableTheCallerDidNotPass_IsReported_SoEveryRenderPathAddsTheCampVariables()
    {
        Template("Předmět", "<div>{{campParentInfo}}</div>");

        var (_, error, status) = await RenderAsync(parentInfo: null);

        Assert.That(status, Is.Not.EqualTo(200), "the callers add it with AddTo (a template of an e-mail without an event passes an empty value); an unpassed variable is reported");
        Assert.That(error, Does.Contain("campParentInfo"));
    }

    [Test]
    public async Task InTheSubject_TheVariableIsEmpty_NotTheTagsOfTheText()
    {
        Template("Informace {{campParentInfo}}k akci", "<div>{{campParentInfo}}</div>");

        var (response, _, _) = await RenderAsync("<p>Sraz v 8:00.</p>");

        Assert.That(response!.Subject, Is.EqualTo("Informace k akci"));
    }

    [Test]
    public async Task APlaceholderTypedIntoTheText_IsNeitherReplacedNorReported()
    {
        Template("Předmět", "<div>{{campParentInfo}}</div>");

        var (response, _, status) = await RenderAsync("<p>{{childName}} {{unknown}}</p>");

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo("<div><p>{{childName}} {{unknown}}</p></div>"));
    }
}
