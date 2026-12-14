using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// <see cref="OrganizerOverviewService"/> nad mocky svých závislostí: pořadatel <see cref="Organizer"/> účtu
/// <see cref="OwnerUserId"/> existuje a dávkové načtení dítěte vrací záznamy nastavené po jednom
/// (<see cref="ApplicationFixtureDefaults"/>).
/// </summary>
public sealed class OrganizerOverviewFixture
{
    public Guid OwnerUserId { get; } = Guid.NewGuid();
    public Organizer Organizer { get; }
    public Mock<IOrganizerRepository> OrganizerRepository { get; } = new();
    public Mock<IApplicationRepository> ApplicationRepository { get; } = new();
    public Mock<IApplicationDocumentRepository> DocumentRepository { get; } = new();
    public Mock<IInvoiceRepository> InvoiceRepository { get; } = new();
    public Mock<IChildInfoRepository> ChildInfoRepository { get; } = new();
    public OrganizerOverviewService Service { get; }

    public OrganizerOverviewFixture()
    {
        Organizer = TestEntities.Organizer(OwnerUserId);
        OrganizerRepository.Setup(r => r.GetByIdAsync(Organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Organizer);
        ApplicationFixtureDefaults.BatchChildInfosFromSingle(ChildInfoRepository);

        Service = new OrganizerOverviewService(
            OrganizerRepository.Object,
            ApplicationRepository.Object,
            DocumentRepository.Object,
            InvoiceRepository.Object,
            ChildInfoRepository.Object);
    }
}
