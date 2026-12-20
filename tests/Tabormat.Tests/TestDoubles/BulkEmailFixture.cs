using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// <see cref="BulkEmailService"/> nad mocky svých závislostí: šablona <c>bulk_email</c> chybí, e-mail se zařadí
/// do fronty a přihlášky nemají faktury (<see cref="ApplicationFixtureDefaults"/>).
/// </summary>
public sealed class BulkEmailFixture
{
    public Mock<IApplicationRepository> ApplicationRepository { get; } = new();
    public Mock<ICampRepository> CampRepository { get; } = new();
    public Mock<IInvoiceRepository> InvoiceRepository { get; } = new();
    public Mock<IEmailTemplateRenderer> EmailTemplateRenderer { get; } = new();
    public Mock<IEmailQueueService> EmailQueue { get; } = new();
    public Mock<IApplicationEmailLogRepository> ApplicationEmailLogRepository { get; } = new();
    public Mock<IEmailSendLogRepository> EmailSendLogRepository { get; } = new();
    public Mock<IApplicationReadinessService> Readiness { get; } = new();
    public Mock<IChildInfoRepository> ChildInfoRepository { get; } = new();
    public Mock<IPrimaryGuardianRepository> PrimaryGuardianRepository { get; } = new();
    public Mock<ICampRequiredDocumentRepository> RequiredDocumentRepository { get; } = new();

    /// <summary>What the variables of a text are filled in from (D-125): the child and the guardian of an application, and the items of its readiness. An application without an entry has none.</summary>
    public Dictionary<Guid, ChildInfo> ChildInfos { get; } = new();
    public Dictionary<Guid, PrimaryGuardian> Guardians { get; } = new();
    public Dictionary<Guid, IReadOnlyList<ReadinessItemResponse>> Items { get; } = new();
    public BulkEmailService Service { get; }

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(ApplicationFixtureDefaults.Now));

    public BulkEmailFixture()
    {
        ApplicationRepository.Setup(x => x.GetParentMailPreferencesAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, ParentMailPreference>());
        ApplicationFixtureDefaults.RenderNoTemplate(EmailTemplateRenderer);
        ApplicationFixtureDefaults.QueueEveryEmail(EmailQueue);
        ApplicationFixtureDefaults.NoInvoices(InvoiceRepository);
        EmailTemplateRenderer.Setup(x => x.BuildParentApplicationUrl(It.IsAny<Guid>())).Returns((Guid id) => $"https://app.test/parent/applications/{id}");
        EmailTemplateRenderer.Setup(x => x.BuildParentApplicationsUrl()).Returns("https://app.test/parent/applications");
        ChildInfoRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid> ids, CancellationToken _) => ids.Where(ChildInfos.ContainsKey).Select(id => ChildInfos[id]).ToList());
        PrimaryGuardianRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid> ids, CancellationToken _) => ids.Where(Guardians.ContainsKey).Select(id => Guardians[id]).ToList());
        Readiness.Setup(x => x.GetItemsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), It.IsAny<ReadinessAudience>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp _, IReadOnlyList<CampApplication> applications, ReadinessAudience _, CancellationToken _) =>
                (IReadOnlyDictionary<Guid, IReadOnlyList<ReadinessItemResponse>>)applications.ToDictionary(a => a.Id, a => Items.TryGetValue(a.Id, out var items) ? items : []));

        Service = new BulkEmailService(
            ApplicationRepository.Object,
            CampRepository.Object,
            InvoiceRepository.Object,
            EmailTemplateRenderer.Object,
            EmailQueue.Object,
            ApplicationEmailLogRepository.Object,
            EmailSendLogRepository.Object,
            MailIdentityDefaults.ContactEmail(),
            Readiness.Object,
            ChildInfoRepository.Object,
            PrimaryGuardianRepository.Object,
            RequiredDocumentRepository.Object,
            new PassThroughUnitOfWork(),
            Clock);
    }
}
