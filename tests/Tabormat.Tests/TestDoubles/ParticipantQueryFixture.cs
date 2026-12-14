using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// <see cref="ParticipantQueryService"/> nad mocky svých závislostí: rodič udělil všechny souhlasy, přihlášky nemají
/// faktury ani platby a dávkové načtení dítěte a zástupce vrací záznamy nastavené po jednom
/// (<see cref="ApplicationFixtureDefaults"/>).
/// </summary>
public sealed class ParticipantQueryFixture
{
    public Mock<IApplicationRepository> ApplicationRepository { get; } = new();
    public Mock<ICampRepository> CampRepository { get; } = new();
    public Mock<IChildInfoRepository> ChildInfoRepository { get; } = new();
    public Mock<IPrimaryGuardianRepository> PrimaryGuardianRepository { get; } = new();
    public Mock<IInvoiceRepository> InvoiceRepository { get; } = new();
    public Mock<IPaymentRepository> PaymentRepository { get; } = new();
    public Mock<IApplicationConsentsRepository> ConsentsRepository { get; } = new();
    public Mock<IApplicationEmailLogRepository> ApplicationEmailLogRepository { get; } = new();
    public Mock<IApplicationReadinessService> Readiness { get; } = new();
    public Mock<ILogisticsRepository> LogisticsRepository { get; } = new();
    public Mock<IWaitlistOfferRepository> WaitlistOfferRepository { get; } = new();
    public ParticipantQueryService Service { get; }

    public ParticipantQueryFixture()
    {
        ApplicationFixtureDefaults.GiveAllConsents(ConsentsRepository);
        ApplicationFixtureDefaults.NoInvoices(InvoiceRepository);
        ApplicationFixtureDefaults.NoTransport(LogisticsRepository);
        // An invoice has no payments unless a test sets them (D-053: the detail lists all of them).
        PaymentRepository.Setup(r => r.GetAllByInvoiceIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);
        ApplicationFixtureDefaults.BatchChildInfosFromSingle(ChildInfoRepository);
        ApplicationFixtureDefaults.BatchPrimaryGuardiansFromSingle(PrimaryGuardianRepository);
        Readiness.Setup(r => r.CountMissingAsync(It.IsAny<IReadOnlyList<Tabormat.Domain.Entities.Application>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, int>());
        // Nobody waits and no offer was made unless a test sets it (D-128, D-129).
        ApplicationRepository.Setup(r => r.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);
        WaitlistOfferRepository.Setup(r => r.GetLatestByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);

        Service = new ParticipantQueryService(
            ApplicationRepository.Object,
            CampRepository.Object,
            ChildInfoRepository.Object,
            PrimaryGuardianRepository.Object,
            InvoiceRepository.Object,
            PaymentRepository.Object,
            ConsentsRepository.Object,
            ApplicationEmailLogRepository.Object,
            Readiness.Object,
            LogisticsRepository.Object,
            WaitlistOfferRepository.Object);
    }
}
