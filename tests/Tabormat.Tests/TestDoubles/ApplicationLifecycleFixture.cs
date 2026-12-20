using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// <see cref="ApplicationLifecycleService"/> nad mocky svých závislostí, s výchozím stavem, ze kterého testy vychází:
/// pořadatel má zásady verze 1, rodič udělil všechny souhlasy (verze 1), přihláška je kompletní (validátor bez chyby),
/// přihlášky nemají faktury, šablona e-mailu chybí a e-mail se zařadí do fronty. Zámek tábora spouští akci přímo.
/// </summary>
public sealed class ApplicationLifecycleFixture
{
    public Mock<IApplicationRepository> ApplicationRepository { get; } = new();
    public Mock<ICampRepository> CampRepository { get; } = new();
    public Mock<IEmailQueueService> EmailQueue { get; } = new();
    public Mock<IInvoiceRepository> InvoiceRepository { get; } = new();
    public Mock<IChildInfoRepository> ChildInfoRepository { get; } = new();
    public Mock<IEmailTemplateRenderer> EmailTemplateRenderer { get; } = new();
    public Mock<IApplicationEmailLogRepository> ApplicationEmailLogRepository { get; } = new();
    public Mock<IApplicationConsentsRepository> ConsentsRepository { get; } = new();
    public Mock<IOrganizerPrivacyPolicyRepository> PrivacyPolicyRepository { get; } = new();
    public Mock<IOrganizerConsentTextsRepository> ConsentTextsRepository { get; } = new();
    public Mock<IApplicationSubmissionValidator> SubmissionValidator { get; } = new();
    public Mock<IWaitlistService> WaitlistService { get; } = new();
    public ApplicationLifecycleService Service { get; }

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(ApplicationFixtureDefaults.Now));

    public ApplicationLifecycleFixture(TeamAccess? team = null)
    {
        ApplicationFixtureDefaults.RenderNoTemplate(EmailTemplateRenderer);

        // The camp lock runs the action inline (the real one wraps it in a DB transaction with SELECT ... FOR UPDATE) and hands it the
        // state of the event "after the lock": here what the test camp says at that moment (read lazily, so a test can change the camp
        // between the set-up and the call, as the organizer would between the read and the lock, D-133).
        CampRepository.Setup(x => x.ExecuteWithCampLockAsync(It.IsAny<Guid>(), It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid campId, Func<CampLockState, Task> action, CancellationToken ct) =>
            {
                var camp = await CampRepository.Object.GetByIdAsync(campId, ct)
                    ?? await CampRepository.Object.GetByIdWithOrganizerAsync(campId, ct)
                    ?? throw new InvalidOperationException($"The test set up no camp {campId} for the camp lock.");
                await action(new CampLockState(camp.Capacity, camp.AllowWaitlist, camp.WaitlistOfferDays));
            });

        PrivacyPolicyRepository.Setup(x => x.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid organizerId, CancellationToken _) => new OrganizerPrivacyPolicy
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, Content = new string('x', 200), Version = 1
            });

        ApplicationFixtureDefaults.FillConsentTexts(ConsentTextsRepository);
        ApplicationFixtureDefaults.GiveAllConsents(ConsentsRepository);

        ApplicationRepository.Setup(x => x.AddAsync(It.IsAny<CampApplication>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication a, CancellationToken _) => a);
        ApplicationFixtureDefaults.QueueEveryEmail(EmailQueue);
        ApplicationFixtureDefaults.NoInvoices(InvoiceRepository);

        Service = new ApplicationLifecycleService(
            ApplicationRepository.Object,
            CampRepository.Object,
            EmailQueue.Object,
            InvoiceRepository.Object,
            ChildInfoRepository.Object,
            EmailTemplateRenderer.Object,
            ApplicationEmailLogRepository.Object,
            ConsentsRepository.Object,
            PrivacyPolicyRepository.Object,
            ConsentTextsRepository.Object,
            SubmissionValidator.Object,
            MailIdentityDefaults.ContactEmail(),
            WaitlistService.Object,
            new PassThroughUnitOfWork(),
            Mock.Of<IChildProfileService>(),
            Clock,
            team);
    }
}
