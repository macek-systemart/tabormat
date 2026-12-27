using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// <see cref="ParticipantExportService"/> nad mocky svých závislostí: tábor nemá vlastní pole ani pojišťovny, přihlášky
/// nemají faktury ani odpovědi a dávková načtení vrací záznamy nastavené po jednom (<see cref="ApplicationFixtureDefaults"/>).
/// </summary>
public sealed class ParticipantExportFixture
{
    public Mock<IApplicationRepository> ApplicationRepository { get; } = new();
    public Mock<ICampRepository> CampRepository { get; } = new();
    public Mock<IChildInfoRepository> ChildInfoRepository { get; } = new();
    public Mock<IPrimaryGuardianRepository> PrimaryGuardianRepository { get; } = new();
    public Mock<ISecondaryGuardianRepository> SecondaryGuardianRepository { get; } = new();
    public Mock<IInvoiceRepository> InvoiceRepository { get; } = new();
    public Mock<ICustomFieldRepository> CustomFieldRepository { get; } = new();
    public Mock<ICustomFieldValueRepository> CustomFieldValueRepository { get; } = new();
    public Mock<IHealthInsuranceCompanyRepository> HealthInsuranceCompanyRepository { get; } = new();
    public Mock<IApplicationPrintFormService> PrintFormService { get; } = new();
    public Mock<IPdfGeneratorService> PdfGenerator { get; } = new();
    public Mock<IApplicationConsentsRepository> ConsentsRepository { get; } = new();
    public Mock<ILogisticsRepository> LogisticsRepository { get; } = new();
    public ParticipantExportService Service { get; }

    public ParticipantExportFixture()
    {
        CustomFieldRepository.Setup(x => x.GetByCampIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>());
        // The export needs the options to print labels; tests set the fields up once, on GetByCampIdAsync
        CustomFieldRepository.Setup(x => x.GetByCampIdWithOptionsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid campId, CancellationToken ct) => CustomFieldRepository.Object.GetByCampIdAsync(campId, ct));
        CustomFieldValueRepository.Setup(x => x.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>());
        HealthInsuranceCompanyRepository.Setup(x => x.GetAllAsync(true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<HealthInsuranceCompany>());

        ConsentsRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        ApplicationFixtureDefaults.NoInvoices(InvoiceRepository);
        ApplicationFixtureDefaults.NoTransport(LogisticsRepository);
        ApplicationFixtureDefaults.BatchChildInfosFromSingle(ChildInfoRepository);
        ApplicationFixtureDefaults.BatchPrimaryGuardiansFromSingle(PrimaryGuardianRepository);
        ApplicationFixtureDefaults.BatchSecondaryGuardiansFromSingle(SecondaryGuardianRepository);
        CustomFieldValueRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns(async (List<Guid> ids, CancellationToken ct) =>
            {
                var result = new List<CustomFieldValue>();
                foreach (var id in ids)
                {
                    result.AddRange(await CustomFieldValueRepository.Object.GetByApplicationIdAsync(id, ct) ?? new List<CustomFieldValue>());
                }
                return result;
            });

        Service = new ParticipantExportService(
            ApplicationRepository.Object,
            CampRepository.Object,
            ChildInfoRepository.Object,
            PrimaryGuardianRepository.Object,
            SecondaryGuardianRepository.Object,
            InvoiceRepository.Object,
            CustomFieldRepository.Object,
            CustomFieldValueRepository.Object,
            HealthInsuranceCompanyRepository.Object,
            PrintFormService.Object,
            PdfGenerator.Object,
            LogisticsRepository.Object,
            ConsentsRepository.Object);
    }
}
