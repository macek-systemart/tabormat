using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// Exporty účastníků tábora: CSV (UTF-8 s BOM, <see cref="CsvField"/>), Excel (ClosedXML) a ZIP tiskových přihlášek
/// (PDF).
/// </summary>
public class ParticipantExportService : IParticipantExportService
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly ICampRepository _campRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IPrimaryGuardianRepository _primaryGuardianRepository;
    private readonly ISecondaryGuardianRepository _secondaryGuardianRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly ICustomFieldRepository _customFieldRepository;
    private readonly ICustomFieldValueRepository _customFieldValueRepository;
    private readonly IHealthInsuranceCompanyRepository _healthInsuranceCompanyRepository;
    private readonly IApplicationPrintFormService _printFormService;
    private readonly IPdfGeneratorService _pdfGeneratorService;
    private readonly ILogisticsRepository _logisticsRepository;
    private readonly IApplicationConsentsRepository _consentsRepository;

    /// <summary>
    /// Kolik tiskových přihlášek (PDF) smí obsahovat jeden ZIP export. ZIP vzniká celý v paměti (~37 kB na PDF);
    /// mez je vysoko nad velikostí táborů, frontend exportuje všechny účastníky najednou.
    /// </summary>
    public const int MaxPrintFormsPerExport = 1000;

    public ParticipantExportService(
        IApplicationRepository applicationRepository,
        ICampRepository campRepository,
        IChildInfoRepository childInfoRepository,
        IPrimaryGuardianRepository primaryGuardianRepository,
        ISecondaryGuardianRepository secondaryGuardianRepository,
        IInvoiceRepository invoiceRepository,
        ICustomFieldRepository customFieldRepository,
        ICustomFieldValueRepository customFieldValueRepository,
        IHealthInsuranceCompanyRepository healthInsuranceCompanyRepository,
        IApplicationPrintFormService printFormService,
        IPdfGeneratorService pdfGeneratorService,
        ILogisticsRepository logisticsRepository,
        IApplicationConsentsRepository consentsRepository)
    {
        _applicationRepository = applicationRepository;
        _campRepository = campRepository;
        _childInfoRepository = childInfoRepository;
        _primaryGuardianRepository = primaryGuardianRepository;
        _secondaryGuardianRepository = secondaryGuardianRepository;
        _invoiceRepository = invoiceRepository;
        _customFieldRepository = customFieldRepository;
        _customFieldValueRepository = customFieldValueRepository;
        _healthInsuranceCompanyRepository = healthInsuranceCompanyRepository;
        _printFormService = printFormService;
        _pdfGeneratorService = pdfGeneratorService;
        _logisticsRepository = logisticsRepository;
        _consentsRepository = consentsRepository;
    }

    private record ExportData(
        DateTime CampStartDate,
        bool IncludeBirthNumber,
        ApplicationFieldModes Modes,
        List<CampApplication> Applications,
        Dictionary<Guid, ChildInfo> ChildInfos,
        Dictionary<Guid, PrimaryGuardian> PrimaryGuardians,
        Dictionary<Guid, SecondaryGuardian> SecondaryGuardians,
        Dictionary<Guid, Invoice> InvoicesByAppId,
        List<CustomField> CustomFields,
        Dictionary<Guid, List<CustomFieldValue>> CustomFieldValues,
        Dictionary<Guid, string> InsuranceLookup,
        ExportTransport? Transport,
        Dictionary<Guid, string> SubmittedConsents);

    /// <summary>
    /// The columns "Doprava tam" and "Doprava zpět" of an event that offers transport (D-145): the choice only, the way the table of participants says it. The note and the adults who may collect the child
    /// are the parent's words and personal data of other people (D-146), so a file that is copied and sent on never carries them.
    /// </summary>
    private sealed record ExportTransport(IReadOnlyDictionary<Guid, CampTransportOption> Options, IReadOnlyDictionary<Guid, ApplicationLogistics> Logistics)
    {
        public static readonly string[] Headers = ["Doprava tam", "Doprava zpět"];

        public string[] Cells(Guid applicationId)
        {
            Logistics.TryGetValue(applicationId, out var logistics);
            return [ParticipantTransport.Outbound(logistics, Options).Label ?? "", ParticipantTransport.Return(logistics, Options).Label ?? ""];
        }
    }

    private async Task<(ExportData? Data, string? Error, int StatusCode)> LoadExportDataAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        string sortBy,
        CancellationToken cancellationToken,
        List<Guid>? applicationIds = null)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        ApplicationStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<ApplicationStatus>(status, true, out var parsedStatus))
            {
                return (null, "Neplatná hodnota filtru stavu.", 400);
            }
            statusFilter = parsedStatus;
        }

        var applications = await _applicationRepository.GetAllByCampIdAsync(
            campId, statusFilter, submittedFrom, submittedTo, sortBy, cancellationToken);

        if (applicationIds is { Count: > 0 })
        {
            var idSet = new HashSet<Guid>(applicationIds);
            applications = applications.Where(a => idSet.Contains(a.Id)).ToList();
        }

        var appIds = applications.Select(a => a.Id).ToList();

        // Batch loading: a fixed number of queries instead of four per application
        var childInfos = await ParticipantLookups.LoadChildInfosAsync(_childInfoRepository, appIds, cancellationToken);
        var primaryGuardians = await ParticipantLookups.LoadPrimaryGuardiansAsync(_primaryGuardianRepository, appIds, cancellationToken);
        var secondaryGuardians = appIds.Count > 0
            ? (await _secondaryGuardianRepository.GetByApplicationIdsAsync(appIds, cancellationToken))
                .GroupBy(g => g.ApplicationId)
                .ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<Guid, SecondaryGuardian>();
        var customFieldValues = appIds.Count > 0
            ? (await _customFieldValueRepository.GetByApplicationIdsAsync(appIds, cancellationToken))
                .GroupBy(v => v.ApplicationId)
                .ToDictionary(g => g.Key, g => g.ToList())
            : new Dictionary<Guid, List<CustomFieldValue>>();

        var invoices = appIds.Count > 0
            ? await _invoiceRepository.GetByApplicationIdsAsync(appIds, cancellationToken)
            : new List<Invoice>();
        // The current invoice decides "Stav platby", like the participant list, the detail and the bulk e-mail: a newer
        // cancelled invoice does not hide the paid one it replaced (ParticipantLookups.SelectCurrentInvoice).
        var invoicesByAppId = invoices
            .GroupBy(i => i.ApplicationId)
            .ToDictionary(g => g.Key, g => ParticipantLookups.SelectCurrentInvoice(g)!);

        var customFields = await _customFieldRepository.GetByCampIdWithOptionsAsync(campId, cancellationToken);
        customFields = customFields.OrderBy(cf => cf.SortOrder).ToList();

        var insuranceCompanies = await _healthInsuranceCompanyRepository.GetAllAsync(true, cancellationToken);
        var insuranceLookup = insuranceCompanies.ToDictionary(ic => ic.Id, ic => ic.Name);

        var campOptions = await _logisticsRepository.GetOptionsByCampIdAsync(campId, cancellationToken);
        var transport = campOptions.Count == 0
            ? null
            : new ExportTransport(ParticipantTransport.ById(campOptions), await _logisticsRepository.GetByApplicationIdsAsync(appIds, cancellationToken));

        // Summaries only in the spreadsheet. The print export carries every wording and the submission history.
        var submittedConsents = new Dictionary<Guid, string>();
        if (appIds.Count > 0)
        {
            var byApplication = (await _consentsRepository.GetByApplicationIdsAsync(appIds, cancellationToken)).ToDictionary(c => c.ApplicationId);
            foreach (var application in applications)
            {
                if (!byApplication.TryGetValue(application.Id, out var row) || ConsentHistory.Submissions(row, application).LastOrDefault() is not { } last)
                    continue;
                submittedConsents[application.Id] = last.Answers.Count == 0 ? (last.IsLegacy ? "Nedochováno" : "Bez souhlasů")
                    : string.Join(" | ", last.Answers.Select(a => $"{a.Definition.Name}: {ConsentHistory.Result(a, last.IsLegacy, markOptional: true)}"));
            }
        }
        return (new ExportData(camp.StartDate, isAdmin || BirthNumberPolicy.IsVisibleToOrganizer(camp), camp.FieldModes(),
            applications, childInfos, primaryGuardians, secondaryGuardians,
            invoicesByAppId, customFields, customFieldValues, insuranceLookup, transport, submittedConsents), null, 200);
    }

    public async Task<(byte[]? CsvData, string? Error, int StatusCode)> ExportParticipantsCsvAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        string sortBy,
        List<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default)
    {
        var (data, error, statusCode) = await LoadExportDataAsync(
            campId, userId, isAdmin, status, submittedFrom, submittedTo, sortBy, cancellationToken, applicationIds);

        if (data is null)
        {
            return (null, error, statusCode);
        }

        var csv = GenerateCsv(data);
        return (csv, null, 200);
    }

    public async Task<(byte[]? ExcelData, string? Error, int StatusCode)> ExportParticipantsExcelAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        string sortBy,
        List<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default)
    {
        var (data, error, statusCode) = await LoadExportDataAsync(
            campId, userId, isAdmin, status, submittedFrom, submittedTo, sortBy, cancellationToken, applicationIds);

        if (data is null)
        {
            return (null, error, statusCode);
        }

        var excel = GenerateExcel(data);
        return (excel, null, 200);
    }

    public async Task<(byte[]? ZipData, string? Error, int StatusCode)> ExportPrintFormsZipAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        List<Guid> applicationIds,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Celý ZIP vzniká v paměti jednoho požadavku — omezení drží velikost odpovědi v rozumné mezi
        if (applicationIds.Distinct().Count() > MaxPrintFormsPerExport)
        {
            return (null, $"Najednou lze exportovat nejvýše {MaxPrintFormsPerExport} přihlášek. Vyberte méně přihlášek a export opakujte.", 400);
        }

        var applications = await _applicationRepository.GetByIdsAndCampIdAsync(applicationIds, campId, cancellationToken);
        if (applications.Count == 0)
        {
            return (null, "Žádné přihlášky k exportu.", 404);
        }

        // Data všech přihlášek dávkově (pevný počet dotazů místo ~7 na přihlášku)
        var printForms = await _printFormService.GetPrintFormDataForCampAsync(camp, applications, isAdmin, cancellationToken);

        using var memoryStream = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(memoryStream, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var (applicationId, printData) in printForms)
            {
                // Když proxy spojení zavře (timeout, zavřený prohlížeč), server přestane renderovat
                cancellationToken.ThrowIfCancellationRequested();

                var pdfBytes = _pdfGeneratorService.GeneratePrintFormPdf(printData);
                var entryName = PrintFormEntryName(printData.ChildFirstName, printData.ChildLastName, applicationId);

                var entry = archive.CreateEntry(entryName);
                using var entryStream = entry.Open();
                await entryStream.WriteAsync(pdfBytes, cancellationToken);
            }
        }

        return (memoryStream.ToArray(), null, 200);
    }

    /// <summary>One column of the table: the CSV and the workbook are the same table written in two ways, so they take the columns from one list.</summary>
    private sealed record ExportColumn(string Header, Func<ExportRow, object?> Value, string? Format = null);

    private sealed record ExportRow(CampApplication Application, ChildInfo? Child, PrimaryGuardian? Primary, SecondaryGuardian? Secondary, Invoice? Invoice);

    private const string DateFormat = "dd.MM.yyyy";
    private const string DateTimeFormat = "dd.MM.yyyy HH:mm";

    /// <summary>
    /// The system columns. A field the event does not ask for has no column, unless an exported application has a value from the time it was asked for; a birth number the caller
    /// must not see has an empty column, and none at an event that does not ask for it.
    /// </summary>
    private static List<ExportColumn> SystemColumns(ExportData data, List<ExportRow> rows)
    {
        var columns = new List<ExportColumn>();

        void Add(string header, Func<ExportRow, object?> value, string? field = null, string? format = null)
        {
            if (field is null || data.Modes.IsShown(field, rows.Any(r => value(r) is not (null or ""))))
            {
                columns.Add(new ExportColumn(header, value, format));
            }
        }

        Add("Jméno", r => r.Child?.FirstName);
        Add("Příjmení", r => r.Child?.LastName);
        Add("Datum narození", r => r.Child?.DateOfBirth, ApplicationFieldCatalog.ChildDateOfBirth, DateFormat);
        // Věk k začátku tábora — stejně jako seznam účastníků a filtr věku
        Add("Věk", r => ParticipantLookups.CalculateAge(r.Child?.DateOfBirth, data.CampStartDate), ApplicationFieldCatalog.ChildDateOfBirth);
        Add("Pohlaví", r => CzechLabels.ForGender(r.Child?.Gender), ApplicationFieldCatalog.ChildGender);
        Add("Rodné číslo", r => data.IncludeBirthNumber ? r.Child?.BirthNumber : null, ApplicationFieldCatalog.ChildBirthNumber);
        Add("Zdravotní pojišťovna", r => InsuranceOf(r.Child, data.InsuranceLookup), ApplicationFieldCatalog.ChildInsurance);
        Add("Zdravotní omezení", r => r.Child?.HealthRestrictions, ApplicationFieldCatalog.ChildHealthRestrictions);
        Add("Stav přihlášky", r => CzechLabels.ForApplicationStatus(r.Application.Status) ?? r.Application.Status.ToString());
        Add("Datum odeslání", r => r.Application.SubmittedAt, format: DateTimeFormat);
        Add("Datum vytvoření", r => r.Application.CreatedAt, format: DateTimeFormat);
        Add("Stav platby", r => r.Invoice is { } invoice ? CzechLabels.ForInvoiceStatus(invoice.Status) ?? invoice.Status.ToString() : null);
        // D-053: what is paid and what is still due on the current invoice (partial payments).
        Add("Uhrazeno (Kč)", r => r.Invoice?.PaidAmount);
        Add("Zbývá (Kč)", r => r.Invoice is { } invoice ? InvoicePaymentState.AmountDue(invoice) : null);
        Add("Zákonný zástupce - jméno", r => r.Primary?.FirstName, ApplicationFieldCatalog.PrimaryGuardianName);
        Add("Zákonný zástupce - příjmení", r => r.Primary?.LastName, ApplicationFieldCatalog.PrimaryGuardianName);
        Add("Zákonný zástupce - vztah", r => CzechLabels.ForRelationship(r.Primary?.Relationship), ApplicationFieldCatalog.PrimaryGuardianRelationship);
        // Every application has an address: without a guardian it is the one of the account.
        Add(data.Modes.HasPrimaryGuardian || rows.Any(r => r.Primary is not null) ? "Zákonný zástupce - email" : "E-mail účtu",
            r => ApplicationContact.EmailOf(r.Primary, r.Application));
        Add("Zákonný zástupce - telefon", r => r.Primary?.Phone, ApplicationFieldCatalog.PrimaryGuardianPhone);
        Add("Zákonný zástupce - adresa", r => r.Primary?.Address, ApplicationFieldCatalog.PrimaryGuardianAddress);
        Add("Druhý zástupce - jméno", r => r.Secondary?.FirstName, ApplicationFieldCatalog.SecondaryGuardian);
        Add("Druhý zástupce - příjmení", r => r.Secondary?.LastName, ApplicationFieldCatalog.SecondaryGuardian);
        Add("Druhý zástupce - vztah", r => CzechLabels.ForRelationship(r.Secondary?.Relationship), ApplicationFieldCatalog.SecondaryGuardian);
        Add("Druhý zástupce - email", r => r.Secondary?.Email, ApplicationFieldCatalog.SecondaryGuardianEmail);
        Add("Druhý zástupce - telefon", r => r.Secondary?.Phone, ApplicationFieldCatalog.SecondaryGuardianPhone);
        Add("Druhý zástupce - adresa", r => r.Secondary?.Address, ApplicationFieldCatalog.SecondaryGuardianAddress);
        if (data.SubmittedConsents.Count > 0)
            Add("Souhlasy při odeslání", r => data.SubmittedConsents.GetValueOrDefault(r.Application.Id));
        return columns;
    }

    private static string? InsuranceOf(ChildInfo? child, Dictionary<Guid, string> insuranceLookup) =>
        child?.HealthInsuranceCompanyId is { } id && insuranceLookup.TryGetValue(id, out var name) ? name : child?.HealthInsuranceCompanyOther;

    private static List<ExportRow> RowsOf(ExportData data) =>
        [.. data.Applications.Select(a => new ExportRow(
            a,
            data.ChildInfos.GetValueOrDefault(a.Id),
            data.PrimaryGuardians.GetValueOrDefault(a.Id),
            data.SecondaryGuardians.GetValueOrDefault(a.Id),
            data.InvoicesByAppId.GetValueOrDefault(a.Id)))];

    private static List<string> HeadersOf(ExportData data, List<ExportColumn> columns)
    {
        var headers = columns.Select(c => c.Header).ToList();
        if (data.Transport is not null)
        {
            headers.AddRange(ExportTransport.Headers);
        }

        headers.AddRange(data.CustomFields.Select(cf => cf.Label));
        return headers;
    }

    private static byte[] GenerateCsv(ExportData data)
    {
        var sb = new StringBuilder();
        var csCulture = new CultureInfo("cs-CZ");
        var rows = RowsOf(data);
        var columns = SystemColumns(data, rows);
        sb.AppendLine(CsvField.Row(HeadersOf(data, columns)));

        foreach (var row in rows)
        {
            var fields = columns.Select(c => c.Value(row) switch
            {
                null => "",
                DateTime date => date.ToString(c.Format, csCulture),
                decimal amount => amount.ToString("0.00", csCulture),
                var value => value.ToString() ?? "",
            }).ToList();

            if (data.Transport is not null)
            {
                fields.AddRange(data.Transport.Cells(row.Application.Id));
            }

            // Add custom field values
            data.CustomFieldValues.TryGetValue(row.Application.Id, out var cfValues);
            var cfValueLookup = cfValues?.ToDictionary(v => v.CustomFieldId) ?? new Dictionary<Guid, CustomFieldValue>();

            foreach (var cf in data.CustomFields)
            {
                cfValueLookup.TryGetValue(cf.Id, out var cfv);
                fields.Add(FormatCustomFieldValue(cf, cfv));
            }

            sb.AppendLine(CsvField.Row(fields));
        }

        // UTF-8 BOM + content
        var bom = new byte[] { 0xEF, 0xBB, 0xBF };
        var content = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[bom.Length + content.Length];
        bom.CopyTo(result, 0);
        content.CopyTo(result, bom.Length);
        return result;
    }

    private static byte[] GenerateExcel(ExportData data)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Účastníci");
        var csCulture = new CultureInfo("cs-CZ");
        var rows = RowsOf(data);
        var columns = SystemColumns(data, rows);
        var headers = HeadersOf(data, columns);

        // Write headers (row 1)
        for (var col = 0; col < headers.Count; col++)
        {
            var cell = worksheet.Cell(1, col + 1);
            cell.Value = headers[col];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }

        // Data rows (starting at row 2)
        var row = 2;
        foreach (var exported in rows)
        {
            var col = 1;
            foreach (var column in columns)
            {
                SetExcelValue(worksheet.Cell(row, col++), column.Value(exported), column.Format);
            }

            if (data.Transport is not null)
            {
                foreach (var cell in data.Transport.Cells(exported.Application.Id))
                {
                    worksheet.Cell(row, col++).Value = cell;
                }
            }

            // Custom field values
            data.CustomFieldValues.TryGetValue(exported.Application.Id, out var cfValues);
            var cfValueLookup = cfValues?.ToDictionary(v => v.CustomFieldId) ?? new Dictionary<Guid, CustomFieldValue>();

            foreach (var cf in data.CustomFields)
            {
                cfValueLookup.TryGetValue(cf.Id, out var cfv);
                SetExcelCustomFieldValue(worksheet, row, col, cf, cfv, csCulture);
                col++;
            }

            row++;
        }

        // Auto-fit columns
        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void SetExcelValue(IXLCell cell, object? value, string? format)
    {
        switch (value)
        {
            case null:
                break;
            case DateTime date:
                cell.Value = date;
                cell.Style.DateFormat.Format = format;
                break;
            case decimal amount:
                cell.Value = amount;
                cell.Style.NumberFormat.Format = "#,##0.00";
                break;
            case int number:
                cell.Value = number;
                break;
            default:
                cell.Value = value.ToString() ?? "";
                break;
        }
    }

    private static void SetExcelCustomFieldValue(IXLWorksheet worksheet, int row, int col,
        CustomField field, CustomFieldValue? value, CultureInfo culture)
    {
        if (value is null) return;

        var cell = worksheet.Cell(row, col);
        switch (field.FieldType)
        {
            case CustomFieldType.ShortText:
            case CustomFieldType.LongText:
                cell.Value = value.StringValue ?? "";
                break;
            case CustomFieldType.Number:
                if (value.NumberValue is not null)
                    cell.Value = value.NumberValue.Value;
                break;
            case CustomFieldType.Date:
                if (value.DateValue is not null)
                {
                    cell.Value = value.DateValue.Value;
                    cell.Style.DateFormat.Format = "dd.MM.yyyy";
                }
                break;
            case CustomFieldType.Checkbox:
                cell.Value = value.BoolValue == true ? "Ano" : "Ne";
                break;
            case CustomFieldType.Select:
            case CustomFieldType.MultiSelect:
                cell.Value = string.Join("; ", CustomFieldOptionLabels.Labels(field, value) ?? []);
                break;
            case CustomFieldType.File:
                cell.Value = CustomFieldFile.DisplayName(value.FileValue, field.Label) ?? "";
                break;
            default:
                cell.Value = value.StringValue ?? "";
                break;
        }
    }

    private static string FormatCustomFieldValue(CustomField field, CustomFieldValue? value)
    {
        if (value is null) return "";

        return field.FieldType switch
        {
            CustomFieldType.ShortText or CustomFieldType.LongText => value.StringValue ?? "",
            CustomFieldType.Number => value.NumberValue?.ToString(new CultureInfo("cs-CZ")) ?? "",
            CustomFieldType.Date => value.DateValue?.ToString("dd.MM.yyyy", new CultureInfo("cs-CZ")) ?? "",
            CustomFieldType.Checkbox => value.BoolValue == true ? "Ano" : "Ne",
            CustomFieldType.Select or CustomFieldType.MultiSelect => string.Join("; ", CustomFieldOptionLabels.Labels(field, value) ?? []),
            CustomFieldType.File => CustomFieldFile.DisplayName(value.FileValue, field.Label) ?? "",
            _ => value.StringValue ?? ""
        };
    }

    /// <summary>
    /// Name of one print form inside the ZIP. The child's name is free text from the parent, so only letters, digits and
    /// hyphens survive (whitespace becomes a hyphen): no path separators, dots or drive letters can reach the entry name
    /// and an archive tool cannot write outside the target folder (zip slip).
    /// </summary>
    public static string PrintFormEntryName(string? childFirstName, string? childLastName, Guid applicationId) =>
        $"prihlaska_{SafeNamePart(childFirstName)}_{SafeNamePart(childLastName)}_{applicationId:N}.pdf";

    private static string SafeNamePart(string? value)
    {
        var builder = new StringBuilder();
        foreach (var c in (value ?? string.Empty).Trim())
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(c);
            }
            else if ((c == '-' || char.IsWhiteSpace(c)) && builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var part = builder.ToString().TrimEnd('-');
        if (part.Length > 50)
        {
            part = part[..50].TrimEnd('-');
        }
        return part.Length == 0 ? "dite" : part;
    }
}
