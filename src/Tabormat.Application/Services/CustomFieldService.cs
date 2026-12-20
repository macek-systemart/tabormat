using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class CustomFieldService : ICustomFieldService
{
    private readonly TeamAccess? _team;
    public const string FileNotEditableAfterSubmitError = "U otázky typu soubor nejde zapnout „měnit po odeslání“: soubor se nahrává zvlášť.";

    private readonly ICustomFieldRepository _customFieldRepository;
    private readonly ICampRepository _campRepository;
    private readonly IApplicationRepository _applicationRepository;
    private readonly TimeProvider _timeProvider;

    public CustomFieldService(
        ICustomFieldRepository customFieldRepository,
        ICampRepository campRepository,
        IApplicationRepository applicationRepository,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _customFieldRepository = customFieldRepository;
        _campRepository = campRepository;
        _applicationRepository = applicationRepository;
        _timeProvider = timeProvider;
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<(CustomFieldResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CreateCustomFieldRequest request,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Auto-calculate SortOrder if not explicitly set (default 0)
        var sortOrder = request.SortOrder;
        if (sortOrder <= 0)
        {
            var existingFields = await _customFieldRepository.GetByCampIdAsync(campId, cancellationToken);
            sortOrder = existingFields.Count > 0
                ? existingFields.Max(f => f.SortOrder) + 1
                : 1;
        }

        var (customField, error) = Build(campId, request, sortOrder, UtcNow);
        if (customField is null)
        {
            return (null, error, 400);
        }

        await _customFieldRepository.AddAsync(customField, cancellationToken);
        await _customFieldRepository.SaveChangesAsync(cancellationToken);

        var response = MapToResponse(customField);
        return (response, null, 201);
    }

    /// <summary>The question a request describes, or why it cannot exist. One check for a question added to an event and for the ones made together with a new event (<see cref="CampService.CreateCampAsync"/>).</summary>
    internal static (CustomField? Field, string? Error) Build(Guid campId, CreateCustomFieldRequest request, int sortOrder, DateTime now)
    {
        // The request's [Required] and [EnumDataType] have already refused a missing type and a number outside the enum;
        // the check stays for direct callers.
        if (request.FieldType is not { } fieldType || !Enum.IsDefined(fieldType))
        {
            return (null, "Neplatný typ pole.");
        }

        var patternError = CustomFieldPattern.Validate(request.ValidationRegex);
        if (patternError is not null)
        {
            return (null, patternError);
        }

        // Validate options for Select/MultiSelect
        if (fieldType == CustomFieldType.Select || fieldType == CustomFieldType.MultiSelect)
        {
            if (request.Options is null || request.Options.Count == 0)
            {
                return (null, "Možnosti jsou povinné pro typy polí Select/MultiSelect.");
            }
        }

        if (request.EditableAfterSubmit && fieldType == CustomFieldType.File)
        {
            return (null, FileNotEditableAfterSubmitError);
        }

        var limitsError = ValidateLimits(
            request.ValidationMinLength, request.ValidationMaxLength, request.ValidationMinValue, request.ValidationMaxValue,
            request.ValidationMinDate, request.ValidationMaxDate,
            fieldType is CustomFieldType.Select or CustomFieldType.MultiSelect ? request.Options : null);
        if (limitsError is not null)
        {
            return (null, limitsError);
        }

        var customField = new CustomField
        {
            Id = Guid.NewGuid(),
            CampId = campId,
            FieldType = fieldType,
            Label = request.Label,
            Description = request.Description,
            IsRequired = request.IsRequired,
            IsSensitive = request.IsSensitive,
            EditableAfterSubmit = request.EditableAfterSubmit,
            SortOrder = sortOrder,
            ValidationMinLength = request.ValidationMinLength,
            ValidationMaxLength = request.ValidationMaxLength,
            ValidationRegex = request.ValidationRegex,
            ValidationMinValue = request.ValidationMinValue,
            ValidationMaxValue = request.ValidationMaxValue,
            ValidationMinDate = ToUtc(request.ValidationMinDate),
            ValidationMaxDate = ToUtc(request.ValidationMaxDate),
            ValidationMaxSelectCount = request.ValidationMaxSelectCount,
            ValidationAllowedFileTypes = NormalizeFileTypes(request.ValidationAllowedFileTypes),
            ValidationMaxFileSizeMB = request.ValidationMaxFileSizeMB,
            CreatedAt = now,
            UpdatedAt = now
        };

        // Add options for Select/MultiSelect, ignore for other types
        if ((fieldType == CustomFieldType.Select || fieldType == CustomFieldType.MultiSelect) && request.Options is not null)
        {
            foreach (var optionDto in request.Options)
            {
                customField.Options.Add(new CustomFieldOption
                {
                    Id = Guid.NewGuid(),
                    CustomFieldId = customField.Id,
                    Value = optionDto.Value,
                    Label = optionDto.Label,
                    SortOrder = optionDto.SortOrder,
                    IsActive = true,
                    CreatedAt = now
                });
            }
        }

        return (customField, null);
    }

    public async Task<(List<CustomFieldResponse>? Response, string? Error, int StatusCode)> GetByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || !await ResourceAccess.CanReadCampDefinitionsAsync(camp, new Caller(userId, isAdmin, _team), _applicationRepository, cancellationToken))
        {
            return (null, "Akce nenalezena.", 404);
        }

        var fields = await _customFieldRepository.GetByCampIdWithOptionsAsync(campId, cancellationToken);
        var response = fields.Select(MapToResponse).ToList();
        return (response, null, 200);
    }

    public async Task<(CustomFieldResponse? Response, string? Error, int StatusCode)> GetByIdAsync(
        Guid campId,
        Guid fieldId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || !await ResourceAccess.CanReadCampDefinitionsAsync(camp, new Caller(userId, isAdmin, _team), _applicationRepository, cancellationToken))
        {
            return (null, "Akce nenalezena.", 404);
        }

        var field = await _customFieldRepository.GetByIdWithOptionsAsync(fieldId, cancellationToken);
        if (field is null || field.CampId != campId)
        {
            return (null, "Vlastní pole nenalezeno.", 404);
        }

        var response = MapToResponse(field);
        return (response, null, 200);
    }

    public async Task<(CustomFieldResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId,
        Guid fieldId,
        Guid userId,
        bool isAdmin,
        UpdateCustomFieldRequest request,
        bool onlyTurnSensitivityOn = false,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var field = await _customFieldRepository.GetByIdWithOptionsAsync(fieldId, cancellationToken);
        if (field is null || field.CampId != campId)
        {
            return (null, "Vlastní pole nenalezeno.", 404);
        }

        // Validate options for Select/MultiSelect
        if (field.FieldType == CustomFieldType.Select || field.FieldType == CustomFieldType.MultiSelect)
        {
            if (request.Options is null || request.Options.Count == 0)
            {
                return (null, "Možnosti jsou povinné pro typy polí Select/MultiSelect.", 400);
            }
        }

        var patternError = CustomFieldPattern.Validate(request.ValidationRegex);
        if (patternError is not null)
        {
            return (null, patternError, 400);
        }

        if (request.EditableAfterSubmit == true && field.FieldType == CustomFieldType.File)
        {
            return (null, FileNotEditableAfterSubmitError, 400);
        }

        var limitsError = ValidateLimits(
            request.ValidationMinLength, request.ValidationMaxLength, request.ValidationMinValue, request.ValidationMaxValue,
            request.ValidationMinDate, request.ValidationMaxDate,
            field.FieldType is CustomFieldType.Select or CustomFieldType.MultiSelect ? request.Options : null);
        if (limitsError is not null)
        {
            return (null, limitsError, 400);
        }

        field.Label = request.Label;
        field.Description = request.Description;
        field.IsRequired = request.IsRequired;
        if (request.IsSensitive is { } isSensitive)
        {
            // The flag read here, under the save, is the one that counts: the caller's own read may be older (A5).
            field.IsSensitive = onlyTurnSensitivityOn ? field.IsSensitive || isSensitive : isSensitive;
        }
        if (request.EditableAfterSubmit is { } editableAfterSubmit)
        {
            field.EditableAfterSubmit = editableAfterSubmit;
        }
        field.SortOrder = request.SortOrder;
        field.ValidationMinLength = request.ValidationMinLength;
        field.ValidationMaxLength = request.ValidationMaxLength;
        field.ValidationRegex = request.ValidationRegex;
        field.ValidationMinValue = request.ValidationMinValue;
        field.ValidationMaxValue = request.ValidationMaxValue;
        field.ValidationMinDate = ToUtc(request.ValidationMinDate);
        field.ValidationMaxDate = ToUtc(request.ValidationMaxDate);
        field.ValidationMaxSelectCount = request.ValidationMaxSelectCount;
        field.ValidationAllowedFileTypes = NormalizeFileTypes(request.ValidationAllowedFileTypes);
        field.ValidationMaxFileSizeMB = request.ValidationMaxFileSizeMB;
        field.UpdatedAt = UtcNow;

        // Replace options for Select/MultiSelect
        if ((field.FieldType == CustomFieldType.Select || field.FieldType == CustomFieldType.MultiSelect) && request.Options is not null)
        {
            field.Options.Clear();
            foreach (var optionDto in request.Options)
            {
                // No Id here on purpose (B-399): the field is already tracked, so EF finds these options only through its collection, and an option whose generated
                // key is already set counts there as an existing row (Modified: an UPDATE of a row that is not there, DbUpdateConcurrencyException). With the key unset
                // EF sees a new row and generates the key itself.
                field.Options.Add(new CustomFieldOption
                {
                    CustomFieldId = field.Id,
                    Value = optionDto.Value,
                    Label = optionDto.Label,
                    SortOrder = optionDto.SortOrder,
                    IsActive = true,
                    CreatedAt = UtcNow
                });
            }
        }

        await _customFieldRepository.SaveChangesAsync(cancellationToken);

        var response = MapToResponse(field);
        return (response, null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId,
        Guid fieldId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return ("Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        var field = await _customFieldRepository.GetByIdAsync(fieldId, cancellationToken);
        if (field is null || field.CampId != campId)
        {
            return ("Vlastní pole nenalezeno.", 404);
        }

        // Check if field has values in applications
        var hasValues = await _customFieldRepository.HasValuesAsync(fieldId, cancellationToken);
        if (hasValues)
        {
            return ("Nelze smazat vlastní pole, které má hodnoty v přihláškách.", 409);
        }

        _customFieldRepository.Remove(field);
        await _customFieldRepository.SaveChangesAsync(cancellationToken);

        return (null, 204);
    }

    /// <summary>
    /// Limits that no answer could satisfy (a minimum above its maximum made a required field impossible to fill in:
    /// every value of the parent was refused, O10) and options that cannot be told apart: the stored value of an option
    /// is its label in lower case, so "M" and "m" would be one choice (O20).
    /// </summary>
    private static string? ValidateLimits(
        int? minLength, int? maxLength, decimal? minValue, decimal? maxValue, DateTime? minDate, DateTime? maxDate,
        IReadOnlyCollection<CustomFieldOptionDto>? options)
    {
        if (minLength > maxLength)
            return "Minimální délka nesmí být větší než maximální.";

        if (minValue > maxValue)
            return "Minimální hodnota nesmí být větší než maximální.";

        if (minDate > maxDate)
            return "Datum „Od“ nesmí být po datu „Do“.";

        var repeated = options?
            .GroupBy(option => option.Value.Trim(), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (repeated is not null)
            return $"Možnost „{repeated.First().Label}“ se opakuje (velká a malá písmena se nerozlišují).";

        return null;
    }

    private static DateTime ToUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);

    private static DateTime? ToUtc(DateTime? dt) =>
        dt.HasValue ? ToUtc(dt.Value) : null;

    private static CustomFieldResponse MapToResponse(CustomField field)
    {
        return new CustomFieldResponse
        {
            Id = field.Id,
            CampId = field.CampId,
            FieldType = field.FieldType,
            Label = field.Label,
            Description = field.Description,
            IsRequired = field.IsRequired,
            IsSensitive = field.IsSensitive,
            EditableAfterSubmit = field.EditableAfterSubmit,
            SortOrder = field.SortOrder,
            ValidationMinLength = field.ValidationMinLength,
            ValidationMaxLength = field.ValidationMaxLength,
            ValidationRegex = field.ValidationRegex,
            ValidationMinValue = field.ValidationMinValue,
            ValidationMaxValue = field.ValidationMaxValue,
            ValidationMinDate = field.ValidationMinDate,
            ValidationMaxDate = field.ValidationMaxDate,
            ValidationMaxSelectCount = field.ValidationMaxSelectCount,
            ValidationAllowedFileTypes = field.ValidationAllowedFileTypes,
            ValidationMaxFileSizeMB = field.ValidationMaxFileSizeMB,
            CreatedAt = field.CreatedAt,
            UpdatedAt = field.UpdatedAt,
            Options = field.Options?.Select(o => new CustomFieldOptionResponse
            {
                Id = o.Id,
                Value = o.Value,
                Label = o.Label,
                SortOrder = o.SortOrder,
                IsActive = o.IsActive
            }).OrderBy(o => o.SortOrder).ToList()
        };
    }

    /// <summary>
    /// Allowed file types of a File field as stored and compared: lower case, without the leading dot, no blanks or
    /// duplicates ("<c>.PDF, .png</c>" → <c>pdf, png</c>, the same rule as required documents); <c>null</c> when nothing
    /// is left, i.e. the default whitelist applies.
    /// </summary>
    public static string[]? NormalizeFileTypes(IEnumerable<string>? fileTypes)
    {
        var normalized = (fileTypes ?? [])
            .Select(DocumentFileTypes.Normalize)
            .Where(type => type.Length > 0)
            .Distinct()
            .ToArray();
        return normalized.Length > 0 ? normalized : null;
    }
}
