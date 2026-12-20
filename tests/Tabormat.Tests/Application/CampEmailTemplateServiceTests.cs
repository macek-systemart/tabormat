using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class CampEmailTemplateServiceTests
{
    /// <summary>Service clock: a fixed instant, so the stored timestamps are compared exactly.</summary>
    private static readonly DateTime Now = new(2026, 4, 14, 8, 0, 0, DateTimeKind.Utc);

    private Mock<ICampEmailTemplateRepository> _campEmailTemplateRepoMock = null!;
    private Mock<IEmailTemplateRepository> _emailTemplateRepoMock = null!;
    private Mock<ICampRepository> _campRepoMock = null!;
    private Mock<IEmailTemplateRenderer> _emailTemplateRendererMock = null!;
    private CampEmailTemplateService _service = null!;

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _systemTemplateId = Guid.NewGuid();

    private EmailTemplate _systemTemplate = null!;

    [SetUp]
    public void Setup()
    {
        _campEmailTemplateRepoMock = new Mock<ICampEmailTemplateRepository>();
        _emailTemplateRepoMock = new Mock<IEmailTemplateRepository>();
        _campRepoMock = new Mock<ICampRepository>();
        _emailTemplateRendererMock = new Mock<IEmailTemplateRenderer>();
        _service = new CampEmailTemplateService(
            _campEmailTemplateRepoMock.Object,
            _emailTemplateRepoMock.Object,
            _campRepoMock.Object,
            _emailTemplateRendererMock.Object,
            new FakeTimeProvider(new DateTimeOffset(Now)));

        var camp = CreateCampWithOrganizer();
        _campRepoMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _systemTemplate = new EmailTemplate
        {
            Id = _systemTemplateId,
            Code = "application_confirmed",
            Name = "Application Confirmed",
            Subject = "Your application has been confirmed",
            Body = "Dear {{childName}}, your application for {{campName}} has been confirmed.",
            TextBody = "Dear {{childName}}, your application for {{campName}} has been confirmed (plain text).",
            AvailableVariables = new[] { "childName", "campName" },
            IsSystem = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _emailTemplateRepoMock.Setup(x => x.GetByCodeAsync("application_confirmed", It.IsAny<CancellationToken>()))
            .ReturnsAsync(_systemTemplate);

        _emailTemplateRepoMock.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailTemplate> { _systemTemplate });

        _campEmailTemplateRepoMock.Setup(x => x.AddAsync(It.IsAny<CampEmailTemplate>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate t, CancellationToken _) => t);
    }

    private Camp CreateCampWithOrganizer() =>
        TestEntities.Camp(_campId, TestEntities.Organizer(_userId, _organizerId), startDate: Now.AddMonths(3));

    // === GET ALL TESTS ===

    [Test]
    public async Task GetAllAsync_ReturnsAllSystemTemplatesWithCustomFlag()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>());

        var (response, error, statusCode) = await _service.GetAllAsync(_campId, _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Count, Is.EqualTo(1));
        Assert.That(response[0].Code, Is.EqualTo("application_confirmed"));
        Assert.That(response[0].HasCustomVersion, Is.False);
        Assert.That(response[0].Subject, Is.EqualTo("Your application has been confirmed"));
    }

    [Test]
    public async Task GetAllAsync_WithCustomTemplate_ShowsCustomSubjectAndFlag()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom Subject",
            Body = "Custom Body",
            IsActive = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { customTemplate });

        var (response, _, _) = await _service.GetAllAsync(_campId, _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response![0].HasCustomVersion, Is.True);
        Assert.That(response[0].Subject, Is.EqualTo("Custom Subject"));
    }

    [Test]
    public async Task GetAllAsync_WithInactiveCustomTemplate_ShowsSystemTemplate()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom Subject",
            Body = "Custom Body",
            IsActive = false,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate> { customTemplate });

        var (response, _, _) = await _service.GetAllAsync(_campId, _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response![0].HasCustomVersion, Is.False);
        Assert.That(response[0].Subject, Is.EqualTo("Your application has been confirmed"));
    }

    [Test]
    public async Task GetAllAsync_CampNotFound_Returns404()
    {
        var nonExistentCampId = Guid.NewGuid();
        _campRepoMock.Setup(x => x.GetByIdWithOrganizerAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var (response, error, statusCode) = await _service.GetAllAsync(nonExistentCampId, _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetAllAsync_NonOwner_Returns403()
    {
        var otherUserId = Guid.NewGuid();

        var (response, error, statusCode) = await _service.GetAllAsync(_campId, otherUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
    }

    [Test]
    public async Task GetAllAsync_AdminBypassesOwnership_Returns200()
    {
        var otherUserId = Guid.NewGuid();
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>());

        var (response, _, statusCode) = await _service.GetAllAsync(_campId, otherUserId, true);

        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Single().Code, Is.EqualTo("application_confirmed"));
    }

    // === GET BY CODE TESTS ===

    [Test]
    public async Task GetByCodeAsync_NoCustom_ReturnsSystemTemplate()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var (response, error, statusCode) = await _service.GetByCodeAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Code, Is.EqualTo("application_confirmed"));
        Assert.That(response.Subject, Is.EqualTo("Your application has been confirmed"));
        Assert.That(response.Body, Is.EqualTo("Dear {{childName}}, your application for {{campName}} has been confirmed."));
        Assert.That(response.HasCustomVersion, Is.False);
        Assert.That(response.AvailableVariables, Is.EqualTo(new[] { "childName", "campName" }));
    }

    [Test]
    public async Task GetByCodeAsync_WithCustom_ReturnsCustomTemplate()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom Subject",
            Body = "Custom Body for {{childName}}",
            IsActive = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customTemplate);

        var (response, _, _) = await _service.GetByCodeAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Subject, Is.EqualTo("Custom Subject"));
        Assert.That(response.Body, Is.EqualTo("Custom Body for {{childName}}"));
        Assert.That(response.HasCustomVersion, Is.True);
        Assert.That(response.Name, Is.EqualTo("Application Confirmed"));
    }

    [Test]
    public async Task GetByCodeAsync_WithInactiveCustom_ReturnsSystemTemplate()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom Subject",
            Body = "Custom Body",
            IsActive = false,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customTemplate);

        var (response, _, _) = await _service.GetByCodeAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Subject, Is.EqualTo("Your application has been confirmed"));
        Assert.That(response.HasCustomVersion, Is.False);
    }

    [Test]
    public async Task GetByCodeAsync_CampNotFound_Returns404()
    {
        var nonExistentCampId = Guid.NewGuid();
        _campRepoMock.Setup(x => x.GetByIdWithOrganizerAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var (response, error, statusCode) = await _service.GetByCodeAsync(nonExistentCampId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetByCodeAsync_TemplateCodeNotFound_Returns404()
    {
        _emailTemplateRepoMock.Setup(x => x.GetByCodeAsync("nonexistent", It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailTemplate?)null);

        var (response, error, statusCode) = await _service.GetByCodeAsync(_campId, "nonexistent", _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("E-mailová šablona nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetByCodeAsync_NonOwner_Returns403()
    {
        var otherUserId = Guid.NewGuid();

        var (response, error, statusCode) = await _service.GetByCodeAsync(_campId, "application_confirmed", otherUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
    }

    [Test]
    public async Task GetByCodeAsync_AdminBypassesOwnership_Returns200()
    {
        var otherUserId = Guid.NewGuid();
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var (response, _, statusCode) = await _service.GetByCodeAsync(_campId, "application_confirmed", otherUserId, true);

        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Code, Is.EqualTo("application_confirmed"));
        Assert.That(response.Subject, Is.EqualTo("Your application has been confirmed"));
    }

    // === UPSERT TESTS ===

    [Test]
    public async Task UpsertAsync_CreatesNewCustomTemplate_Returns200()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var request = new UpsertCampEmailTemplateRequest
        {
            Subject = "New Custom Subject",
            Body = "New Custom Body"
        };

        var (response, error, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false, request);

        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("New Custom Subject"));
        Assert.That(response.Body, Is.EqualTo("New Custom Body"));
        Assert.That(response.HasCustomVersion, Is.True);
        Assert.That(response.Code, Is.EqualTo("application_confirmed"));

        _campEmailTemplateRepoMock.Verify(x => x.AddAsync(
            It.Is<CampEmailTemplate>(t => t.CampId == _campId && t.EmailTemplateId == _systemTemplateId && t.IsActive &&
                                          t.CreatedAt == Now && t.UpdatedAt == Now),
            It.IsAny<CancellationToken>()), Times.Once);
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // O5: a placeholder the e-mail cannot fill in made the render fail, so parents got a bare fallback e-mail (and the
    // preview only said "missing variables") although the template had been saved. It is refused when saving.
    [TestCase("Předmět {{neexistujici_promenna}}", "Tělo {{childName}}", "{{neexistujici_promenna}}")]
    [TestCase("Předmět {{campName}}", "Tělo {{childName}} a {{rodic}} a {{rodic}}", "{{rodic}}")]
    [TestCase("{{ChildName}}", "Tělo", "{{ChildName}}")]
    public async Task UpsertAsync_UnknownVariable_Returns400AndStoresNothing(string subject, string body, string unknown)
    {
        var (response, error, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false,
            new UpsertCampEmailTemplateRequest { Subject = subject, Body = body });

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(
                $"Šablona obsahuje neznámé proměnné: {unknown}. Použijte jen proměnné z nabídky „Dostupné proměnné“."));
        });
        _campEmailTemplateRepoMock.Verify(x => x.AddAsync(It.IsAny<CampEmailTemplate>(), It.IsAny<CancellationToken>()), Times.Never);
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpsertAsync_SeveralUnknownVariables_AreAllNamed()
    {
        var (_, error, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false,
            new UpsertCampEmailTemplateRequest { Subject = "{{a}} {{b}}", Body = "{{a}} {{childName}} {{c}}" });

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.Contain("{{a}}, {{b}}, {{c}}"));
    }

    // The HTML layout of a system e-mail writes {{campName}} into its title also where "campName" is not an offered
    // variable (bulk e-mail): the HTML mode shows that body to the organizer, so saving it has to work.
    [Test]
    public async Task UpsertAsync_VariableUsedByTheSystemTemplateItself_IsAllowedEvenWhenNotOffered()
    {
        _systemTemplate.Body = "<title>{{campName}}</title>{{body}}";
        _systemTemplate.AvailableVariables = new[] { "body" };
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var (_, error, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false,
            new UpsertCampEmailTemplateRequest { Subject = "Předmět", Body = "<title>{{campName}}</title>{{body}}", IsHtmlMode = true });

        Assert.That(statusCode, Is.EqualTo(200), error);
        var (_, refused, refusedStatus) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false,
            new UpsertCampEmailTemplateRequest { Subject = "Předmět", Body = "{{rodic}}" });
        Assert.That(refusedStatus, Is.EqualTo(400), "a variable that is neither offered nor used by the system template stays refused");
        Assert.That(refused, Does.Contain("{{rodic}}"));
    }

    [Test]
    public async Task UpsertAsync_OnlyAvailableVariables_IsSaved()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var (_, error, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false,
            new UpsertCampEmailTemplateRequest { Subject = "Přihláška {{campName}}", Body = "Dobrý den, {{childName}}. Odkaz {x} a {{ }} nejsou proměnné." });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpsertAsync_UpdatesExistingCustomTemplate_Returns200()
    {
        var existingCustom = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Old Subject",
            Body = "Old Body",
            IsActive = true,
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingCustom);

        var request = new UpsertCampEmailTemplateRequest
        {
            Subject = "Updated Subject",
            Body = "Updated Body"
        };

        var (response, _, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false, request);

        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Updated Subject"));
        Assert.That(response.Body, Is.EqualTo("Updated Body"));
        Assert.That(response.HasCustomVersion, Is.True);
        Assert.That(existingCustom.CreatedAt, Is.EqualTo(Now.AddDays(-1)));
        Assert.That(existingCustom.UpdatedAt, Is.EqualTo(Now));

        _campEmailTemplateRepoMock.Verify(x => x.AddAsync(It.IsAny<CampEmailTemplate>(), It.IsAny<CancellationToken>()), Times.Never);
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpsertAsync_ReactivatesInactiveCustomTemplate()
    {
        var inactiveCustom = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Old Subject",
            Body = "Old Body",
            IsActive = false,
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(inactiveCustom);

        var request = new UpsertCampEmailTemplateRequest
        {
            Subject = "Reactivated Subject",
            Body = "Reactivated Body"
        };

        var (response, _, _) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false, request);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.HasCustomVersion, Is.True);
        Assert.That(inactiveCustom.IsActive, Is.True);
    }

    [Test]
    public async Task UpsertAsync_CampNotFound_Returns404()
    {
        var nonExistentCampId = Guid.NewGuid();
        _campRepoMock.Setup(x => x.GetByIdWithOrganizerAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var request = new UpsertCampEmailTemplateRequest { Subject = "S", Body = "B" };

        var (response, error, statusCode) = await _service.UpsertAsync(
            nonExistentCampId, "application_confirmed", _userId, false, request);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task UpsertAsync_TemplateCodeNotFound_Returns404()
    {
        _emailTemplateRepoMock.Setup(x => x.GetByCodeAsync("nonexistent", It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailTemplate?)null);

        var request = new UpsertCampEmailTemplateRequest { Subject = "S", Body = "B" };

        var (response, error, statusCode) = await _service.UpsertAsync(
            _campId, "nonexistent", _userId, false, request);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("E-mailová šablona nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task UpsertAsync_NonOwner_Returns403()
    {
        var otherUserId = Guid.NewGuid();
        var request = new UpsertCampEmailTemplateRequest { Subject = "S", Body = "B" };

        var (response, error, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", otherUserId, false, request);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpsertAsync_Admin_IsRefusedAndSavesNothing()
    {
        var otherUserId = Guid.NewGuid();
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var request = new UpsertCampEmailTemplateRequest { Subject = "S", Body = "B" };

        var (response, error, statusCode) = await _service.UpsertAsync(
            _campId, "application_confirmed", otherUserId, true, request);

        // D-050: the admin reads the templates but does not change them.
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(statusCode, Is.EqualTo(403));
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === DELETE TESTS ===

    [Test]
    public async Task DeleteAsync_WithExistingCustomTemplate_Returns204()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom",
            Body = "Custom Body",
            IsActive = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customTemplate);

        var (error, statusCode) = await _service.DeleteAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(204));
        _campEmailTemplateRepoMock.Verify(x => x.Remove(customTemplate), Times.Once);
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task DeleteAsync_NoCustomTemplate_Returns404()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var (error, statusCode) = await _service.DeleteAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(error, Is.EqualTo("Vlastní e-mailová šablona nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task DeleteAsync_CampNotFound_Returns404()
    {
        var nonExistentCampId = Guid.NewGuid();
        _campRepoMock.Setup(x => x.GetByIdWithOrganizerAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var (error, statusCode) = await _service.DeleteAsync(nonExistentCampId, "application_confirmed", _userId, false);

        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task DeleteAsync_TemplateCodeNotFound_Returns404()
    {
        _emailTemplateRepoMock.Setup(x => x.GetByCodeAsync("nonexistent", It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailTemplate?)null);

        var (error, statusCode) = await _service.DeleteAsync(_campId, "nonexistent", _userId, false);

        Assert.That(error, Is.EqualTo("E-mailová šablona nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task DeleteAsync_NonOwner_Returns403()
    {
        var otherUserId = Guid.NewGuid();

        var (error, statusCode) = await _service.DeleteAsync(_campId, "application_confirmed", otherUserId, false);

        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
        _campEmailTemplateRepoMock.Verify(x => x.Remove(It.IsAny<CampEmailTemplate>()), Times.Never);
    }

    [Test]
    public async Task DeleteAsync_Admin_IsRefusedAndKeepsTheTemplate()
    {
        var otherUserId = Guid.NewGuid();
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom",
            Body = "Custom Body",
            IsActive = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customTemplate);

        var (error, statusCode) = await _service.DeleteAsync(_campId, "application_confirmed", otherUserId, true);

        // D-050: the admin reads the templates but does not change them.
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(statusCode, Is.EqualTo(403));
        _campEmailTemplateRepoMock.Verify(x => x.Remove(It.IsAny<CampEmailTemplate>()), Times.Never);
    }

    // === GET PREVIEW TESTS ===

    [Test]
    public async Task GetPreviewAsync_OwnerWithValidApplication_Returns200WithRenderedContent()
    {
        var applicationId = Guid.NewGuid();
        var renderedResponse = new RenderedEmailResponse
        {
            Subject = "Rendered Subject",
            Body = "Rendered Body with real data"
        };

        _emailTemplateRendererMock.Setup(x => x.GetPreviewAsync(
                "application_confirmed", _campId, applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((renderedResponse, (string?)null, 200));

        var (response, error, statusCode) = await _service.GetPreviewAsync(
            _campId, "application_confirmed", applicationId, _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Subject, Is.EqualTo("Rendered Subject"));
        Assert.That(response.Body, Is.EqualTo("Rendered Body with real data"));
    }

    [Test]
    public async Task GetPreviewAsync_AdminBypassesOwnership_Returns200()
    {
        var otherUserId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        var renderedResponse = new RenderedEmailResponse
        {
            Subject = "Rendered Subject",
            Body = "Rendered Body"
        };

        _emailTemplateRendererMock.Setup(x => x.GetPreviewAsync(
                "application_confirmed", _campId, applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((renderedResponse, (string?)null, 200));

        var (response, _, statusCode) = await _service.GetPreviewAsync(
            _campId, "application_confirmed", applicationId, otherUserId, true);

        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.SameAs(renderedResponse));
    }

    [Test]
    public async Task GetPreviewAsync_CampNotFound_Returns404()
    {
        var nonExistentCampId = Guid.NewGuid();
        _campRepoMock.Setup(x => x.GetByIdWithOrganizerAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var (response, error, statusCode) = await _service.GetPreviewAsync(
            nonExistentCampId, "application_confirmed", Guid.NewGuid(), _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetPreviewAsync_NonOwner_Returns403()
    {
        var otherUserId = Guid.NewGuid();

        var (response, error, statusCode) = await _service.GetPreviewAsync(
            _campId, "application_confirmed", Guid.NewGuid(), otherUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
        _emailTemplateRendererMock.Verify(
            x => x.GetPreviewAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // The renderer's rejections (unknown application, application of another camp, unknown template) are passed through
    // unchanged; the service only decides who may preview.
    [TestCase("application_confirmed", 404, "Přihláška s id nenalezena.")]
    [TestCase("application_confirmed", 400, "Application does not belong to the specified camp.")]
    [TestCase("nonexistent", 404, "E-mailová šablona s kódem 'nonexistent' nenalezena.")]
    public async Task GetPreviewAsync_RendererRejection_IsReturnedUnchanged(string templateCode, int rendererStatus, string rendererError)
    {
        var applicationId = Guid.NewGuid();
        _emailTemplateRendererMock.Setup(x => x.GetPreviewAsync(
                templateCode, _campId, applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(((RenderedEmailResponse?)null, rendererError, rendererStatus));

        var (response, error, statusCode) = await _service.GetPreviewAsync(
            _campId, templateCode, applicationId, _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(rendererError));
        Assert.That(statusCode, Is.EqualTo(rendererStatus));
    }

    // The template editor previews without an application; the renderer then gets the loaded camp (with its organizer)
    // for sample data and no application lookup happens.
    [Test]
    public async Task GetPreviewAsync_WithoutApplication_RendersSamplePreviewOfLoadedCamp()
    {
        var renderedResponse = new RenderedEmailResponse { Subject = "S", Body = "B" };
        _emailTemplateRendererMock.Setup(x => x.GetSamplePreviewAsync(
                "application_confirmed", It.Is<Camp>(c => c.Id == _campId && c.Organizer.UserId == _userId), It.IsAny<CancellationToken>()))
            .ReturnsAsync((renderedResponse, (string?)null, 200));

        var (response, error, statusCode) = await _service.GetPreviewAsync(
            _campId, "application_confirmed", null, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.SameAs(renderedResponse));
        _emailTemplateRendererMock.Verify(
            x => x.GetPreviewAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task GetPreviewAsync_WithoutApplication_NonOwner_Returns403WithoutRendering()
    {
        var (response, error, statusCode) = await _service.GetPreviewAsync(
            _campId, "application_confirmed", null, Guid.NewGuid(), false);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(response, Is.Null);
        _emailTemplateRendererMock.Verify(
            x => x.GetSamplePreviewAsync(It.IsAny<string>(), It.IsAny<Camp>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // === NON-EDITABLE TEMPLATE TESTS ===

    [Test]
    public async Task GetAllAsync_ExcludesNonEditableTemplates()
    {
        var passwordResetTemplate = new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Code = "password-reset",
            Name = "Reset hesla",
            Subject = "Reset hesla",
            Body = "Body",
            TextBody = "TextBody",
            AvailableVariables = new[] { "resetLink" },
            IsSystem = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _emailTemplateRepoMock.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailTemplate>
            {
                _systemTemplate,
                passwordResetTemplate,
                // The account e-mail about new mail in the mailbox (D-098) is not a template of a camp either.
                new()
                {
                    Id = Guid.NewGuid(), Code = "inbox_new_mail_organizer", Name = "Nová pošta", Subject = "S", Body = "B", TextBody = "T",
                    AvailableVariables = new[] { "inboxUrl" }, IsSystem = true, CreatedAt = Now, UpdatedAt = Now
                },
                // Nor is the one about a download of his own mailbox that the platform switched off (B-265).
                new()
                {
                    Id = Guid.NewGuid(), Code = "mailbox_download_disabled_organizer", Name = "Vypnuté stahování", Subject = "S", Body = "B", TextBody = "T",
                    AvailableVariables = new[] { "settingsUrl" }, IsSystem = true, CreatedAt = Now, UpdatedAt = Now
                },
                // And the one about an AI application connected to the account (D-108).
                new()
                {
                    Id = Guid.NewGuid(), Code = "mcp_connection_created", Name = "Nová připojená AI aplikace", Subject = "S", Body = "B", TextBody = "T",
                    AvailableVariables = new[] { "manageUrl" }, IsSystem = true, CreatedAt = Now, UpdatedAt = Now
                }
            });

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampEmailTemplate>());

        var (response, _, statusCode) = await _service.GetAllAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Count, Is.EqualTo(1));
        Assert.That(response[0].Code, Is.EqualTo("application_confirmed"));
    }

    // Platform templates (password reset) are not offered for camp customization.
    private const string NotEditable = "Tato šablona není dostupná pro úpravy.";

    [TestCase("password-reset")]
    [TestCase("team-invitation")]
    [TestCase("email-verification")]
    [TestCase("registration-existing-account")]
    [TestCase("inbox_new_mail_organizer")]
    [TestCase("mailbox_download_disabled_organizer")]
    [TestCase("mcp_connection_created")]
    [TestCase("ai_auto_apply_enabled")]
    [TestCase("api_key_created")]
    public async Task GetByCodeAsync_NonEditableTemplate_Returns403(string templateCode)
    {
        var (response, error, statusCode) = await _service.GetByCodeAsync(_campId, templateCode, _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(NotEditable));
        Assert.That(statusCode, Is.EqualTo(403));
    }

    [TestCase("password-reset")]
    [TestCase("team-invitation")]
    [TestCase("email-verification")]
    [TestCase("registration-existing-account")]
    [TestCase("inbox_new_mail_organizer")]
    [TestCase("mailbox_download_disabled_organizer")]
    [TestCase("mcp_connection_created")]
    [TestCase("ai_auto_apply_enabled")]
    [TestCase("api_key_created")]
    public async Task UpsertAsync_NonEditableTemplate_Returns403AndStoresNothing(string templateCode)
    {
        var (response, error, statusCode) = await _service.UpsertAsync(
            _campId, templateCode, _userId, false, new UpsertCampEmailTemplateRequest { Subject = "S", Body = "B" });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(NotEditable));
        Assert.That(statusCode, Is.EqualTo(403));
        _campEmailTemplateRepoMock.Verify(x => x.AddAsync(It.IsAny<CampEmailTemplate>(), It.IsAny<CancellationToken>()), Times.Never);
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task DeleteAsync_NonEditableTemplate_Returns403AndRemovesNothing()
    {
        var (error, statusCode) = await _service.DeleteAsync(
            _campId, "password-reset", _userId, false);

        Assert.That(error, Is.EqualTo(NotEditable));
        Assert.That(statusCode, Is.EqualTo(403));
        _campEmailTemplateRepoMock.Verify(x => x.Remove(It.IsAny<CampEmailTemplate>()), Times.Never);
        _campEmailTemplateRepoMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === TEXT BODY & HTML MODE TESTS ===

    [Test]
    public async Task GetByCodeAsync_NoCustom_ReturnsTextBodyFromSystemTemplate()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var (response, _, _) = await _service.GetByCodeAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.TextBody, Is.EqualTo("Dear {{childName}}, your application for {{campName}} has been confirmed (plain text)."));
        Assert.That(response.IsHtmlMode, Is.False);
    }

    [Test]
    public async Task GetByCodeAsync_WithHtmlModeCustom_ReturnsIsHtmlModeTrue()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom Subject",
            Body = "<p>Custom HTML Body</p>",
            IsHtmlMode = true,
            IsActive = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customTemplate);

        var (response, _, _) = await _service.GetByCodeAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.IsHtmlMode, Is.True);
        Assert.That(response.TextBody, Is.EqualTo(_systemTemplate.TextBody));
    }

    [Test]
    public async Task GetByCodeAsync_WithTextModeCustom_ReturnsIsHtmlModeFalse()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom Subject",
            Body = "Custom plain text body",
            IsHtmlMode = false,
            IsActive = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customTemplate);

        var (response, _, _) = await _service.GetByCodeAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.IsHtmlMode, Is.False);
        // The text of a plain-text template of the event is what the organizer wrote, not the default of the platform: the editor and an AI assistant that save only the subject
        // send this text back (A2), so it must be the stored one.
        Assert.That(response.TextBody, Is.EqualTo("Custom plain text body"));
        Assert.That(response.Body, Is.EqualTo("Custom plain text body"));
    }

    [Test]
    public async Task GetByCodeAsync_WithInactiveCustom_ReturnsIsHtmlModeFalse()
    {
        var customTemplate = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Custom Subject",
            Body = "<p>HTML</p>",
            IsHtmlMode = true,
            IsActive = false,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customTemplate);

        var (response, _, _) = await _service.GetByCodeAsync(_campId, "application_confirmed", _userId, false);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.IsHtmlMode, Is.False);
        Assert.That(response.HasCustomVersion, Is.False);
    }

    [Test]
    public async Task UpsertAsync_WithIsHtmlModeTrue_SavesIsHtmlMode()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        CampEmailTemplate? savedTemplate = null;
        _campEmailTemplateRepoMock.Setup(x => x.AddAsync(It.IsAny<CampEmailTemplate>(), It.IsAny<CancellationToken>()))
            .Callback<CampEmailTemplate, CancellationToken>((t, _) => savedTemplate = t)
            .ReturnsAsync((CampEmailTemplate t, CancellationToken _) => t);

        var request = new UpsertCampEmailTemplateRequest
        {
            Subject = "HTML Subject",
            Body = "<p>HTML Body</p>",
            IsHtmlMode = true
        };

        var (response, _, _) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false, request);

        Assert.That(savedTemplate, Is.Not.Null);
        Assert.That(savedTemplate!.IsHtmlMode, Is.True);
        Assert.That(response!.IsHtmlMode, Is.True);
        Assert.That(response.TextBody, Is.EqualTo(_systemTemplate.TextBody));
    }

    [Test]
    public async Task UpsertAsync_WithIsHtmlModeFalse_SavesTextMode()
    {
        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampEmailTemplate?)null);

        var request = new UpsertCampEmailTemplateRequest
        {
            Subject = "Text Subject",
            Body = "Plain text body",
            IsHtmlMode = false
        };

        var (response, _, _) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false, request);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.IsHtmlMode, Is.False);
        Assert.That(response.TextBody, Is.EqualTo("Plain text body"), "the answer carries the text that was stored");
    }

    [Test]
    public async Task UpsertAsync_UpdateExisting_UpdatesIsHtmlMode()
    {
        var existingCustom = new CampEmailTemplate
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            EmailTemplateId = _systemTemplateId,
            Subject = "Old Subject",
            Body = "Old Body",
            IsHtmlMode = false,
            IsActive = true,
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };

        _campEmailTemplateRepoMock.Setup(x => x.GetByCampIdAndTemplateIdAsync(_campId, _systemTemplateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingCustom);

        var request = new UpsertCampEmailTemplateRequest
        {
            Subject = "Updated Subject",
            Body = "<p>Updated HTML Body</p>",
            IsHtmlMode = true
        };

        var (response, _, _) = await _service.UpsertAsync(
            _campId, "application_confirmed", _userId, false, request);

        Assert.That(existingCustom.IsHtmlMode, Is.True);
        Assert.That(response!.IsHtmlMode, Is.True);
    }
}
