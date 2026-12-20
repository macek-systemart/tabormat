using System.Text.Json;
using System.Text.RegularExpressions;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class CustomFieldValueService : ICustomFieldValueService
{
    private readonly TeamAccess? _team;
    private readonly IApplicationRepository _applicationRepository;
    private readonly ICustomFieldRepository _customFieldRepository;
    private readonly ICustomFieldValueRepository _customFieldValueRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly IApplicationChangeLogService _changeLog;
    private readonly TimeProvider _timeProvider;

    public CustomFieldValueService(
        IApplicationRepository applicationRepository,
        ICustomFieldRepository customFieldRepository,
        ICustomFieldValueRepository customFieldValueRepository,
        IFileStorageService fileStorageService,
        IApplicationChangeLogService changeLog,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _customFieldRepository = customFieldRepository;
        _customFieldValueRepository = customFieldValueRepository;
        _fileStorageService = fileStorageService;
        _changeLog = changeLog;
        _timeProvider = timeProvider;
    }

    public async Task<(UpdateCustomFieldValuesResponse? Response, string? Error, int StatusCode)> UpdateValuesAsync(
        Guid applicationId,
        Guid parentUserId,
        UpdateCustomFieldValuesRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        // Load application with camp
        var application = await _applicationRepository.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Ownership check
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // A draft and a completion the organizer asked for are the parent's whole; a sent application is open only to the questions the organizer marked, until the deadline (D-143).
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var mode = ParentEditWindow.ModeOf(application, application.Camp, nowUtc);
        if (mode == ApplicationEditMode.Closed)
        {
            return (null, ParentEditWindow.ClosedReason(application, application.Camp, nowUtc), 400);
        }

        // Load custom fields for this camp (with options for Select/MultiSelect validation)
        var campFields = await _customFieldRepository.GetByCampIdWithOptionsAsync(application.CampId, cancellationToken);
        var campFieldsDict = campFields.ToDictionary(f => f.Id);

        // Load existing values for this application
        var existingValues = await _customFieldValueRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var existingValuesDict = existingValues.ToDictionary(v => v.CustomFieldId);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var resultValues = new List<CustomFieldValueItemResponse>();
        var changes = new List<FieldChange>();

        // Deduplicate by CustomFieldId (last value wins) to guard against double-render in Blazor WASM
        var deduplicatedValues = request.Values
            .GroupBy(v => v.CustomFieldId)
            .Select(g => g.Last())
            .ToList();

        foreach (var item in deduplicatedValues)
        {
            // Validate customFieldId exists and belongs to this camp
            if (!campFieldsDict.TryGetValue(item.CustomFieldId, out var fieldDef))
            {
                return (null, $"Vlastní pole '{item.CustomFieldId}' nenalezeno nebo nepatří k {EventTypeLabelService.GetDemonstrativeName(application.Camp.EventType, CzechCase.Dative)}.", 400);
            }

            if (mode == ApplicationEditMode.AfterSubmit && !fieldDef.EditableAfterSubmit)
            {
                return (null, $"Odpověď na „{fieldDef.Label}“ se po odeslání přihlášky měnit nedá. Napište pořadateli.", 400);
            }

            // Validate value according to field type and rules
            var validationError = ValidateFieldValue(fieldDef, item.Value);
            if (validationError is not null)
            {
                return (null, $"Pole '{fieldDef.Label}': {validationError}", 400);
            }

            // Get or create CustomFieldValue
            CustomFieldValue cfv;
            string? displayBefore = null;
            if (existingValuesDict.TryGetValue(item.CustomFieldId, out var existing))
            {
                displayBefore = DisplayValue(fieldDef, existing);
                cfv = existing;
                cfv.UpdatedAt = now;
            }
            else
            {
                cfv = new CustomFieldValue
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = applicationId,
                    CustomFieldId = item.CustomFieldId,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                await _customFieldValueRepository.AddAsync(cfv, cancellationToken);
            }

            // Clear all value fields first
            cfv.StringValue = null;
            cfv.NumberValue = null;
            cfv.DateValue = null;
            cfv.BoolValue = null;
            cfv.MultiSelectValues = null;
            // Note: FileValue is not cleared - handled by separate upload endpoint

            // Set the appropriate value field
            SetFieldValue(cfv, fieldDef.FieldType, item.Value);

            // The history of a sent application keeps the values only of a question that is not sensitive (D-144).
            changes.Add(new FieldChange($"customField:{fieldDef.Id}", fieldDef.Label, displayBefore, DisplayValue(fieldDef, cfv), HideValues: fieldDef.IsSensitive));

            resultValues.Add(new CustomFieldValueItemResponse
            {
                Id = cfv.Id,
                CustomFieldId = cfv.CustomFieldId,
                StringValue = cfv.StringValue,
                NumberValue = cfv.NumberValue,
                DateValue = cfv.DateValue,
                BoolValue = cfv.BoolValue,
                FileName = CustomFieldFile.DisplayName(cfv.FileValue, fieldDef.Label),
                MultiSelectValues = cfv.MultiSelectValues
            });
        }

        var batch = await _changeLog.RecordAsync(application, parentUserId, ChangeActor.Parent, changes, cancellationToken: cancellationToken);
        await _customFieldValueRepository.SaveChangesAsync(cancellationToken);
        await _changeLog.NotifyAsync(application, batch, cancellationToken);

        var response = new UpdateCustomFieldValuesResponse
        {
            ApplicationId = applicationId,
            Values = resultValues,
            UpdatedAt = now
        };

        return (response, null, 200);
    }

    public async Task<(UploadCustomFieldFileResponse? Response, string? Error, int StatusCode)> UploadFileAsync(
        Guid applicationId,
        Guid customFieldId,
        Guid parentUserId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        bool isAdmin = false,
        CancellationToken cancellationToken = default,
        Guid? draftProfileId = null,
        bool draftOnly = false)
    {
        // Load application with camp
        var application = await _applicationRepository.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Ownership check
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (application.DraftProfileId != draftProfileId || (draftOnly && application.SubmittedAt is not null))
            return (null, ResourceAccess.DraftChanged, 409);

        // Load the custom field
        var customField = await _customFieldRepository.GetByIdAsync(customFieldId, cancellationToken);
        if (customField is null)
        {
            return (null, "Vlastní pole nenalezeno.", 404);
        }

        // Validate field belongs to the application's camp
        if (customField.CampId != application.CampId)
        {
            return (null, $"Vlastní pole nepatří k {EventTypeLabelService.GetDemonstrativeName(application.Camp.EventType, CzechCase.Dative)}.", 400);
        }

        // The mode comes after the checks of whose field it is, so a foreign field is refused as foreign whatever state the application is in.
        // A file is uploaded by its own call, which a question marked "měnit po odeslání" does not cover (a file question cannot be marked): only in a draft and in a completion (D-143).
        if (ParentEditWindow.ModeOf(application, application.Camp, _timeProvider.GetUtcNow().UtcDateTime) != ApplicationEditMode.Full)
        {
            return (null, "Soubory lze nahrávat pouze u rozepsané přihlášky nebo u přihlášky, kterou pořadatel vrátil k doplnění.", 400);
        }

        // Validate field type is File
        if (customField.FieldType != CustomFieldType.File)
        {
            return (null, "Toto vlastní pole není pole pro nahrávání souborů.", 400);
        }

        // Validate file type: the field's own list, otherwise the default whitelist (no arbitrary types)
        // Both sides normalized like required documents: the organizer may have entered ".pdf" or "PDF" (the UI suggests
        // ".pdf, .jpg"), fields saved before normalization still carry them.
        var allowedFileTypes = CustomFieldService.NormalizeFileTypes(customField.ValidationAllowedFileTypes)
            ?? CustomFieldFileDefaults.AllowedFileTypes;
        var fileExtension = DocumentFileTypes.Normalize(Path.GetExtension(fileName));
        if (!allowedFileTypes.Contains(fileExtension))
        {
            return (null, $"Typ souboru '{fileExtension}' není povolen. Povolené typy: {string.Join(", ", allowedFileTypes)}.", 400);
        }

        // Validate file size: the field's own limit, otherwise the default cap
        var maxFileSizeMB = customField.ValidationMaxFileSizeMB ?? CustomFieldFileDefaults.MaxFileSizeMB;
        if (fileSizeBytes > (long)maxFileSizeMB * 1024 * 1024)
        {
            return (null, $"Soubor překračuje maximální povolenou velikost {maxFileSizeMB} MB.", 400);
        }

        // Upload the file
        var (filePath, uploadError, uploadStatusCode) = await _fileStorageService.UploadCustomFieldFileAsync(
            applicationId, customFieldId, fileName, fileStream, fileSizeBytes, cancellationToken);

        if (filePath is null)
        {
            return (null, uploadError, uploadStatusCode);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Get or create CustomFieldValue
        var existingValue = await _customFieldValueRepository.GetByApplicationAndFieldAsync(applicationId, customFieldId, cancellationToken);
        var oldPath = existingValue?.FileValue;
        if (existingValue is not null)
        {
            existingValue.FileValue = filePath;
            existingValue.UpdatedAt = now;
        }
        else
        {
            var newValue = new CustomFieldValue
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                CustomFieldId = customFieldId,
                FileValue = filePath,
                CreatedAt = now,
                UpdatedAt = now
            };
            await _customFieldValueRepository.AddAsync(newValue, cancellationToken);
            existingValue = newValue;
        }

        if (application.SubmittedAt is null) application.UpdatedAt = now;
        try
        {
            await _customFieldValueRepository.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await _fileStorageService.DeleteFileAsync(filePath, CancellationToken.None);
            throw;
        }
        if (!string.IsNullOrEmpty(oldPath)) await _fileStorageService.DeleteFileAsync(oldPath, cancellationToken);

        var response = new UploadCustomFieldFileResponse
        {
            CustomFieldValueId = existingValue.Id,
            ApplicationId = applicationId,
            CustomFieldId = customFieldId,
            FileName = CustomFieldFile.DisplayName(filePath, customField.Label)!,
            UploadedAt = now
        };

        return (response, null, 200);
    }

    public async Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetFileAsync(
        Guid applicationId,
        Guid customFieldId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, null, null, "Přihláška nenalezena.", 404);
        }

        // Same rule as the application document download: parent owner, organizer of the camp, admin
        // Neodeslaný draft vidí jen rodič (a admin); pořadateli neexistuje
        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team), "Nemáte oprávnění stáhnout tento soubor.");
        if (access.IsDenied)
        {
            return (null, null, null, access.Error, access.StatusCode);
        }

        var customField = await _customFieldRepository.GetByIdAsync(customFieldId, cancellationToken);
        var value = await _customFieldValueRepository.GetByApplicationAndFieldAsync(applicationId, customFieldId, cancellationToken);
        if (customField is null || customField.FieldType != CustomFieldType.File || string.IsNullOrEmpty(value?.FileValue))
        {
            return (null, null, null, "Soubor nenalezen.", 404);
        }

        var (fileBytes, fileError, fileStatusCode) = await _fileStorageService.GetFileAsync(value.FileValue, cancellationToken);
        if (fileBytes is null)
        {
            return (null, null, null, fileError ?? "Soubor nenalezen.", fileStatusCode);
        }

        return (fileBytes, CustomFieldFile.DisplayName(value.FileValue, customField.Label),
            CustomFieldFile.ContentType(value.FileValue), null, 200);
    }

    public async Task<(GetApplicationCustomFieldValuesResponse? Response, string? Error, int StatusCode)> GetValuesAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Neodeslaný draft vidí jen rodič (a admin); pořadateli neexistuje
        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team), "Nemáte oprávnění zobrazit tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Load custom fields for this camp (ordered by SortOrder); the options resolve the stored values to labels
        var campFields = await _customFieldRepository.GetByCampIdWithOptionsAsync(application.CampId, cancellationToken);
        var campFieldsDict = campFields.ToDictionary(f => f.Id);

        // Load existing values for this application
        var existingValues = await _customFieldValueRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var existingValuesDict = existingValues.ToDictionary(v => v.CustomFieldId);

        var items = new List<ApplicationCustomFieldValueItem>();

        foreach (var field in campFields)
        {
            var item = new ApplicationCustomFieldValueItem
            {
                CustomFieldId = field.Id,
                CustomFieldLabel = field.Label,
                FieldType = field.FieldType,
                IsSensitive = field.IsSensitive
            };

            if (existingValuesDict.TryGetValue(field.Id, out var value))
            {
                item.StringValue = value.StringValue;
                item.NumberValue = value.NumberValue;
                item.DateValue = value.DateValue;
                item.BoolValue = value.BoolValue;
                item.FileName = CustomFieldFile.DisplayName(value.FileValue, field.Label);
                item.MultiSelectValues = value.MultiSelectValues;
                item.SelectedOptionLabels = CustomFieldOptionLabels.Labels(field, value);
            }

            items.Add(item);
        }

        var response = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = applicationId,
            Values = items
        };

        return (response, null, 200);
    }

    /// <summary>The answer as a person reads it (the history of a sent application, D-144): the label of a chosen option, "Ano" or "Ne", a date as "d. M. yyyy"; null for no answer.</summary>
    internal static string? DisplayValue(CustomField field, CustomFieldValue value)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("cs-CZ");
        return field.FieldType switch
        {
            CustomFieldType.ShortText or CustomFieldType.LongText => value.StringValue,
            CustomFieldType.Number => value.NumberValue?.ToString("0.##", culture),
            CustomFieldType.Date => value.DateValue?.ToString("d. M. yyyy", culture),
            CustomFieldType.Checkbox => value.BoolValue is { } on ? (on ? "Ano" : "Ne") : null,
            CustomFieldType.Select or CustomFieldType.MultiSelect => CustomFieldOptionLabels.Labels(field, value) is { Length: > 0 } labels ? string.Join(", ", labels) : null,
            _ => null,
        };
    }

    internal static string? ValidateFieldValue(CustomField field, object? value)
    {
        // Null/empty value is allowed (IsRequired is checked at submission time by ApplicationSubmissionValidator)
        if (value is null)
        {
            return null;
        }

        switch (field.FieldType)
        {
            case CustomFieldType.ShortText:
            case CustomFieldType.LongText:
            {
                var strValue = ConvertToString(value);
                if (strValue is null)
                {
                    return "Hodnota musí být řetězec.";
                }

                if (field.ValidationMinLength.HasValue && strValue.Length < field.ValidationMinLength.Value)
                {
                    return $"Hodnota musí mít alespoň {PluralForms.Characters(field.ValidationMinLength.Value)}.";
                }

                if (field.ValidationMaxLength.HasValue && strValue.Length > field.ValidationMaxLength.Value)
                {
                    return $"Hodnota smí mít nejvýše {PluralForms.Characters(field.ValidationMaxLength.Value)}.";
                }

                if (!string.IsNullOrEmpty(field.ValidationRegex))
                {
                    try
                    {
                        if (!Regex.IsMatch(strValue, field.ValidationRegex, RegexOptions.None, CustomFieldPattern.MatchTimeout))
                        {
                            return $"Hodnota neodpovídá požadovanému vzoru.";
                        }
                    }
                    catch (RegexParseException)
                    {
                        return "Pro toto pole je nakonfigurován neplatný validační vzor.";
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        return "Hodnotu se nepodařilo ověřit validačním vzorem pole. Kontaktujte pořadatele.";
                    }
                }

                return null;
            }

            case CustomFieldType.Number:
            {
                var numValue = ConvertToDecimal(value);
                if (numValue is null)
                {
                    return "Hodnota musí být číslo.";
                }

                if (field.ValidationMinValue.HasValue && numValue.Value < field.ValidationMinValue.Value)
                {
                    return $"Hodnota musí být alespoň {CzechFormat.Number(field.ValidationMinValue.Value)}.";
                }

                if (field.ValidationMaxValue.HasValue && numValue.Value > field.ValidationMaxValue.Value)
                {
                    return $"Hodnota smí být nejvýše {CzechFormat.Number(field.ValidationMaxValue.Value)}.";
                }

                return null;
            }

            case CustomFieldType.Date:
            {
                var dateValue = ConvertToDateTime(value);
                if (dateValue is null)
                {
                    return "Hodnota musí být platné datum.";
                }

                if (field.ValidationMinDate.HasValue && dateValue.Value < field.ValidationMinDate.Value)
                {
                    return $"Datum musí být {field.ValidationMinDate.Value:yyyy-MM-dd} nebo později.";
                }

                if (field.ValidationMaxDate.HasValue && dateValue.Value > field.ValidationMaxDate.Value)
                {
                    return $"Datum musí být {field.ValidationMaxDate.Value:yyyy-MM-dd} nebo dříve.";
                }

                return null;
            }

            case CustomFieldType.Select:
            {
                var strValue = ConvertToString(value);
                if (strValue is null)
                {
                    return "Hodnota musí být řetězec.";
                }

                var validOptions = field.Options
                    .Where(o => o.IsActive)
                    .Select(o => o.Value)
                    .ToHashSet();

                if (!validOptions.Contains(strValue))
                {
                    return $"Hodnota '{strValue}' není platná možnost.";
                }

                return null;
            }

            case CustomFieldType.MultiSelect:
            {
                var values = ConvertToStringArray(value);
                if (values is null)
                {
                    return "Hodnota musí být pole řetězců.";
                }

                var validOptions = field.Options
                    .Where(o => o.IsActive)
                    .Select(o => o.Value)
                    .ToHashSet();

                foreach (var v in values)
                {
                    if (!validOptions.Contains(v))
                    {
                        return $"Hodnota '{v}' není platná možnost.";
                    }
                }

                if (field.ValidationMaxSelectCount.HasValue && values.Length > field.ValidationMaxSelectCount.Value)
                {
                    return $"Nelze vybrat více než {PluralForms.Format(field.ValidationMaxSelectCount.Value, "možnost", "možnosti", "možností")}.";
                }

                return null;
            }

            case CustomFieldType.Checkbox:
            {
                var boolValue = ConvertToBool(value);
                if (boolValue is null)
                {
                    return "Hodnota musí být boolean.";
                }

                return null;
            }

            case CustomFieldType.File:
            {
                // File values are handled by a separate upload endpoint
                return "Hodnoty souborů nelze nastavit přes tento endpoint. Použijte endpoint pro nahrávání souborů.";
            }

            default:
                return "Neznámý typ pole.";
        }
    }

    private static void SetFieldValue(CustomFieldValue cfv, CustomFieldType fieldType, object? value)
    {
        if (value is null)
        {
            return;
        }

        switch (fieldType)
        {
            case CustomFieldType.ShortText:
            case CustomFieldType.LongText:
                cfv.StringValue = ConvertToString(value);
                break;
            case CustomFieldType.Number:
                cfv.NumberValue = ConvertToDecimal(value);
                break;
            case CustomFieldType.Date:
                cfv.DateValue = ConvertToDateTime(value);
                break;
            case CustomFieldType.Select:
                cfv.StringValue = ConvertToString(value);
                break;
            case CustomFieldType.MultiSelect:
                cfv.MultiSelectValues = ConvertToStringArray(value);
                break;
            case CustomFieldType.Checkbox:
                cfv.BoolValue = ConvertToBool(value);
                break;
        }
    }

    private static string? ConvertToString(object? value)
    {
        if (value is string s) return s;
        if (value is JsonElement je && je.ValueKind == JsonValueKind.String) return je.GetString();
        return value?.ToString();
    }

    private static decimal? ConvertToDecimal(object? value)
    {
        if (value is decimal d) return d;
        if (value is int i) return i;
        if (value is long l) return l;
        if (value is double dbl) return (decimal)dbl;
        if (value is float f) return (decimal)f;
        if (value is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.Number && je.TryGetDecimal(out var jd)) return jd;
        }
        if (value is string s && decimal.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var sd)) return sd;
        return null;
    }

    private static DateTime? ConvertToDateTime(object? value)
    {
        if (value is DateTime dt) return EnsureUtc(dt);
        if (value is JsonElement je && je.ValueKind == JsonValueKind.String)
        {
            if (DateTime.TryParse(je.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var jdt))
                return EnsureUtc(jdt);
        }
        if (value is string s && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var sdt))
            return EnsureUtc(sdt);
        return null;
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);

    private static bool? ConvertToBool(object? value)
    {
        if (value is bool b) return b;
        if (value is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.True) return true;
            if (je.ValueKind == JsonValueKind.False) return false;
        }
        if (value is string s && bool.TryParse(s, out var sb)) return sb;
        return null;
    }

    private static string[]? ConvertToStringArray(object? value)
    {
        if (value is string[] arr) return arr;
        if (value is List<string> list) return list.ToArray();
        if (value is JsonElement je && je.ValueKind == JsonValueKind.Array)
        {
            var result = new List<string>();
            foreach (var el in je.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String)
                {
                    result.Add(el.GetString()!);
                }
                else
                {
                    return null;
                }
            }
            return result.ToArray();
        }
        if (value is IEnumerable<object> enumerable)
        {
            var result = new List<string>();
            foreach (var item in enumerable)
            {
                if (item is string s) result.Add(s);
                else if (item is JsonElement jel && jel.ValueKind == JsonValueKind.String) result.Add(jel.GetString()!);
                else return null;
            }
            return result.ToArray();
        }
        return null;
    }
}
