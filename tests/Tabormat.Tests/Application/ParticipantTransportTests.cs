using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// How the transport of the children shows in the table of participants, the exports and the overview "Kdo jak přijede" (D-145): the choice only, never the note or the adults who may
/// collect a child (D-146), and nothing for an event that offers no transport.
/// </summary>
[TestFixture]
public class ParticipantTransportTests
{
    private const string SecretNote = "Poznámka, kterou nikdo cizí nečte.";
    private const string AdultName = "Marie Dospělá";
    private const string AdultPhone = "+420 777 000 111";

    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _parentId = Guid.NewGuid();

    private Camp _camp = null!;
    private CampTransportOption _busThere = null!;
    private CampTransportOption _busBack = null!;
    private CampApplication _chose = null!;
    private CampApplication _choseNothing = null!;
    private CampApplication _rejected = null!;
    private List<CampTransportOption> _options = [];
    private Dictionary<Guid, ApplicationLogistics> _rows = [];

    [SetUp]
    public void Setup()
    {
        _camp = TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId));
        _busThere = new CampTransportOption { Id = Guid.NewGuid(), CampId = _campId, Direction = TransportDirection.Outbound, Name = "Autobus z Prahy", Place = "Florenc", Time = new TimeOnly(7, 30) };
        _busBack = new CampTransportOption { Id = Guid.NewGuid(), CampId = _campId, Direction = TransportDirection.Return, Name = "Autobus do Prahy", Time = new TimeOnly(16, 0) };
        _options = [_busThere, _busBack];
        _chose = Applicant(ApplicationStatus.Approved);
        _choseNothing = Applicant(ApplicationStatus.New);
        _rejected = Applicant(ApplicationStatus.Rejected);
        _rows = new Dictionary<Guid, ApplicationLogistics>
        {
            [_chose.Id] = new()
            {
                ApplicationId = _chose.Id,
                OutboundOptionId = _busThere.Id,
                ReturnOwnTransport = true,
                Note = SecretNote,
                AuthorizedPersons = [new AuthorizedPickupPerson { Name = AdultName, Relationship = "babička", Phone = AdultPhone }],
            },
        };
    }

    private CampApplication Applicant(ApplicationStatus status) =>
        TestEntities.Application(Guid.NewGuid(), _camp, _parentId, status, Now.AddDays(-3), withParent: true);

    private void GiveTransport(Mock<ILogisticsRepository> logistics)
    {
        logistics.Setup(x => x.GetOptionsByCampIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _options);
        logistics.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _rows);
    }

    private static void GiveChildren(Mock<IChildInfoRepository> children, Mock<IPrimaryGuardianRepository> guardians, params (CampApplication Application, string First, string Last)[] people)
    {
        foreach (var (application, first, last) in people)
        {
            children.Setup(x => x.GetByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChildInfo { ApplicationId = application.Id, FirstName = first, LastName = last, DateOfBirth = new DateTime(2015, 5, 10), Gender = Gender.Male });
            guardians.Setup(x => x.GetByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PrimaryGuardian { ApplicationId = application.Id, FirstName = "Karel", LastName = last, Email = "karel@example.com", Phone = "+420123456789", Relationship = Relationship.Father });
        }
    }

    // ---- the table of participants ------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheTable_SaysWhatEachApplicationChose_AndWhoStillHasToChoose()
    {
        var fixture = new ParticipantQueryFixture();
        GiveTransport(fixture.LogisticsRepository);
        fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        fixture.ApplicationRepository.Setup(x => x.GetByCampIdAsync(_campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(([_chose, _choseNothing, _rejected], 3));
        GiveChildren(fixture.ChildInfoRepository, fixture.PrimaryGuardianRepository, (_chose, "Jan", "Novák"), (_choseNothing, "Eva", "Nová"), (_rejected, "Petr", "Starý"));

        var (response, _, status) = await fixture.Service.GetParticipantsByCampIdAsync(_campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        Assert.That(status, Is.EqualTo(200));
        var rows = response!.Items.ToDictionary(r => r.ApplicationId);
        Assert.Multiple(() =>
        {
            var chose = rows[_chose.Id];
            Assert.That(chose.TransportOutbound, Is.EqualTo("Autobus z Prahy, 07:30"));
            Assert.That(chose.TransportOutboundKey, Is.EqualTo(_busThere.Id.ToString()));
            Assert.That(chose.TransportReturn, Is.EqualTo(TransportLabels.Own));
            Assert.That(chose.TransportReturnKey, Is.EqualTo(TransportLabels.OwnKey));
            Assert.That(chose.TransportMissing, Is.False, "both directions are answered");

            var none = rows[_choseNothing.Id];
            Assert.That(none.TransportOutbound, Is.Null);
            Assert.That(none.TransportReturn, Is.Null);
            Assert.That(none.TransportMissing, Is.True, "the event offers both directions and nothing was chosen");

            Assert.That(rows[_rejected.Id].TransportMissing, Is.False, "a rejected application lacks nothing a parent could do");
        });
    }

    [Test]
    public async Task TheTable_NeverCarriesTheNoteOrTheAdults()
    {
        var fixture = new ParticipantQueryFixture();
        GiveTransport(fixture.LogisticsRepository);
        fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        fixture.ApplicationRepository.Setup(x => x.GetByCampIdAsync(_campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>())).ReturnsAsync(([_chose], 1));
        GiveChildren(fixture.ChildInfoRepository, fixture.PrimaryGuardianRepository, (_chose, "Jan", "Novák"));

        var (response, _, _) = await fixture.Service.GetParticipantsByCampIdAsync(_campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        var json = JsonSerializer.Serialize(response);
        Assert.That(json, Does.Not.Contain(SecretNote).And.Not.Contain(AdultName).And.Not.Contain("777 000 111"));
    }

    [Test]
    public async Task AnEventWithoutOptions_ReadsNoLogistics_AndAsksForNothing()
    {
        var fixture = new ParticipantQueryFixture();
        fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        fixture.ApplicationRepository.Setup(x => x.GetByCampIdAsync(_campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>())).ReturnsAsync(([_choseNothing], 1));
        GiveChildren(fixture.ChildInfoRepository, fixture.PrimaryGuardianRepository, (_choseNothing, "Eva", "Nová"));

        var (response, _, _) = await fixture.Service.GetParticipantsByCampIdAsync(_campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        Assert.Multiple(() =>
        {
            Assert.That(response!.Items.Single().TransportMissing, Is.False);
            Assert.That(response.Items.Single().TransportOutbound, Is.Null);
            fixture.LogisticsRepository.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task AnEventThatOffersOnlyTheWayBack_DoesNotAskForTheWayThere()
    {
        _options = [_busBack];
        _rows[_chose.Id].ReturnOptionId = _busBack.Id;
        _rows[_chose.Id].ReturnOwnTransport = false;
        _rows[_chose.Id].OutboundOptionId = null;
        var fixture = new ParticipantQueryFixture();
        GiveTransport(fixture.LogisticsRepository);
        fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        fixture.ApplicationRepository.Setup(x => x.GetByCampIdAsync(_campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>())).ReturnsAsync(([_chose], 1));
        GiveChildren(fixture.ChildInfoRepository, fixture.PrimaryGuardianRepository, (_chose, "Jan", "Novák"));

        var (response, _, _) = await fixture.Service.GetParticipantsByCampIdAsync(_campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        Assert.That(response!.Items.Single().TransportMissing, Is.False, "a direction without an option is not asked for");
    }

    // ---- the exports --------------------------------------------------------------------------------------------------------------

    private ParticipantExportFixture ExportFixture()
    {
        var fixture = new ParticipantExportFixture();
        GiveTransport(fixture.LogisticsRepository);
        fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        fixture.ApplicationRepository.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>())).ReturnsAsync([_chose, _choseNothing]);
        GiveChildren(fixture.ChildInfoRepository, fixture.PrimaryGuardianRepository, (_chose, "Jan", "Novák"), (_choseNothing, "Eva", "Nová"));
        return fixture;
    }

    [Test]
    public async Task TheCsv_HasTheTwoColumns_WithTheChoice_ButNeitherTheNoteNorTheAdults()
    {
        var fixture = ExportFixture();

        var (data, _, status) = await fixture.Service.ExportParticipantsCsvAsync(_campId, _organizerUserId, false, null, null, null, "createdAt");

        Assert.That(status, Is.EqualTo(200));
        var csv = Encoding.UTF8.GetString(data!);
        Assert.Multiple(() =>
        {
            Assert.That(csv, Does.Contain("Doprava tam").And.Contain("Doprava zpět"));
            Assert.That(csv, Does.Contain("Autobus z Prahy, 07:30").And.Contain(TransportLabels.Own));
            Assert.That(csv, Does.Not.Contain(SecretNote).And.Not.Contain(AdultName).And.Not.Contain("777 000 111"));
        });
    }

    [Test]
    public async Task TheCsv_OfAnEventWithoutOptions_KeepsItsColumns()
    {
        _options = [];
        var fixture = ExportFixture();

        var (data, _, _) = await fixture.Service.ExportParticipantsCsvAsync(_campId, _organizerUserId, false, null, null, null, "createdAt");

        Assert.That(Encoding.UTF8.GetString(data!), Does.Not.Contain("Doprava"));
        fixture.LogisticsRepository.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task TheExcel_HasTheTwoColumns_BeforeTheCustomFields()
    {
        var fixture = ExportFixture();

        var (data, _, _) = await fixture.Service.ExportParticipantsExcelAsync(_campId, _organizerUserId, false, null, null, null, "createdAt");

        using var workbook = new XLWorkbook(new MemoryStream(data!));
        var sheet = workbook.Worksheet(1);
        var headers = sheet.Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        var column = headers.IndexOf("Doprava tam") + 1;
        Assert.Multiple(() =>
        {
            Assert.That(column, Is.GreaterThan(0));
            Assert.That(headers[column], Is.EqualTo("Doprava zpět"));
            Assert.That(sheet.Cell(2, column).GetString(), Is.EqualTo("Autobus z Prahy, 07:30"));
            Assert.That(sheet.Cell(2, column + 1).GetString(), Is.EqualTo(TransportLabels.Own));
            Assert.That(sheet.CellsUsed().Select(c => c.GetString()), Has.None.Contain(SecretNote));
        });
    }

    // ---- the overview "Kdo jak přijede" -------------------------------------------------------------------------------------------

    private (TransportOverviewService Service, Mock<IPdfGeneratorService> Pdf) Overview()
    {
        var (service, _, pdf) = OverviewParts();
        return (service, pdf);
    }

    private (TransportOverviewService Service, Mock<ILogisticsRepository> Logistics) OverviewWithLogistics()
    {
        var (service, logistics, _) = OverviewParts();
        return (service, logistics);
    }

    private (TransportOverviewService Service, Mock<ILogisticsRepository> Logistics, Mock<IPdfGeneratorService> Pdf) OverviewParts()
    {
        var camps = new Mock<ICampRepository>();
        var applications = new Mock<IApplicationRepository>();
        var logistics = new Mock<ILogisticsRepository>();
        var children = new Mock<IChildInfoRepository>();
        var guardians = new Mock<IPrimaryGuardianRepository>();
        var pdf = new Mock<IPdfGeneratorService>();
        GiveTransport(logistics);
        camps.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        applications.Setup(x => x.GetSubmittedLiveByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([_chose, _choseNothing, _rejected]);
        ApplicationFixtureDefaults.BatchChildInfosFromSingle(children);
        ApplicationFixtureDefaults.BatchPrimaryGuardiansFromSingle(guardians);
        GiveChildren(children, guardians, (_chose, "Jan", "Novák"), (_choseNothing, "Eva", "Nová"), (_rejected, "Petr", "Starý"));
        return (new TransportOverviewService(camps.Object, applications.Object, logistics.Object, children.Object, guardians.Object, pdf.Object), logistics, pdf);
    }

    [Test]
    public async Task TheOverview_GroupsTheChildrenByOption_Own_AndNotChosen_PerDirection()
    {
        var (service, _) = Overview();

        var (overview, _, status) = await service.GetAsync(_campId, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(overview!.ApplicationCount, Is.EqualTo(2), "the rejected application is not coming");
            Assert.That(overview.Groups.Select(g => (g.Direction, g.Kind, g.Name, g.Children.Count)), Is.EqualTo(new[]
            {
                (TransportDirection.Outbound, TransportOverviewGroupKind.Option, "Autobus z Prahy", 1),
                (TransportDirection.Outbound, TransportOverviewGroupKind.NotChosen, TransportLabels.NotChosen, 1),
                (TransportDirection.Return, TransportOverviewGroupKind.Option, "Autobus do Prahy", 0),
                (TransportDirection.Return, TransportOverviewGroupKind.Own, TransportLabels.Own, 1),
                (TransportDirection.Return, TransportOverviewGroupKind.NotChosen, TransportLabels.NotChosen, 1),
            }));
            var bus = overview.Groups.First();
            Assert.That(bus.Place, Is.EqualTo("Florenc"));
            Assert.That(bus.Time, Is.EqualTo(new TimeOnly(7, 30)));
            Assert.That(bus.Children.Single(), Has.Property("LastName").EqualTo("Novák").And.Property("Age").EqualTo(11));
        });
    }

    [Test]
    public async Task TheOverview_NeverCarriesTheNoteOrTheAdults()
    {
        var (service, _) = Overview();

        var (overview, _, _) = await service.GetAsync(_campId, _organizerUserId, false);

        Assert.That(JsonSerializer.Serialize(overview), Does.Not.Contain(SecretNote).And.Not.Contain(AdultName).And.Not.Contain("777 000 111"));
    }

    [Test]
    public async Task TheOverview_OfAnEventWithoutOptions_HasNoGroups_AndNeverReadsTheLogistics()
    {
        _options = [];
        var (service, logistics) = OverviewWithLogistics();

        var (overview, _, status) = await service.GetAsync(_campId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(overview!.Groups, Is.Empty);
            Assert.That(overview.ApplicationCount, Is.EqualTo(2));
            logistics.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [TestCase(true, false, 200, Description = "the organizer of the event")]
    [TestCase(false, true, 200, Description = "the admin reads like the participants")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task TheOverview_IsReadByTheOrganizerOfTheEvent_AndTheAdmin(bool owner, bool admin, int expected)
    {
        var (service, _) = Overview();

        var (_, _, status) = await service.GetAsync(_campId, owner ? _organizerUserId : Guid.NewGuid(), admin);

        Assert.That(status, Is.EqualTo(expected));
    }

    [Test]
    public async Task ThePdf_IsMadeFromTheOverview()
    {
        var (service, pdf) = Overview();
        pdf.Setup(x => x.GenerateTransportOverviewPdf(It.IsAny<TransportOverviewResponse>())).Returns([1, 2, 3]);

        var (bytes, error, status) = await service.GetPdfAsync(_campId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200), error);
            Assert.That(bytes, Is.EqualTo(new byte[] { 1, 2, 3 }));
            pdf.Verify(x => x.GenerateTransportOverviewPdf(It.Is<TransportOverviewResponse>(o => o.CampId == _campId && o.Groups.Count == 5)), Times.Once);
        });
    }
}
