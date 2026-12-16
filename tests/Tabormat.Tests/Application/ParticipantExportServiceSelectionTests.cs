using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Moq;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>Export vybraných přihlášek do CSV a Excelu (věk, vzorce, rodné číslo) a ZIP tiskových přihlášek.</summary>
[TestFixture]
public class ParticipantExportServiceSelectionTests
{
    /// <summary>The service's fixed clock; test data is dated relative to it, never to the real clock.</summary>
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IChildInfoRepository> _childInfoRepositoryMock = null!;
    private Mock<IPrimaryGuardianRepository> _primaryGuardianRepositoryMock = null!;
    private Mock<ISecondaryGuardianRepository> _secondaryGuardianRepositoryMock = null!;
    private Mock<IApplicationPrintFormService> _printFormServiceMock = null!;
    private Mock<IPdfGeneratorService> _pdfGeneratorServiceMock = null!;
    private ParticipantExportService _applicationService = null!;

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private Camp _camp = null!;

    [SetUp]
    public void Setup()
    {
        var fixture = new ParticipantExportFixture();
        _applicationRepositoryMock = fixture.ApplicationRepository;
        _campRepositoryMock = fixture.CampRepository;
        _childInfoRepositoryMock = fixture.ChildInfoRepository;
        _primaryGuardianRepositoryMock = fixture.PrimaryGuardianRepository;
        _secondaryGuardianRepositoryMock = fixture.SecondaryGuardianRepository;
        _printFormServiceMock = fixture.PrintFormService;
        _pdfGeneratorServiceMock = fixture.PdfGenerator;
        _applicationService = fixture.Service;

        _camp = TestEntities.Camp(_campId, TestEntities.Organizer(_userId, _organizerId), startDate: Now.AddDays(30), capacity: 50, price: 5000m);
    }

    private List<CampApplication> CreateTestApplications(int count)
    {
        var apps = new List<CampApplication>();
        for (int i = 0; i < count; i++)
        {
            var appId = Guid.NewGuid();
            apps.Add(new CampApplication
            {
                Id = appId,
                CampId = _campId,
                ParentId = Guid.NewGuid(),
                Status = ApplicationStatus.PendingCompletion,
                CreatedAt = Now.AddDays(-i),
                SubmittedAt = Now.AddDays(-i)
            });

            _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChildInfo
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = appId,
                    FirstName = $"Child{i}",
                    LastName = $"Lastname{i}",
                    DateOfBirth = Now.AddYears(-10)
                });
            _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((PrimaryGuardian?)null);
            _secondaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((SecondaryGuardian?)null);
        }
        return apps;
    }

    private void SetupCampFound()
    {
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_camp);
    }

    // === CSV Export with applicationIds ===

    [Test]
    public async Task ExportParticipantsCsvAsync_WithApplicationIds_FiltersToSelectedIds()
    {
        SetupCampFound();
        var apps = CreateTestApplications(3);
        var selectedIds = new List<Guid> { apps[0].Id, apps[2].Id };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _userId, false, null, null, null, "createdAt", selectedIds);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(csvData, Is.Not.Null);

        var csvText = System.Text.Encoding.UTF8.GetString(csvData!);
        var lines = csvText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // Header + 2 data rows
        Assert.That(lines.Length, Is.EqualTo(3));
        Assert.That(csvText, Does.Contain("Child0"));
        Assert.That(csvText, Does.Contain("Child2"));
        Assert.That(csvText, Does.Not.Contain("Child1"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_WithNullApplicationIds_ReturnsAll()
    {
        SetupCampFound();
        var apps = CreateTestApplications(3);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _userId, false, null, null, null, "createdAt", null);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(csvData, Is.Not.Null);

        var csvText = System.Text.Encoding.UTF8.GetString(csvData!);
        var lines = csvText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // Header + 3 data rows
        Assert.That(lines.Length, Is.EqualTo(4));
    }

    /// <summary>Splits a line at the export's ";" outside quotes; the quotes stay in the value, as the tests expect them.</summary>
    private static string[] SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var start = 0;
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == CsvField.Separator && !quoted)
            {
                fields.Add(line[start..i]);
                start = i + 1;
            }
        }

        fields.Add(line[start..]);
        return fields.ToArray();
    }

    private string[] ExportRowFor(string csvText, string column, int dataRow = 0)
    {
        var lines = csvText.TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var header = SplitCsvLine(lines[0].TrimEnd('\r'));
        var values = SplitCsvLine(lines[dataRow + 1].TrimEnd('\r'));
        var index = Array.IndexOf(header, column);
        Assert.That(index, Is.GreaterThanOrEqualTo(0), $"column {column}");
        return new[] { values[index] };
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_AgeIsComputedAtCampStart()
    {
        // Regression (domain#18): the participant list counts age at camp start, the export counted it at "today"
        SetupCampFound();
        var apps = CreateTestApplications(1);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(apps[0].Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = apps[0].Id,
                FirstName = "Eva",
                LastName = "Nová",
                // turns 10 between today and the camp start (camp starts in 30 days)
                DateOfBirth = _camp.StartDate.Date.AddYears(-10).AddDays(-1)
            });
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _userId, false, null, null, null, "createdAt", null);

        var csvText = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(ExportRowFor(csvText, "Věk")[0], Is.EqualTo("10"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_ParentSuppliedFormula_IsNeutralized()
    {
        // Regression (security#7, gdpr-email#12): parent input starting with "=" became a live formula in the CSV
        SetupCampFound();
        var apps = CreateTestApplications(1);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(apps[0].Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = apps[0].Id,
                FirstName = "=cmd|' /C calc'!A0",
                LastName = "Nová",
                DateOfBirth = Now.AddYears(-10)
            });
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _userId, false, null, null, null, "createdAt", null);

        var csvText = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(ExportRowFor(csvText, "Jméno")[0], Is.EqualTo("'=cmd|' /C calc'!A0"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_FormulaAfterSemicolon_IsNeutralized()
    {
        // Regression (csv-semicolon): Czech Excel splits the comma-separated file on ';', so a value
        // "Jan;=HYPERLINK(...)" in a middle column started a new cell with a live formula
        SetupCampFound();
        var apps = CreateTestApplications(1);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(apps[0].Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = apps[0].Id,
                FirstName = "Jan;=HYPERLINK(CHAR(104)&B2)",
                LastName = "Nová",
                DateOfBirth = Now.AddYears(-10)
            });
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _userId, false, null, null, null, "createdAt", null);

        var csvText = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(ExportRowFor(csvText, "Jméno")[0], Is.EqualTo("\"Jan;'=HYPERLINK(CHAR(104)&B2)\""));
    }

    [TestCase(true, false, "1603151234")]
    [TestCase(false, false, null)]
    [TestCase(false, true, "1603151234")]
    public async Task ExportParticipantsCsvAsync_BirthNumberFollowsCampPolicy(bool requireBirthNumber, bool isAdmin, string? expected)
    {
        // Regression (domain#25, gdpr-email#6, security#9): one birth-number policy for API, exports and PDF
        _camp.RequireBirthNumber = requireBirthNumber;
        SetupCampFound();
        var apps = CreateTestApplications(1);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(apps[0].Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = apps[0].Id,
                FirstName = "Eva",
                LastName = "Nová",
                DateOfBirth = Now.AddYears(-10),
                BirthNumber = "1603151234"
            });
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _userId, isAdmin, null, null, null, "createdAt", null);

        var csvText = System.Text.Encoding.UTF8.GetString(csvData!);
        if (expected is null)
        {
            // An event that does not ask for the number has no column of it, and the number kept from before is nowhere in the file.
            Assert.That(csvText, Does.Not.Contain("Rodné číslo").And.Not.Contain("1603151234"));
            return;
        }

        Assert.That(ExportRowFor(csvText, "Rodné číslo")[0], Is.EqualTo(expected));
    }

    // === Excel Export ===

    /// <summary>Datové řádky prvního listu exportu jako slovník „hlavička sloupce → hodnota“.</summary>
    private static List<Dictionary<string, string>> ExcelRows(byte[] excelData)
    {
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(excelData));
        var sheet = workbook.Worksheet(1);
        var headers = sheet.Row(1).CellsUsed().ToDictionary(c => c.Address.ColumnNumber, c => c.GetString());
        return sheet.RowsUsed().Skip(1)
            .Select(row => headers.ToDictionary(h => h.Value, h => row.Cell(h.Key).GetString()))
            .ToList();
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_WithApplicationIds_ExportsOnlySelectedApplications()
    {
        SetupCampFound();
        var apps = CreateTestApplications(3);
        var selectedIds = new List<Guid> { apps[1].Id };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (excelData, error, statusCode) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _userId, false, null, null, null, "createdAt", selectedIds);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(ExcelRows(excelData!).Select(r => r["Jméno"]), Is.EqualTo(new[] { "Child1" }));
    }

    [TestCase(true, false, "1603151234")]
    [TestCase(false, false, null)]
    [TestCase(false, true, "1603151234")]
    public async Task ExportParticipantsExcelAsync_BirthNumberFollowsCampPolicy(bool requireBirthNumber, bool isAdmin, string? expected)
    {
        // Same birth-number policy as the CSV export, the API and the print form (domain#25, gdpr-email#6, security#9)
        _camp.RequireBirthNumber = requireBirthNumber;
        SetupCampFound();
        var apps = CreateTestApplications(1);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(apps[0].Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = apps[0].Id,
                FirstName = "Eva",
                LastName = "Nová",
                DateOfBirth = Now.AddYears(-10),
                BirthNumber = "1603151234"
            });
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (excelData, error, statusCode) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _userId, isAdmin, null, null, null, "createdAt", null);

        Assert.That(statusCode, Is.EqualTo(200), error);
        var row = ExcelRows(excelData!).Single();
        Assert.That(row.GetValueOrDefault("Rodné číslo"), Is.EqualTo(expected));
        Assert.That(row.Values.Contains("1603151234"), Is.EqualTo(expected is not null));
    }

    // === PDF ZIP Export ===

    [Test]
    public async Task ExportPrintFormsZipAsync_WithValidIds_ReturnsZipBytes()
    {
        SetupCampFound();
        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new() { Id = app1Id, CampId = _campId, ParentId = Guid.NewGuid(), Status = ApplicationStatus.PendingCompletion, CreatedAt = Now },
            new() { Id = app2Id, CampId = _campId, ParentId = Guid.NewGuid(), Status = ApplicationStatus.PendingCompletion, CreatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _printFormServiceMock.Setup(x => x.GetPrintFormDataForCampAsync(_camp, applications, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, PrintFormPdfData)>
            {
                (app1Id, new PrintFormPdfData { ChildFirstName = "Jan", ChildLastName = "Novak" }),
                (app2Id, new PrintFormPdfData { ChildFirstName = "Eva", ChildLastName = "Dvorakova" }),
            });

        _pdfGeneratorServiceMock.Setup(x => x.GeneratePrintFormPdf(It.IsAny<PrintFormPdfData>()))
            .Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 }); // %PDF

        var (zipData, error, statusCode) = await _applicationService.ExportPrintFormsZipAsync(
            _campId, _userId, false, new List<Guid> { app1Id, app2Id });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(zipData, Is.Not.Null);
        Assert.That(zipData!.Length, Is.GreaterThan(0));
        // Regression (domain#24): the ZIP loaded ~7 queries per application through the single-application path
        _printFormServiceMock.Verify(x => x.GetPrintFormDataAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _printFormServiceMock.Verify(x => x.GetPrintFormDataForCampAsync(_camp, applications, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ExportPrintFormsZipAsync_MoreThanHundredApplications_ExportsAll()
    {
        // The frontend exports print forms of all participants (all pages); a camp with 150 children must work
        SetupCampFound();
        var applications = CreateTestApplications(150);
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        _printFormServiceMock.Setup(x => x.GetPrintFormDataForCampAsync(_camp, applications, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications.Select(a => (a.Id, new PrintFormPdfData { ChildFirstName = "Dítě", ChildLastName = "Test" })).ToList());
        _pdfGeneratorServiceMock.Setup(x => x.GeneratePrintFormPdf(It.IsAny<PrintFormPdfData>()))
            .Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var (zipData, error, statusCode) = await _applicationService.ExportPrintFormsZipAsync(
            _campId, _userId, false, applications.Select(a => a.Id).ToList());

        Assert.That(statusCode, Is.EqualTo(200), error);
        using var archive = new System.IO.Compression.ZipArchive(new System.IO.MemoryStream(zipData!), System.IO.Compression.ZipArchiveMode.Read);
        Assert.That(archive.Entries.Count, Is.EqualTo(150));
    }

    [Test]
    public async Task ExportPrintFormsZipAsync_CancelledRequest_StopsBeforeRendering()
    {
        // When the proxy gives up and closes the connection, the server must stop rendering PDFs
        SetupCampFound();
        var applications = CreateTestApplications(2);
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        _printFormServiceMock.Setup(x => x.GetPrintFormDataForCampAsync(_camp, applications, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications.Select(a => (a.Id, new PrintFormPdfData { ChildFirstName = "Dítě", ChildLastName = "Test" })).ToList());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => _applicationService.ExportPrintFormsZipAsync(
            _campId, _userId, false, applications.Select(a => a.Id).ToList(), cancellation.Token));

        _pdfGeneratorServiceMock.Verify(x => x.GeneratePrintFormPdf(It.IsAny<PrintFormPdfData>()), Times.Never);
    }

    [Test]
    public async Task ExportPrintFormsZipAsync_CampNotFound_Returns404()
    {
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var (zipData, error, statusCode) = await _applicationService.ExportPrintFormsZipAsync(
            _campId, _userId, false, new List<Guid> { Guid.NewGuid() });

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(zipData, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
    }

    [Test]
    public async Task ExportPrintFormsZipAsync_WrongOrganizer_Returns403()
    {
        var otherUserId = Guid.NewGuid();
        SetupCampFound();

        var (zipData, error, statusCode) = await _applicationService.ExportPrintFormsZipAsync(
            _campId, otherUserId, false, new List<Guid> { Guid.NewGuid() });

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(zipData, Is.Null);
    }

    [Test]
    public async Task ExportPrintFormsZipAsync_EmptyResult_Returns404()
    {
        SetupCampFound();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        var (zipData, error, statusCode) = await _applicationService.ExportPrintFormsZipAsync(
            _campId, _userId, false, new List<Guid> { Guid.NewGuid() });

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(zipData, Is.Null);
    }

    [Test]
    public async Task ExportPrintFormsZipAsync_ZipContainsCorrectEntryNames()
    {
        SetupCampFound();
        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new() { Id = appId, CampId = _campId, ParentId = Guid.NewGuid(), Status = ApplicationStatus.PendingCompletion, CreatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _printFormServiceMock.Setup(x => x.GetPrintFormDataForCampAsync(_camp, applications, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<(Guid, PrintFormPdfData)> { (appId, new PrintFormPdfData { ChildFirstName = "Jan", ChildLastName = "Novak" }) });

        _pdfGeneratorServiceMock.Setup(x => x.GeneratePrintFormPdf(It.IsAny<PrintFormPdfData>()))
            .Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var (zipData, error, statusCode) = await _applicationService.ExportPrintFormsZipAsync(
            _campId, _userId, false, new List<Guid> { appId });

        Assert.That(statusCode, Is.EqualTo(200));

        using var zipStream = new System.IO.MemoryStream(zipData!);
        using var archive = new System.IO.Compression.ZipArchive(zipStream, System.IO.Compression.ZipArchiveMode.Read);
        Assert.That(archive.Entries.Count, Is.EqualTo(1));
        Assert.That(archive.Entries[0].Name, Does.StartWith("prihlaska_Jan_Novak_"));
        Assert.That(archive.Entries[0].Name, Does.EndWith(".pdf"));
    }
}
