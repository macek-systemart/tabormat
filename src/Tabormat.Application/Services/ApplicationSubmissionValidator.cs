using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

public class ApplicationSubmissionValidator : IApplicationSubmissionValidator
{
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IPrimaryGuardianRepository _primaryGuardianRepository;
    private readonly ISecondaryGuardianRepository _secondaryGuardianRepository;
    private readonly IApplicationConsentsRepository _consentsRepository;
    private readonly ICustomFieldRepository _customFieldRepository;
    private readonly ICustomFieldValueRepository _customFieldValueRepository;
    private readonly ICampRequiredDocumentRepository _requiredDocumentRepository;
    private readonly IApplicationDocumentRepository _applicationDocumentRepository;

    public ApplicationSubmissionValidator(
        IChildInfoRepository childInfoRepository,
        IPrimaryGuardianRepository primaryGuardianRepository,
        ISecondaryGuardianRepository secondaryGuardianRepository,
        IApplicationConsentsRepository consentsRepository,
        ICustomFieldRepository customFieldRepository,
        ICustomFieldValueRepository customFieldValueRepository,
        ICampRequiredDocumentRepository requiredDocumentRepository,
        IApplicationDocumentRepository applicationDocumentRepository)
    {
        _childInfoRepository = childInfoRepository;
        _primaryGuardianRepository = primaryGuardianRepository;
        _secondaryGuardianRepository = secondaryGuardianRepository;
        _consentsRepository = consentsRepository;
        _customFieldRepository = customFieldRepository;
        _customFieldValueRepository = customFieldValueRepository;
        _requiredDocumentRepository = requiredDocumentRepository;
        _applicationDocumentRepository = applicationDocumentRepository;
    }

    public async Task<string?> ValidateAsync(CampApplication application, CancellationToken cancellationToken = default)
    {
        if (await _childInfoRepository.GetByApplicationIdAsync(application.Id, cancellationToken) is not { } child)
        {
            return "Před odesláním vyplňte údaje o dítěti.";
        }

        var primaryGuardian = await _primaryGuardianRepository.GetByApplicationIdAsync(application.Id, cancellationToken);
        if (primaryGuardian is null && ApplicationFieldRules.MissingOfPrimaryGuardian(application.FieldModes(), null).Count > 0)
        {
            return "Před odesláním vyplňte údaje zákonného zástupce.";
        }

        // A draft can be saved in parts and the event can start to ask for more meanwhile, so what is required is checked once more over what is saved.
        var missing = RequiredApplicationFields.MissingIn(
            application,
            child,
            primaryGuardian,
            await _secondaryGuardianRepository.GetByApplicationIdAsync(application.Id, cancellationToken),
            (await _consentsRepository.GetByApplicationIdAsync(application.Id, cancellationToken))?.ParentNote);
        if (missing.Count > 0)
        {
            return string.Join(" ", missing.Select(ApplicationFieldRules.MissingMessage));
        }

        var requiredFields = (await _customFieldRepository.GetByCampIdAsync(application.CampId, cancellationToken))
            .Where(f => f.IsRequired)
            .OrderBy(f => f.SortOrder)
            .ToList();
        if (requiredFields.Count > 0)
        {
            var values = (await _customFieldValueRepository.GetByApplicationIdAsync(application.Id, cancellationToken))
                .ToDictionary(v => v.CustomFieldId);
            var missingFields = requiredFields
                .Where(f => !values.TryGetValue(f.Id, out var value) || !HasValue(f.FieldType, value))
                .Select(f => f.Label)
                .ToList();
            if (missingFields.Count > 0)
            {
                return $"Vyplňte povinná pole: {string.Join(", ", missingFields)}.";
            }
        }

        var requiredDocuments = (await _requiredDocumentRepository.GetByCampIdAsync(application.CampId, cancellationToken))
            .Where(d => d.SubmissionRequired)
            .ToList();
        if (requiredDocuments.Count > 0)
        {
            var uploaded = (await _applicationDocumentRepository.GetByApplicationIdAsync(application.Id, cancellationToken))
                .Where(d => d.Status != ApplicationDocumentStatus.Rejected)
                .Select(d => d.RequiredDocumentId)
                .ToHashSet();
            var missingDocuments = requiredDocuments
                .Where(d => !uploaded.Contains(d.Id))
                .Select(d => d.Name)
                .ToList();
            if (missingDocuments.Count > 0)
            {
                return $"Nahrajte povinné dokumenty: {string.Join(", ", missingDocuments)}.";
            }
        }

        return null;
    }

    internal static bool HasValue(CustomFieldType fieldType, CustomFieldValue value) => fieldType switch
    {
        CustomFieldType.Number => value.NumberValue.HasValue,
        CustomFieldType.Date => value.DateValue.HasValue,
        CustomFieldType.Checkbox => value.BoolValue == true,
        CustomFieldType.MultiSelect => value.MultiSelectValues is { Length: > 0 },
        CustomFieldType.File => !string.IsNullOrWhiteSpace(value.FileValue),
        _ => !string.IsNullOrWhiteSpace(value.StringValue),
    };
}
