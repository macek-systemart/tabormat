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
        ILogisticsRepository logisticsRepository)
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
    }

    private record ExportData(
        DateTime CampStartDate,
        bool IncludeBirthNumber,
        List<CampApplication> Applications,
        Dictionary<Guid, ChildInfo> ChildInfos,
        Dictionary<Guid, PrimaryGuardian> PrimaryGuardians,
        Dictionary<Guid, SecondaryGuardian> SecondaryGuardians,
        Dictionary<Guid, Invoice> InvoicesByAppId,
        List<CustomField> CustomFields,
        Dictionary<Guid, List<CustomFieldValue>> CustomFieldValues,
        Dictionary<Guid, string> InsuranceLookup,
        ExportTransport? Transport);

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

        return (new ExportData(camp.StartDate, isAdmin || BirthNumberPolicy.IsVisibleToOrganizer(camp),
            applications, childInfos, primaryGuardians, secondaryGuardians,
            invoicesByAppId, customFields, customFieldValues, insuranceLookup, transport), null, 200);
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

        var csv = GenerateCsv(data.CampStartDate, data.IncludeBirthNumber,
            data.Applications, data.ChildInfos, data.PrimaryGuardians, data.SecondaryGuardians,
            data.InvoicesByAppId, data.CustomFields, data.CustomFieldValues, data.InsuranceLookup, data.Transport);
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

        var excel = GenerateExcel(data.CampStartDate, data.IncludeBirthNumber,
            data.Applications, data.ChildInfos, data.PrimaryGuardians, data.SecondaryGuardians,
            data.InvoicesByAppId, data.CustomFields, data.CustomFieldValues, data.InsuranceLookup, data.Transport);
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

    private static byte[] GenerateCsv(
        DateTime campStartDate,
        bool includeBirthNumber,
        List<CampApplication> applications,
        Dictionary<Guid, ChildInfo> childInfos,
        Dictionary<Guid, PrimaryGuardian> primaryGuardians,
        Dictionary<Guid, SecondaryGuardian> secondaryGuardians,
        Dictionary<Guid, Invoice> invoicesByAppId,
        List<CustomField> customFields,
        Dictionary<Guid, List<CustomFieldValue>> customFieldValues,
        Dictionary<Guid, string> insuranceLookup,
        ExportTransport? transport)
    {
        var sb = new StringBuilder();
        var csCulture = new CultureInfo("cs-CZ");

        // System columns header
        var headers = new List<string>
        {
            "Jméno", "Příjmení", "Datum narození", "Věk", "Pohlaví", "Rodné číslo",
            "Zdravotní pojišťovna", "Zdravotní omezení",
            "Stav přihlášky", "Datum odeslání", "Datum vytvoření", "Stav platby", "Uhrazeno (Kč)", "Zbývá (Kč)",
            "Zákonný zástupce - jméno", "Zákonný zástupce - příjmení",
            "Zákonný zástupce - vztah", "Zákonný zástupce - email", "Zákonný zástupce - telefon",
            "Zákonný zástupce - adresa",
            "Druhý zástupce - jméno", "Druhý zástupce - příjmení",
            "Druhý zástupce - vztah", "Druhý zástupce - email", "Druhý zástupce - telefon"
        };

        if (transport is not null)
        {
            headers.AddRange(ExportTransport.Headers);
        }

        // Add custom field columns
        foreach (var cf in customFields)
        {
            headers.Add(cf.Label);
        }

        sb.AppendLine(CsvField.Row(headers));

        // Data rows
        foreach (var app in applications)
        {
            childInfos.TryGetValue(app.Id, out var child);
            primaryGuardians.TryGetValue(app.Id, out var primary);
            secondaryGuardians.TryGetValue(app.Id, out var secondary);
            invoicesByAppId.TryGetValue(app.Id, out var invoice);

            // Věk k začátku tábora — stejně jako seznam účastníků a filtr věku
            var age = child is not null
                ? ParticipantLookups.CalculateAge(child.DateOfBirth, campStartDate)
                : (int?)null;

            var insuranceName = "";
            if (child?.HealthInsuranceCompanyId is not null && insuranceLookup.TryGetValue(child.HealthInsuranceCompanyId.Value, out var name))
                insuranceName = name;
            else if (!string.IsNullOrEmpty(child?.HealthInsuranceCompanyOther))
                insuranceName = child.HealthInsuranceCompanyOther;

            var fields = new List<string>
            {
                child?.FirstName ?? "",
                child?.LastName ?? "",
                child is not null ? child.DateOfBirth.ToString("dd.MM.yyyy", csCulture) : "",
                age?.ToString() ?? "",
                CzechLabels.ForGender(child?.Gender) ?? "",
                includeBirthNumber ? child?.BirthNumber ?? "" : "",
                insuranceName,
                child?.HealthRestrictions ?? "",
                CzechLabels.ForApplicationStatus(app.Status) ?? app.Status.ToString(),
                app.SubmittedAt?.ToString("dd.MM.yyyy HH:mm", csCulture) ?? "",
                app.CreatedAt.ToString("dd.MM.yyyy HH:mm", csCulture),
                invoice is not null ? CzechLabels.ForInvoiceStatus(invoice.Status) ?? invoice.Status.ToString() : "",
                // D-053: what is paid and what is still due on the current invoice (partial payments).
                invoice is not null ? invoice.PaidAmount.ToString("0.00", csCulture) : "",
                invoice is not null ? InvoicePaymentState.AmountDue(invoice).ToString("0.00", csCulture) : "",
                primary?.FirstName ?? "",
                primary?.LastName ?? "",
                CzechLabels.ForRelationship(primary?.Relationship) ?? "",
                primary?.Email ?? "",
                primary?.Phone ?? "",
                primary?.Address ?? "",
                secondary?.FirstName ?? "",
                secondary?.LastName ?? "",
                CzechLabels.ForRelationship(secondary?.Relationship) ?? "",
                secondary?.Email ?? "",
                secondary?.Phone ?? ""
            };

            if (transport is not null)
            {
                fields.AddRange(transport.Cells(app.Id));
            }

            // Add custom field values
            customFieldValues.TryGetValue(app.Id, out var cfValues);
            var cfValueLookup = cfValues?.ToDictionary(v => v.CustomFieldId) ?? new Dictionary<Guid, CustomFieldValue>();

            foreach (var cf in customFields)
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

    private static byte[] GenerateExcel(
        DateTime campStartDate,
        bool includeBirthNumber,
        List<CampApplication> applications,
        Dictionary<Guid, ChildInfo> childInfos,
        Dictionary<Guid, PrimaryGuardian> primaryGuardians,
        Dictionary<Guid, SecondaryGuardian> secondaryGuardians,
        Dictionary<Guid, Invoice> invoicesByAppId,
        List<CustomField> customFields,
        Dictionary<Guid, List<CustomFieldValue>> customFieldValues,
        Dictionary<Guid, string> insuranceLookup,
        ExportTransport? transport)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Účastníci");
        var csCulture = new CultureInfo("cs-CZ");

        // System columns header
        var headers = new List<string>
        {
            "Jméno", "Příjmení", "Datum narození", "Věk", "Pohlaví", "Rodné číslo",
            "Zdravotní pojišťovna", "Zdravotní omezení",
            "Stav přihlášky", "Datum odeslání", "Datum vytvoření", "Stav platby", "Uhrazeno (Kč)", "Zbývá (Kč)",
            "Zákonný zástupce - jméno", "Zákonný zástupce - příjmení",
            "Zákonný zástupce - vztah", "Zákonný zástupce - email", "Zákonný zástupce - telefon",
            "Zákonný zástupce - adresa",
            "Druhý zástupce - jméno", "Druhý zástupce - příjmení",
            "Druhý zástupce - vztah", "Druhý zástupce - email", "Druhý zástupce - telefon"
        };

        if (transport is not null)
        {
            headers.AddRange(ExportTransport.Headers);
        }

        foreach (var cf in customFields)
        {
            headers.Add(cf.Label);
        }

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
        foreach (var app in applications)
        {
            childInfos.TryGetValue(app.Id, out var child);
            primaryGuardians.TryGetValue(app.Id, out var primary);
            secondaryGuardians.TryGetValue(app.Id, out var secondary);
            invoicesByAppId.TryGetValue(app.Id, out var invoice);

            // Věk k začátku tábora — stejně jako seznam účastníků a filtr věku
            var age = child is not null
                ? ParticipantLookups.CalculateAge(child.DateOfBirth, campStartDate)
                : (int?)null;

            var insuranceName = "";
            if (child?.HealthInsuranceCompanyId is not null && insuranceLookup.TryGetValue(child.HealthInsuranceCompanyId.Value, out var name))
                insuranceName = name;
            else if (!string.IsNullOrEmpty(child?.HealthInsuranceCompanyOther))
                insuranceName = child.HealthInsuranceCompanyOther;

            var col = 1;
            worksheet.Cell(row, col++).Value = child?.FirstName ?? "";
            worksheet.Cell(row, col++).Value = child?.LastName ?? "";
            if (child is not null)
            {
                var dateCell = worksheet.Cell(row, col);
                dateCell.Value = child.DateOfBirth;
                dateCell.Style.DateFormat.Format = "dd.MM.yyyy";
            }
            col++;
            if (age is not null)
                worksheet.Cell(row, col).Value = age.Value;
            col++;
            worksheet.Cell(row, col++).Value = CzechLabels.ForGender(child?.Gender) ?? "";
            worksheet.Cell(row, col++).Value = includeBirthNumber ? child?.BirthNumber ?? "" : "";
            worksheet.Cell(row, col++).Value = insuranceName;
            worksheet.Cell(row, col++).Value = child?.HealthRestrictions ?? "";
            worksheet.Cell(row, col++).Value = CzechLabels.ForApplicationStatus(app.Status) ?? app.Status.ToString();
            if (app.SubmittedAt is not null)
            {
                var dateCell = worksheet.Cell(row, col);
                dateCell.Value = app.SubmittedAt.Value;
                dateCell.Style.DateFormat.Format = "dd.MM.yyyy HH:mm";
            }
            col++;
            var createdCell = worksheet.Cell(row, col++);
            createdCell.Value = app.CreatedAt;
            createdCell.Style.DateFormat.Format = "dd.MM.yyyy HH:mm";
            worksheet.Cell(row, col++).Value = invoice is not null ? CzechLabels.ForInvoiceStatus(invoice.Status) ?? invoice.Status.ToString() : "";
            // D-053: what is paid and what is still due on the current invoice (partial payments).
            if (invoice is not null)
            {
                var paidCell = worksheet.Cell(row, col);
                paidCell.Value = invoice.PaidAmount;
                paidCell.Style.NumberFormat.Format = "#,##0.00";
                var dueCell = worksheet.Cell(row, col + 1);
                dueCell.Value = InvoicePaymentState.AmountDue(invoice);
                dueCell.Style.NumberFormat.Format = "#,##0.00";
            }
            col += 2;
            worksheet.Cell(row, col++).Value = primary?.FirstName ?? "";
            worksheet.Cell(row, col++).Value = primary?.LastName ?? "";
            worksheet.Cell(row, col++).Value = CzechLabels.ForRelationship(primary?.Relationship) ?? "";
            worksheet.Cell(row, col++).Value = primary?.Email ?? "";
            worksheet.Cell(row, col++).Value = primary?.Phone ?? "";
            worksheet.Cell(row, col++).Value = primary?.Address ?? "";
            worksheet.Cell(row, col++).Value = secondary?.FirstName ?? "";
            worksheet.Cell(row, col++).Value = secondary?.LastName ?? "";
            worksheet.Cell(row, col++).Value = CzechLabels.ForRelationship(secondary?.Relationship) ?? "";
            worksheet.Cell(row, col++).Value = secondary?.Email ?? "";
            worksheet.Cell(row, col++).Value = secondary?.Phone ?? "";
            if (transport is not null)
            {
                foreach (var cell in transport.Cells(app.Id))
                {
                    worksheet.Cell(row, col++).Value = cell;
                }
            }

            // Custom field values
            customFieldValues.TryGetValue(app.Id, out var cfValues);
            var cfValueLookup = cfValues?.ToDictionary(v => v.CustomFieldId) ?? new Dictionary<Guid, CustomFieldValue>();

            foreach (var cf in customFields)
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
