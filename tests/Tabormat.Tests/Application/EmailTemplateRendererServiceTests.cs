using Tabormat.Application;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Options;
using Moq;

using CampApplication = Tabormat.Domain.Entities.Application;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class EmailTemplateRendererServiceTests
{
    private Mock<IEmailTemplateRepository> _emailTemplateRepoMock = null!;
    private Mock<ICampEmailTemplateRepository> _campEmailTemplateRepoMock = null!;
    private Mock<IApplicationRepository> _applicationRepoMock = null!;
    private Mock<IBrandingService> _brandingMock = null!;
    private EmailTemplateRendererService _service = null!;

    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _systemTemplateId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _parentId = Guid.NewGuid();

    private EmailTemplate _systemTemplate = null!;

    [SetUp]
    public void Setup()
    {
        _emailTemplateRepoMock = new Mock<IEmailTemplateRepository>();
        _campEmailTemplateRepoMock = new Mock<ICampEmailTemplateRepository>();
        _applicationRepoMock = new Mock<IApplicationRepository>();
        _brandingMock = new Mock<IBrandingService>();
        _brandingMock.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(BrandInfo.Neutral);
        var frontendSettings = Options.Create(new FrontendSettings { BaseUrl = "http://localhost:5081" });
        _service = new EmailTemplateRendererService(
            _emailTemplateRepoMock.Object,
            _campEmailTemplateRepoMock.Object,
            _applicationRepoMock.Object,
            EmailSignatureDefaults.None(),
            _brandingMock.Object,
            frontendSettings);

        _systemTemplate = new EmailTemplate
        {
            Id = _systemTemplateId,
            Code = "application_confirmed",
            Name = "Potvrzení přihlášky",
            Subject = "Potvrzení přihlášky na {{campName}}",
            Body = "Dobrý den,\n\npotvrzujeme přijetí přihlášky dítěte {{childName}} {{childSurname}} na tábor {{campName}} ({{campStartDate}} – {{campEndDate}}).\n\nS pozdravem,\n{{organizerName}}",
            AvailableVariables = new[] { "childName", "childSurname", "campName", "campStartDate", "campEndDate", "organizerName", "organizerEmail", "organizerPhone" },
            IsSystem = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("application_confirmed", It.IsAny<CancellationToken>()))
            .ReturnsAsync(_systemTemplate);

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>());
    }

    #region RenderAsync - Variable Replacement

    [Test]
    public async Task RenderAsync_AllVariablesProvided_ReplacesAllVariables()
    {
        var variables = CreateFullVariables();

        var (response, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Subject, Is.EqualTo("Potvrzení přihlášky na Letní tábor 2026"));
        Assert.That(response.Body, Does.Not.Contain("{{"));
        Assert.That(response.Body, Does.Contain("Jan Novák"));
        Assert.That(response.Body, Does.Contain("Letní tábor 2026 (01.07.2026 – 15.07.2026)"));
        Assert.That(response.Body, Does.EndWith("Tábory s.r.o."));
    }

    [Test]
    public async Task RenderAsync_MultipleOccurrencesOfSameVariable_AllReplaced()
    {
        var template = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "test_template",
            Subject = "{{campName}} - {{campName}}",
            Body = "{{campName}} je super, {{campName}} je nejlepší",
            AvailableVariables = new[] { "campName" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("test_template", It.IsAny<CancellationToken>()))
            .ReturnsAsync(template);

        var variables = new Dictionary<string, string> { { "campName", "Tábor" } };

        var (response, _, _) = await _service.RenderAsync("test_template", _campId, variables);

        Assert.That(response!.Subject, Is.EqualTo("Tábor - Tábor"));
        Assert.That(response.Body, Is.EqualTo("Tábor je super, Tábor je nejlepší"));
    }

    #endregion

    #region RenderAsync - Missing Variables

    [Test]
    public async Task RenderAsync_MissingVariable_Returns400WithError()
    {
        var variables = new Dictionary<string, string>
        {
            { "campName", "Letní tábor 2026" }
            // Missing: childName, childSurname, campStartDate, campEndDate, organizerName
        };

        var (response, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Chybějící proměnné: {{childName}}, {{childSurname}}, {{campStartDate}}, {{campEndDate}}, {{organizerName}}"));
    }

    [Test]
    public async Task RenderAsync_MissingVariable_ErrorListsUnreplacedVariables()
    {
        var variables = new Dictionary<string, string>
        {
            { "campName", "Letní tábor 2026" },
            { "childName", "Jan" },
            { "childSurname", "Novák" },
            { "campStartDate", "01.07.2026" },
            { "campEndDate", "15.07.2026" }
            // Missing: organizerName
        };

        var (_, error, _) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(error, Is.EqualTo("Chybějící proměnné: {{organizerName}}"));
    }

    [Test]
    public async Task RenderAsync_EmptyVariableValue_ReplacesPlaceholderWithEmptyString()
    {
        var template = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "phone_template",
            Subject = "Kontakt",
            Body = "Tel: {{organizerPhone}}",
            AvailableVariables = new[] { "organizerPhone" },
            IsSystem = true
        };
        _emailTemplateRepoMock.Setup(x => x.GetByCodeAsync("phone_template", It.IsAny<CancellationToken>()))
            .ReturnsAsync(template);

        var (response, error, statusCode) = await _service.RenderAsync(
            "phone_template", _campId, new Dictionary<string, string> { ["organizerPhone"] = string.Empty });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Body, Is.EqualTo("Tel: "));
    }

    #endregion

    #region RenderAsync - Template Not Found

    [Test]
    public async Task RenderAsync_TemplateCodeNotFound_Returns404()
    {
        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("nonexistent", It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailTemplate?)null);

        var variables = new Dictionary<string, string>();

        var (response, error, statusCode) = await _service.RenderAsync("nonexistent", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("E-mailová šablona s kódem 'nonexistent' nenalezena."));
    }

    #endregion

    #region RenderAsync - Per-Camp Template Priority

    [Test]
    public async Task RenderAsync_ActiveCampTemplate_UsesCampTemplateInsteadOfSystem()
    {
        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Vlastní předmět: {{campName}}",
            Body = "Vlastní tělo pro {{childName}} {{childSurname}}",
            IsActive = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var variables = new Dictionary<string, string>
        {
            { "campName", "Letní tábor 2026" },
            { "childName", "Jan" },
            { "childSurname", "Novák" }
        };

        var (response, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Vlastní předmět: Letní tábor 2026"));
        Assert.That(response.Body, Is.EqualTo("Vlastní tělo pro Jan Novák"));
    }

    [Test]
    public async Task RenderAsync_InactiveCampTemplate_FallsBackToSystemTemplate()
    {
        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Vlastní předmět: {{campName}}",
            Body = "Vlastní tělo pro {{childName}} {{childSurname}}",
            IsActive = false,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var variables = CreateFullVariables();

        var (response, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Potvrzení přihlášky na Letní tábor 2026"));
    }

    [Test]
    public async Task RenderAsync_NoCampTemplate_UsesSystemTemplate()
    {
        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>());

        var variables = CreateFullVariables();

        var (response, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Potvrzení přihlášky na Letní tábor 2026"));
    }

    [Test]
    public async Task RenderAsync_CampTemplateForDifferentTemplate_UsesSystemTemplate()
    {
        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = Guid.NewGuid(), // Different template ID
            Subject = "Different template subject",
            Body = "Different template body",
            IsActive = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var variables = CreateFullVariables();

        var (response, _, _) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(response!.Subject, Is.EqualTo("Potvrzení přihlášky na Letní tábor 2026"));
    }

    #endregion

    #region GetPreviewAsync - Real Data

    [Test]
    public async Task GetPreviewAsync_ValidApplication_ReturnsRenderedPreview()
    {
        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, error, statusCode) = await _service.GetPreviewAsync("application_confirmed", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Subject, Does.Not.Contain("{{"));
        Assert.That(response.Body, Does.Not.Contain("{{"));
    }

    [Test]
    public async Task GetPreviewAsync_ValidApplication_UsesCampData()
    {
        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, _) = await _service.GetPreviewAsync("application_confirmed", _campId, _applicationId);

        Assert.That(response!.Subject, Does.Contain("Letní tábor 2026"));
        Assert.That(response.Body, Does.Contain("Letní tábor 2026"));
        Assert.That(response.Body, Does.Contain("01.07.2026"));
        Assert.That(response.Body, Does.Contain("15.07.2026"));
    }

    [Test]
    public async Task GetPreviewAsync_ValidApplication_UsesOrganizerData()
    {
        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, _) = await _service.GetPreviewAsync("application_confirmed", _campId, _applicationId);

        Assert.That(response!.Body, Does.Contain("Tábory s.r.o."));
    }

    [Test]
    public async Task GetPreviewAsync_ApplicationNotFound_Returns404()
    {
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await _service.GetPreviewAsync("application_confirmed", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(EmailTemplateRendererService.PreviewApplicationNotFoundError));
    }

    // D-114: the application of another event, the one that does not exist and an unsent draft are told the same way (404, the same text), so ids cannot be probed.
    [TestCase(EventType.Camp)]
    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task GetPreviewAsync_ApplicationNotBelongingToCamp_IsToldAsNotFound(EventType eventType)
    {
        var differentCampId = Guid.NewGuid();
        var application = CreateApplicationWithCampAndOrganizer();
        application.Camp.EventType = eventType;
        application.CampId = differentCampId;
        application.Camp.Id = differentCampId;

        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, error, statusCode) = await _service.GetPreviewAsync("application_confirmed", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(EmailTemplateRendererService.PreviewApplicationNotFoundError));
    }

    [Test]
    public async Task GetPreviewAsync_UnsentDraftApplication_IsToldAsNotFound()
    {
        var application = CreateApplicationWithCampAndOrganizer();
        application.SubmittedAt = null;
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, error, statusCode) = await _service.GetPreviewAsync("application_confirmed", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(EmailTemplateRendererService.PreviewApplicationNotFoundError));
    }

    [Test]
    public async Task GetPreviewAsync_TemplateNotFound_Returns404()
    {
        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("nonexistent_code", It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailTemplate?)null);

        var (response, error, statusCode) = await _service.GetPreviewAsync("nonexistent_code", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("E-mailová šablona s kódem 'nonexistent_code' nenalezena."));
    }

    [Test]
    public async Task GetPreviewAsync_WithCampTemplate_UsesCampTemplate()
    {
        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Vlastní: {{campName}}",
            Body = "Vlastní tělo {{organizerName}}",
            IsActive = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var (response, _, statusCode) = await _service.GetPreviewAsync("application_confirmed", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Vlastní: Letní tábor 2026"));
        Assert.That(response.Body, Is.EqualTo("Vlastní tělo Tábory s.r.o."));
    }

    [Test]
    public async Task GetPreviewAsync_RejectionTemplate_UsesRejectionReason()
    {
        var rejectionTemplate = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "application_rejected",
            Name = "Zamítnutí přihlášky",
            Subject = "Přihláška zamítnuta",
            Body = "Důvod: {{rejectionReason}}",
            AvailableVariables = new[] { "rejectionReason" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("application_rejected", It.IsAny<CancellationToken>()))
            .ReturnsAsync(rejectionTemplate);

        var application = CreateApplicationWithCampAndOrganizer();
        application.RejectionReason = "Plná kapacita";
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, statusCode) = await _service.GetPreviewAsync("application_rejected", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Does.Contain("Plná kapacita"));
    }

    #endregion

    #region RenderAsync - Edge Cases

    [Test]
    public async Task RenderAsync_TemplateWithNoVariables_ReturnsAsIs()
    {
        var template = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "plain_template",
            Subject = "Prostý předmět",
            Body = "Prostý text bez proměnných",
            AvailableVariables = Array.Empty<string>(),
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("plain_template", It.IsAny<CancellationToken>()))
            .ReturnsAsync(template);

        var variables = new Dictionary<string, string>();

        var (response, error, statusCode) = await _service.RenderAsync("plain_template", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Prostý předmět"));
        Assert.That(response.Body, Is.EqualTo("Prostý text bez proměnných"));
    }

    [Test]
    public async Task RenderAsync_ExtraVariablesProvided_IgnoresExtras()
    {
        var template = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "simple_template",
            Subject = "Předmět: {{campName}}",
            Body = "Tělo",
            AvailableVariables = new[] { "campName" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("simple_template", It.IsAny<CancellationToken>()))
            .ReturnsAsync(template);

        var variables = new Dictionary<string, string>
        {
            { "campName", "Tábor" },
            { "extraVariable", "Extra" }
        };

        var (response, _, statusCode) = await _service.RenderAsync("simple_template", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Předmět: Tábor"));
    }

    [Test]
    public async Task RenderAsync_VariableValueContainsBraces_DoesNotCauseIssues()
    {
        var template = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "brace_test",
            Subject = "{{campName}}",
            Body = "Tělo",
            AvailableVariables = new[] { "campName" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("brace_test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(template);

        var variables = new Dictionary<string, string>
        {
            { "campName", "Tábor {test}" }
        };

        var (response, _, statusCode) = await _service.RenderAsync("brace_test", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Tábor {test}"));
    }

    #endregion

    #region GetSamplePreviewAsync - Without Application

    [Test]
    public async Task GetSamplePreviewAsync_RendersCampAndOrganizerDataWithPlaceholders()
    {
        var camp = CreateApplicationWithCampAndOrganizer().Camp;

        var (response, error, statusCode) = await _service.GetSamplePreviewAsync("application_confirmed", camp);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(error, Is.Null);
            Assert.That(response!.Subject, Is.EqualTo("Potvrzení přihlášky na Letní tábor 2026"));
            Assert.That(response.Body, Is.EqualTo(
                "Dobrý den,\n\npotvrzujeme přijetí přihlášky dítěte [childName] [childSurname] na tábor Letní tábor 2026 " +
                "(01.07.2026 – 15.07.2026).\n\nS pozdravem,\nTábory s.r.o."));
        });
        _applicationRepoMock.VerifyNoOtherCalls();
    }

    // Every variable an application preview provides must be provided here too, otherwise RenderAsync answers
    // 400 "Chybějící proměnné" for templates that use it.
    [Test]
    public async Task GetSamplePreviewAsync_ProvidesEveryPreviewVariable()
    {
        var camp = CreateApplicationWithCampAndOrganizer().Camp;
        var variableNames = new[]
        {
            "childName", "childSurname", "campName", "campStartDate", "campEndDate", "campTerm", "paymentNote", "organizerName",
            "organizerEmail", "organizerPhone", "rejectionReason", "amount", "currency", "dueDate", "invoiceUrl", "cancelReason",
            "refundReason", "documentName", "completionMessage", "subject", "body", "applicationUrl", "parentApplicationUrl"
        };
        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("all_variables", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailTemplate
            {
                Id = Guid.NewGuid(),
                Code = "all_variables",
                Name = "Všechny proměnné",
                Subject = "Náhled",
                Body = string.Join("|", variableNames.Select(v => $"{{{{{v}}}}}")),
                AvailableVariables = variableNames,
                IsSystem = true,
                CreatedAt = TestEntities.Anchor,
                UpdatedAt = TestEntities.Anchor
            });

        var (response, error, statusCode) = await _service.GetSamplePreviewAsync("all_variables", camp);

        Assert.That(statusCode, Is.EqualTo(200), error);
        var values = response!.Body.Split('|');
        Assert.Multiple(() =>
        {
            Assert.That(values, Has.Length.EqualTo(variableNames.Length));
            Assert.That(values[Array.IndexOf(variableNames, "applicationUrl")], Is.EqualTo($"http://localhost:5081/organizer/camps/{_campId}"));
            Assert.That(values[Array.IndexOf(variableNames, "parentApplicationUrl")], Is.EqualTo("http://localhost:5081/parent/applications"));
            Assert.That(values[Array.IndexOf(variableNames, "organizerEmail")], Is.EqualTo("info@tabory.cz"));
        });
    }

    // B-146: the term as the app shows it (one date for a one-day event, D-051) and the approval's sentence about paying,
    // which must not promise an invoice for a free event (D-052).
    [TestCase(5000, 14, "01.07.2026 – 15.07.2026",
        "V nejbližší době Vám zašleme fakturu k úhradě a případné další pokyny. Sledujte prosím svůj e-mail.")]
    [TestCase(0, 0, "01.07.2026",
        "Účast je zdarma, nic neplatíte. Případné další pokyny Vám pošleme e-mailem, sledujte ho prosím.")]
    public async Task GetSamplePreviewAsync_FillsTheCampTermAndThePaymentNote(decimal price, int days, string term, string note)
    {
        var camp = CreateApplicationWithCampAndOrganizer().Camp;
        camp.Price = price;
        camp.EndDate = camp.StartDate.AddDays(days);
        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("term_and_note", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailTemplate
            {
                Id = Guid.NewGuid(),
                Code = "term_and_note",
                Name = "Termín a platba",
                Subject = "Náhled",
                Body = "{{campTerm}}|{{paymentNote}}|{{campStartDate}}|{{campEndDate}}",
                AvailableVariables = new[] { "campTerm", "paymentNote", "campStartDate", "campEndDate" },
                IsSystem = true,
                CreatedAt = TestEntities.Anchor,
                UpdatedAt = TestEntities.Anchor
            });

        var (response, error, statusCode) = await _service.GetSamplePreviewAsync("term_and_note", camp);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Body.Split('|'), Is.EqualTo(new[]
        {
            term, note, "01.07.2026", camp.EndDate.ToString("dd.MM.yyyy")
        }));
    }

    // D-123: the preview of a template shows the information for parents of the event as it will be e-mailed (sanitized HTML); an event without one leaves nothing.
    [TestCase("<p>Sraz v <b>8:00</b>.</p><script>alert(1)</script>", "<p>Sraz v <b>8:00</b>.</p>")]
    [TestCase(null, "")]
    public async Task GetSamplePreviewAsync_FillsTheParentInfoOfTheEventAsSanitizedHtml(string? parentInfo, string expected)
    {
        var camp = CreateApplicationWithCampAndOrganizer().Camp;
        camp.ParentInfoHtml = parentInfo;
        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("parent_info", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailTemplate
            {
                Id = Guid.NewGuid(),
                Code = "parent_info",
                Name = "Informace pro rodiče",
                Subject = "Náhled",
                Body = "<div>{{campParentInfo}}</div>",
                AvailableVariables = new[] { "campParentInfo" },
                IsSystem = true,
                CreatedAt = TestEntities.Anchor,
                UpdatedAt = TestEntities.Anchor
            });

        var (response, error, statusCode) = await _service.GetSamplePreviewAsync("parent_info", camp);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Body, Is.EqualTo($"<div>{expected}</div>"));
    }

    [Test]
    public async Task GetSamplePreviewAsync_TemplateNotFound_Returns404()
    {
        var camp = CreateApplicationWithCampAndOrganizer().Camp;

        var (response, error, statusCode) = await _service.GetSamplePreviewAsync("nonexistent_code", camp);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("E-mailová šablona s kódem 'nonexistent_code' nenalezena."));
        Assert.That(response, Is.Null);
    }

    #endregion

    #region GetPreviewAsync - Placeholder Variables

    [Test]
    public async Task GetPreviewAsync_ChildNameNotOnEntity_UsesPlaceholder()
    {
        var simpleTemplate = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "child_test",
            Subject = "Test",
            Body = "Dítě: {{childName}} {{childSurname}}",
            AvailableVariables = new[] { "childName", "childSurname" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("child_test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(simpleTemplate);

        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, statusCode) = await _service.GetPreviewAsync("child_test", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Does.Contain("[childName]"));
        Assert.That(response.Body, Does.Contain("[childSurname]"));
    }

    [Test]
    public async Task GetPreviewAsync_InvoiceVariables_UsePlaceholders()
    {
        var invoiceTemplate = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "invoice_test",
            Subject = "Faktura",
            Body = "Částka: {{amount}}, Splatnost: {{dueDate}}, URL: {{invoiceUrl}}",
            AvailableVariables = new[] { "amount", "dueDate", "invoiceUrl" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("invoice_test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoiceTemplate);

        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, statusCode) = await _service.GetPreviewAsync("invoice_test", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Does.Contain("[amount]"));
        Assert.That(response.Body, Does.Contain("[dueDate]"));
        Assert.That(response.Body, Does.Contain("[invoiceUrl]"));
    }

    [Test]
    public async Task GetPreviewAsync_DocumentVariable_UsesPlaceholder()
    {
        var docTemplate = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "doc_test",
            Subject = "Dokument",
            Body = "Dokument: {{documentName}}",
            AvailableVariables = new[] { "documentName" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("doc_test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(docTemplate);

        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, statusCode) = await _service.GetPreviewAsync("doc_test", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Does.Contain("[documentName]"));
    }

    [Test]
    public async Task GetPreviewAsync_NullRejectionReason_UsesEmptyString()
    {
        var rejTemplate = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "rej_test",
            Subject = "Test",
            Body = "Důvod: {{rejectionReason}}",
            AvailableVariables = new[] { "rejectionReason" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("rej_test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(rejTemplate);

        var application = CreateApplicationWithCampAndOrganizer();
        application.RejectionReason = null;
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, statusCode) = await _service.GetPreviewAsync("rej_test", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo("Důvod: "));
    }

    #endregion

    #region DI Registration

    #endregion

    #region URL Building

    [Test]
    public void BuildOrganizerApplicationUrl_ReturnsCorrectUrl()
    {
        var campId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();

        var url = _service.BuildOrganizerApplicationUrl(campId, applicationId);

        Assert.That(url, Is.EqualTo($"http://localhost:5081/organizer/camps/{campId}/participants/{applicationId}"));
    }

    [Test]
    public void BuildParentApplicationUrl_ReturnsCorrectUrl()
    {
        var applicationId = Guid.NewGuid();

        var url = _service.BuildParentApplicationUrl(applicationId);

        Assert.That(url, Is.EqualTo($"http://localhost:5081/parent/applications/{applicationId}"));
    }

    [Test]
    public void BuildOrganizerApplicationUrl_TrimsTrailingSlashFromBaseUrl()
    {
        var frontendSettings = Options.Create(new FrontendSettings { BaseUrl = "http://localhost:5081/" });
        var service = new EmailTemplateRendererService(
            _emailTemplateRepoMock.Object,
            _campEmailTemplateRepoMock.Object,
            _applicationRepoMock.Object,
            EmailSignatureDefaults.None(),
            _brandingMock.Object,
            frontendSettings);

        var campId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();

        var url = service.BuildOrganizerApplicationUrl(campId, applicationId);

        Assert.That(url, Does.Not.Contain("//organizer"));
        Assert.That(url, Is.EqualTo($"http://localhost:5081/organizer/camps/{campId}/participants/{applicationId}"));
    }

    [Test]
    public async Task GetPreviewAsync_ApplicationUrlVariables_ArePopulated()
    {
        var urlTemplate = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "url_test",
            Subject = "Test",
            Body = "Organizer: {{applicationUrl}} Parent: {{parentApplicationUrl}}",
            AvailableVariables = new[] { "applicationUrl", "parentApplicationUrl" },
            IsSystem = true
        };

        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync("url_test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(urlTemplate);

        var application = CreateApplicationWithCampAndOrganizer();
        _applicationRepoMock
            .Setup(x => x.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, _, statusCode) = await _service.GetPreviewAsync("url_test", _campId, _applicationId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Does.Contain($"/organizer/camps/{_campId}/participants/{_applicationId}"));
        Assert.That(response.Body, Does.Contain($"/parent/applications/{_applicationId}"));
    }

    #endregion

    #region RenderAsync - Text Mode (IsHtmlMode=false)

    [Test]
    public async Task RenderAsync_CampTemplateTextMode_ConvertsNewlinesToBr()
    {
        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Vlastní předmět: {{campName}}",
            Body = "Řádek 1\nŘádek 2\nŘádek 3",
            IsHtmlMode = false,
            IsActive = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var variables = new Dictionary<string, string>
        {
            { "campName", "Letní tábor 2026" }
        };

        var (response, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Does.Contain("<br>"));
        Assert.That(response.Body, Does.Contain("Řádek 1"));
        Assert.That(response.Body, Does.Contain("Řádek 2"));
    }

    [Test]
    public async Task RenderAsync_CampTemplateTextMode_HtmlEncodes()
    {
        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "{{campName}}",
            Body = "Text with <b>HTML tags</b> & special chars",
            IsHtmlMode = false,
            IsActive = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var variables = new Dictionary<string, string>
        {
            { "campName", "Tábor" }
        };

        var (response, _, _) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(response!.Body, Does.Contain("&lt;b&gt;"));
        Assert.That(response.Body, Does.Contain("&amp;"));
        Assert.That(response.Body, Does.Not.Contain("<b>"));
    }

    [Test]
    public async Task RenderAsync_CampTemplateHtmlMode_DoesNotConvert()
    {
        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "{{campName}}",
            Body = "<p>HTML body for {{campName}}</p>",
            IsHtmlMode = true,
            IsActive = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var variables = new Dictionary<string, string>
        {
            { "campName", "Tábor" }
        };

        var (response, _, _) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(response!.Body, Is.EqualTo("<p>HTML body for Tábor</p>"));
    }

    [Test]
    public async Task RenderAsync_CampTemplateTextMode_ReplacesVariablesAfterConversion()
    {
        var campTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "{{campName}}",
            Body = "Dítě: {{childName}}\nTábor: {{campName}}",
            IsHtmlMode = false,
            IsActive = true,
            CreatedAt = TestEntities.Anchor,
            UpdatedAt = TestEntities.Anchor
        };

        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { campTemplate });

        var variables = new Dictionary<string, string>
        {
            { "childName", "Jan" },
            { "campName", "Tábor" }
        };

        var (response, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Does.Contain("Jan"));
        Assert.That(response.Body, Does.Contain("Tábor"));
        Assert.That(response.Body, Does.Contain("<br>"));
    }

    [Test]
    public async Task RenderAsync_NoCampTemplate_UsesSystemHtmlBody()
    {
        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>());

        var variables = CreateFullVariables();

        var (response, _, _) = await _service.RenderAsync("application_confirmed", _campId, variables);

        // System template body is NOT text-converted (it's already HTML)
        Assert.That(response!.Body, Does.Not.Contain("<br>"));
    }

    #endregion

    #region RenderAsync - Encoding and sanitizing (B-002)

    private void SetupSystemTemplate(string code, string subject, string body)
    {
        _emailTemplateRepoMock
            .Setup(x => x.GetByCodeAsync(code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailTemplate
            {
                Id = _systemTemplateId,
                Code = code,
                Name = code,
                Subject = subject,
                Body = body,
                IsSystem = true,
                CreatedAt = TestEntities.Anchor,
                UpdatedAt = TestEntities.Anchor
            });
    }

    private void SetupCampTemplate(string subject, string body, bool isHtmlMode)
    {
        _campEmailTemplateRepoMock
            .Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    CampId = _campId,
                    EmailTemplateId = _systemTemplateId,
                    Subject = subject,
                    Body = body,
                    IsHtmlMode = isHtmlMode,
                    IsActive = true,
                    CreatedAt = TestEntities.Anchor,
                    UpdatedAt = TestEntities.Anchor
                }
            });
    }

    // Values a parent or an organizer can enter (child names, reasons, camp and organizer data, document names).
    private static readonly string[] UserEnteredVariables =
    [
        "childName", "childSurname", "campName", "organizerName", "organizerEmail", "organizerPhone",
        "rejectionReason", "completionMessage", "cancelReason", "refundReason", "documentName", "subject"
    ];

    private static readonly (string Payload, string Encoded)[] HtmlPayloads =
    [
        ("<script>alert(1)</script>", "&lt;script&gt;alert(1)&lt;/script&gt;"),
        ("<img src=x onerror=alert(1)>", "&lt;img src=x onerror=alert(1)&gt;"),
        ("\"><a href=\"javascript:alert(1)\">klik</a>", "&quot;&gt;&lt;a href=&quot;javascript:alert(1)&quot;&gt;klik&lt;/a&gt;"),
        ("' onmouseover='alert(1)", "&#39; onmouseover=&#39;alert(1)"),
        ("Tom & Jerry", "Tom &amp; Jerry")
    ];

    private static IEnumerable<TestCaseData> HtmlPayloadCases() =>
        from variable in UserEnteredVariables
        from payload in HtmlPayloads
        select new TestCaseData(variable, payload.Payload, payload.Encoded);

    [TestCaseSource(nameof(HtmlPayloadCases))]
    public async Task RenderAsync_VariableValueWithHtml_IsEncodedInTheBody(string variable, string payload, string encoded)
    {
        SetupSystemTemplate("encoding_test", "Předmět",
            $"<p>{{{{{variable}}}}}</p><a href=\"mailto:{{{{{variable}}}}}\" title='{{{{{variable}}}}}'>Napsat</a>");

        var (response, error, statusCode) = await _service.RenderAsync("encoding_test", _campId,
            new Dictionary<string, string> { [variable] = payload });

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo($"<p>{encoded}</p><a href=\"mailto:{encoded}\" title='{encoded}'>Napsat</a>"));
    }

    [Test]
    public async Task RenderAsync_Subject_IsPlainTextWithoutLineBreaks()
    {
        SetupSystemTemplate("subject_test", "Přihláška: {{campName}}", "<p>{{campName}}</p>");

        var (response, _, statusCode) = await _service.RenderAsync("subject_test", _campId,
            new Dictionary<string, string> { ["campName"] = "Tábor <Léto> & spol.\r\nBcc: obet@example.com" });

        Assert.That(statusCode, Is.EqualTo(200));
        // Plain text: not HTML-encoded (the subject line would show "&amp;"), but no header injection.
        Assert.That(response!.Subject, Is.EqualTo("Přihláška: Tábor <Léto> & spol. Bcc: obet@example.com"));
        Assert.That(response.Body, Is.EqualTo("<p>Tábor &lt;Léto&gt; &amp; spol.\r\nBcc: obet@example.com</p>"));
    }

    [Test]
    public async Task RenderAsync_OrganizerSubjectWithLineBreaks_StripsThem()
    {
        SetupCampTemplate("Informace\r\nBcc: obet@example.com\n", "Text", isHtmlMode: false);

        var (response, _, statusCode) = await _service.RenderAsync("application_confirmed", _campId, CreateFullVariables());

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Informace Bcc: obet@example.com"));
    }

    [Test]
    public async Task RenderAsync_VariableValueContainingPlaceholders_IsInsertedLiterally()
    {
        // A parent-entered value must not pull in other variables, nor fail the render as a "missing" variable.
        SetupSystemTemplate("placeholder_test", "{{childName}}", "<p>{{childName}} – {{organizerEmail}}</p>");

        var (response, error, statusCode) = await _service.RenderAsync("placeholder_test", _campId,
            new Dictionary<string, string>
            {
                ["childName"] = "{{organizerEmail}} {{neznama}}",
                ["organizerEmail"] = "info@tabory.cz"
            });

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("{{organizerEmail}} {{neznama}}"));
        Assert.That(response.Body, Is.EqualTo("<p>{{organizerEmail}} {{neznama}} – info@tabory.cz</p>"));
    }

    [Test]
    public async Task RenderAsync_BodyVariable_IsInsertedAsSanitizedHtml()
    {
        // The bulk e-mail body is HTML by contract (the organizer's text converted to HTML) - sanitized, not encoded.
        SetupSystemTemplate("bulk_test", "{{subject}}", "<div>{{body}}</div>");

        var (response, _, statusCode) = await _service.RenderAsync("bulk_test", _campId, new Dictionary<string, string>
        {
            ["subject"] = "Informace",
            ["body"] = "Ahoj<br>\n<strong>světe</strong> &amp; vítejte<script>alert(1)</script>" +
                       "<a href=\"javascript:alert(1)\" onclick=\"alert(2)\">odkaz</a>"
        });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo("<div>Ahoj<br>\n<strong>světe</strong> &amp; vítejte<a>odkaz</a></div>"));
    }

    [Test]
    public async Task RenderAsync_OrganizerHtmlTemplate_IsSanitizedAfterVariablesAreInserted()
    {
        SetupCampTemplate("{{campName}}",
            "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><title>{{campName}}</title>" +
            "<style>p{color:red}</style></head>\n" +
            "<body style=\"margin:0\"><table role=\"presentation\" cellpadding=\"0\" width=\"100%\"><tr><td style=\"padding:8px\">\n" +
            "<p>Dobrý den, <strong>{{childName}}</strong></p>\n" +
            "<a href=\"{{parentApplicationUrl}}\">Přihláška</a> <a href=\"mailto:{{organizerEmail}}\">Napište nám</a>\n" +
            "<script>alert(1)</script><iframe src=\"https://evil.example\"></iframe>\n" +
            "<img src=\"data:image/png;base64,AAAA\" alt=\"logo\" onerror=\"alert(1)\">\n" +
            "<a href=\"java&#115;cript:alert(1)\">x</a>\n" +
            "<div onmouseover=\"alert(1)\" style=\"background:url(javascript:alert(1))\">y</div>\n" +
            "</td></tr></table></body></html>",
            isHtmlMode: true);

        var (response, _, statusCode) = await _service.RenderAsync("application_confirmed", _campId, new Dictionary<string, string>
        {
            ["campName"] = "Letní tábor",
            ["childName"] = "<b>Jan</b>",
            ["organizerEmail"] = "info@tabory.cz",
            ["parentApplicationUrl"] = "https://app.tabormat.cz/parent/applications/1"
        });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Body, Is.EqualTo(
            "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><title>Letní tábor</title>" +
            "</head>\n" +
            "<body style=\"margin:0\"><table role=\"presentation\" cellpadding=\"0\" width=\"100%\"><tr><td style=\"padding:8px\">\n" +
            "<p>Dobrý den, <strong>&lt;b&gt;Jan&lt;/b&gt;</strong></p>\n" +
            "<a href=\"https://app.tabormat.cz/parent/applications/1\">Přihláška</a> <a href=\"mailto:info@tabory.cz\">Napište nám</a>\n" +
            "\n" +
            "<img alt=\"logo\">\n" +
            "<a>x</a>\n" +
            "<div>y</div>\n" +
            "</td></tr></table></body></html>"));
    }

    [Test]
    public async Task RenderAsync_SystemTemplate_IsNotAlteredBeyondTheInsertedValues()
    {
        // System templates are trusted markup (seeded by migrations) and keep everything they contain.
        const string body = "<!DOCTYPE html><html><head><style>p{margin:0}</style></head><body><p>{{campName}}</p></body></html>";
        SetupSystemTemplate("system_test", "{{campName}}", body);

        var (response, _, _) = await _service.RenderAsync("system_test", _campId,
            new Dictionary<string, string> { ["campName"] = "Tábor" });

        Assert.That(response!.Body, Is.EqualTo("<!DOCTYPE html><html><head><style>p{margin:0}</style></head><body><p>Tábor</p></body></html>"));
    }

    #endregion

    #region RenderAsync - Name of the organization in the account and system e-mails

    private void AccountTemplate(string subject, string body)
    {
        _emailTemplateRepoMock.Setup(x => x.GetByCodeAsync("password-reset", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailTemplate
            {
                Id = Guid.NewGuid(), Code = "password-reset", Name = "Reset hesla", Subject = subject, Body = body,
                AvailableVariables = new[] { "resetLink", "email", "organizerName" }, IsSystem = true,
                CreatedAt = TestEntities.Anchor, UpdatedAt = TestEntities.Anchor
            });
        // An account e-mail belongs to no event: no template of an event overrides it.
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAsync(Guid.Empty, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>());
    }

    /// <summary>The brand of the instance: its one organization, or (null) the neutral brand of an instance with none or several of them.</summary>
    private void InstanceOrganization(string? name) =>
        _brandingMock.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(name is null ? BrandInfo.Neutral : new BrandInfo(name, "Zkratka", null, null));

    // The seed says no "Tabormat" in the header of the layout of the account e-mails: the caller of a password reset knows no organizer, the renderer names the organization of the instance.
    [Test]
    public async Task RenderAsync_AccountEmailWithoutTheName_HeaderNamesTheOrganizationOfTheInstance()
    {
        AccountTemplate("Reset hesla", "<h1>{{organizerName}}</h1><a href=\"{{resetLink}}\">{{email}}</a>");
        InstanceOrganization("Tábory s.r.o.");

        var (response, error, statusCode) = await _service.RenderAsync("password-reset", Guid.Empty,
            new Dictionary<string, string> { ["resetLink"] = "https://app.test/reset", ["email"] = "rodic@test.cz" });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Body, Is.EqualTo("<h1>Tábory s.r.o.</h1><a href=\"https://app.test/reset\">rodic@test.cz</a>"));
    }

    // The subject and the title of the layout name the organization too, with its full name (the short name is for the titles of the pages).
    [Test]
    public async Task RenderAsync_AccountEmailOfTheOneOrganization_SubjectAndTitleNameIt_WithItsFullName()
    {
        AccountTemplate("{{organizerName}} – reset hesla", "<title>{{organizerName}}</title><h1>{{organizerName}}</h1>");
        InstanceOrganization("Tábory s.r.o.");

        var (response, error, statusCode) = await _service.RenderAsync("password-reset", Guid.Empty, new Dictionary<string, string>());

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Subject, Is.EqualTo("Tábory s.r.o. – reset hesla"));
        Assert.That(response.Body, Is.EqualTo("<title>Tábory s.r.o.</title><h1>Tábory s.r.o.</h1>"));
    }

    [Test]
    public async Task RenderAsync_AccountEmailOfAnInstanceWithoutOrganization_HeaderNamesTheSoftware_NeverFails()
    {
        AccountTemplate("{{organizerName}} – reset hesla", "<h1>{{organizerName}}</h1>{{resetLink}}");
        InstanceOrganization(null);

        var (response, error, statusCode) = await _service.RenderAsync("password-reset", Guid.Empty,
            new Dictionary<string, string> { ["resetLink"] = "https://app.test/reset", ["email"] = "rodic@test.cz" });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Subject, Is.EqualTo("Tabormat – reset hesla"));
        Assert.That(response.Body, Does.StartWith("<h1>Tabormat</h1>"));
    }

    [Test]
    public async Task RenderAsync_AccountEmail_TheNameOfTheOrganizationIsEncodedLikeAnyValue()
    {
        AccountTemplate("Reset hesla", "<h1>{{organizerName}}</h1>");
        InstanceOrganization("Kluci & holky <script>");

        var (response, _, _) = await _service.RenderAsync("password-reset", Guid.Empty, new Dictionary<string, string>());

        Assert.That(response!.Body, Is.EqualTo("<h1>Kluci &amp; holky &lt;script&gt;</h1>"));
    }

    // The e-mails about the mailbox of one organizer pass the name of that organizer; the instance does not replace it.
    [Test]
    public async Task RenderAsync_AccountEmailWithTheNameFromTheCaller_KeepsIt_AndLooksNothingUp()
    {
        AccountTemplate("Reset hesla", "<h1>{{organizerName}}</h1>");
        InstanceOrganization("Tábory s.r.o.");

        var (response, _, _) = await _service.RenderAsync("password-reset", Guid.Empty,
            new Dictionary<string, string> { ["organizerName"] = "Oddíl Vlčata" });

        Assert.That(response!.Body, Is.EqualTo("<h1>Oddíl Vlčata</h1>"));
        _brandingMock.Verify(x => x.GetAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RenderAsync_TemplateWithoutTheName_LooksNothingUp()
    {
        AccountTemplate("Reset hesla", "<p>{{resetLink}}</p>");

        var (_, error, statusCode) = await _service.RenderAsync("password-reset", Guid.Empty,
            new Dictionary<string, string> { ["resetLink"] = "https://app.test/reset" });

        Assert.That(statusCode, Is.EqualTo(200), error);
        _brandingMock.Verify(x => x.GetAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // An e-mail of an event names the organizer of the event, which its caller always passes; a missing one is an error, not the organization of the instance.
    [Test]
    public async Task RenderAsync_EmailOfAnEventWithoutTheName_StaysAMissingVariable()
    {
        InstanceOrganization("Tábory s.r.o.");
        var variables = CreateFullVariables();
        variables.Remove("organizerName");

        var (_, error, statusCode) = await _service.RenderAsync("application_confirmed", _campId, variables);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Chybějící proměnné: {{organizerName}}"));
        _brandingMock.Verify(x => x.GetAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    #endregion

    #region Helpers

    private static Dictionary<string, string> CreateFullVariables()
    {
        return new Dictionary<string, string>
        {
            { "childName", "Jan" },
            { "childSurname", "Novák" },
            { "campName", "Letní tábor 2026" },
            { "campStartDate", "01.07.2026" },
            { "campEndDate", "15.07.2026" },
            { "organizerName", "Tábory s.r.o." },
            { "organizerEmail", "info@tabory.cz" },
            { "organizerPhone", "+420 123 456 789" }
        };
    }

    private CampApplication CreateApplicationWithCampAndOrganizer()
    {
        var organizer = TestEntities.Organizer(_userId, _organizerId, "Tábory s.r.o.", "info@tabory.cz", withUser: true);
        organizer.ContactPhone = "+420 123 456 789";
        organizer.User.Email = "organizer@test.cz";
        var camp = TestEntities.Camp(_campId, organizer, "Letní tábor 2026", new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
            capacity: 50, price: 5000m);
        var application = TestEntities.Application(_applicationId, camp, _parentId, submittedAt: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), withParent: true);
        application.Parent.Email = "parent@test.cz";
        return application;
    }

    #endregion
}
