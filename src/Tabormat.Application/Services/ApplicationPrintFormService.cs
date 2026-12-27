using System.Globalization;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

public class ApplicationPrintFormService : IApplicationPrintFormService
{
    private static readonly CultureInfo CzechCulture = CultureInfo.GetCultureInfo("cs-CZ");

    private readonly IApplicationRepository _applicationRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IPrimaryGuardianRepository _primaryGuardianRepository;
    private readonly ISecondaryGuardianRepository _secondaryGuardianRepository;
    private readonly IApplicationConsentsRepository _consentsRepository;
    private readonly IOrganizerPrivacyPolicyRepository _policies;
    private readonly ICustomFieldValueRepository _customFieldValueRepository;
    private readonly IHealthInsuranceCompanyRepository _healthInsuranceCompanyRepository;
    private readonly ICampRequiredDocumentRepository _requiredDocuments;
    private readonly IApplicationDocumentRepository _documents;
    private readonly ILogisticsRepository _logistics;

    public ApplicationPrintFormService(
        IApplicationRepository applicationRepository,
        IChildInfoRepository childInfoRepository,
        IPrimaryGuardianRepository primaryGuardianRepository,
        ISecondaryGuardianRepository secondaryGuardianRepository,
        IApplicationConsentsRepository consentsRepository,
        IOrganizerPrivacyPolicyRepository policies,
        ICustomFieldValueRepository customFieldValueRepository,
        IHealthInsuranceCompanyRepository healthInsuranceCompanyRepository,
        ICampRequiredDocumentRepository requiredDocuments,
        IApplicationDocumentRepository documents,
        ILogisticsRepository logistics)
    {
        _applicationRepository = applicationRepository;
        _childInfoRepository = childInfoRepository;
        _primaryGuardianRepository = primaryGuardianRepository;
        _secondaryGuardianRepository = secondaryGuardianRepository;
        _consentsRepository = consentsRepository;
        _policies = policies;
        _customFieldValueRepository = customFieldValueRepository;
        _healthInsuranceCompanyRepository = healthInsuranceCompanyRepository;
        _requiredDocuments = requiredDocuments;
        _documents = documents;
        _logistics = logistics;
    }

    public async Task<(ParentApplicationFormResponse? Data, string? Error, int StatusCode)> GetParentFormAsync(
        Guid applicationId, Guid userId, bool isAdmin, bool forPdf, CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        // The same owner-only rule as for the parent's reusable documents: no organizer or admin bypass.
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(userId, isAdmin), ResourceAccess.AccessDenied);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }
        if (forPdf && application.SubmittedAt is null)
        {
            return (null, "PDF je dostupné až po odeslání přihlášky.", 404);
        }

        var data = await LoadFormAsync(application, isAdmin, isParentOwner: true, cancellationToken);
        var required = await _requiredDocuments.GetByCampIdAsync(application.CampId, cancellationToken);
        var documents = await _documents.GetByApplicationIdAsync(applicationId, cancellationToken);
        // The bulk lookup deliberately does not load the adults authorized to collect the child.
        var logistics = (await _logistics.GetByApplicationIdsAsync([applicationId], cancellationToken)).GetValueOrDefault(applicationId);
        var options = await _logistics.GetOptionsByCampIdAsync(application.CampId, cancellationToken);
        return (ParentApplicationForm.Build(data, required, documents, logistics, options), null, 200);
    }

    public async Task<(PrintFormPdfData? Data, string? Error, int StatusCode)> GetPrintFormDataAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Authorization: organizer (camp owner) or admin
        // Neodeslaný draft pořadatel nevidí (rodič k němu nedal souhlasy)
        var access = ResourceAccess.ForApplicationAsOrganizer(application, new Caller(userId, isAdmin), AccessIntent.Read, "Nemáte oprávnění zobrazit tiskovou přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        return (await LoadFormAsync(application, isAdmin, isParentOwner: false, cancellationToken), null, 200);
    }

    private async Task<PrintFormPdfData> LoadFormAsync(
        CampApplication application, bool isAdmin, bool isParentOwner, CancellationToken cancellationToken)
    {
        var applicationId = application.Id;
        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var primaryGuardian = await _primaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var secondaryGuardian = await _secondaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var consents = await _consentsRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var customFieldValues = await _customFieldValueRepository.GetByApplicationIdWithFieldAsync(applicationId, cancellationToken);

        // Resolve health insurance company name
        string? healthInsuranceCompanyName = null;
        if (childInfo?.HealthInsuranceCompanyId is not null)
        {
            var company = await _healthInsuranceCompanyRepository.GetByIdAsync(childInfo.HealthInsuranceCompanyId.Value, cancellationToken);
            healthInsuranceCompanyName = company?.Name;
        }
        else if (!string.IsNullOrWhiteSpace(childInfo?.HealthInsuranceCompanyOther))
        {
            healthInsuranceCompanyName = childInfo.HealthInsuranceCompanyOther;
        }

        var submissions = await ConsentHistory.SubmissionsAsync(consents, application, _policies, cancellationToken);
        return BuildPrintFormData(application.Camp, application, isAdmin,
            childInfo, healthInsuranceCompanyName, primaryGuardian, secondaryGuardian, consents, submissions, customFieldValues, isParentOwner);
    }

    public async Task<List<(Guid ApplicationId, PrintFormPdfData Data)>> GetPrintFormDataForCampAsync(
        Camp camp, IReadOnlyList<CampApplication> applications, bool isAdmin, CancellationToken cancellationToken = default)
    {
        if (applications.Count == 0)
        {
            return new List<(Guid, PrintFormPdfData)>();
        }

        var ids = applications.Select(a => a.Id).Distinct().ToList();
        var childInfos = FirstByApplication(await _childInfoRepository.GetByApplicationIdsAsync(ids, cancellationToken), c => c.ApplicationId);
        var primaryGuardians = FirstByApplication(await _primaryGuardianRepository.GetByApplicationIdsAsync(ids, cancellationToken), g => g.ApplicationId);
        var secondaryGuardians = FirstByApplication(await _secondaryGuardianRepository.GetByApplicationIdsAsync(ids, cancellationToken), g => g.ApplicationId);
        var consents = FirstByApplication(await _consentsRepository.GetByApplicationIdsAsync(ids, cancellationToken), c => c.ApplicationId);
        var versions = consents.Values.Where(ConsentHistory.NeedsPolicyRevision).Select(c => c.OrganizerPrivacyPolicyVersion).Distinct().ToArray();
        var policyTexts = versions.Length == 0 ? null : await _policies.GetRevisionTextsAsync(camp.OrganizerId, versions, cancellationToken);
        var customFieldValues = (await _customFieldValueRepository.GetByApplicationIdsWithFieldAsync(ids, cancellationToken))
            .ToLookup(v => v.ApplicationId);
        var insuranceNames = (await _healthInsuranceCompanyRepository.GetAllAsync(true, cancellationToken))
            .ToDictionary(c => c.Id, c => c.Name);

        return applications.Select(application =>
        {
            childInfos.TryGetValue(application.Id, out var childInfo);
            primaryGuardians.TryGetValue(application.Id, out var primaryGuardian);
            secondaryGuardians.TryGetValue(application.Id, out var secondaryGuardian);
            consents.TryGetValue(application.Id, out var applicationConsents);

            string? healthInsuranceCompanyName = null;
            if (childInfo?.HealthInsuranceCompanyId is not null)
            {
                insuranceNames.TryGetValue(childInfo.HealthInsuranceCompanyId.Value, out healthInsuranceCompanyName);
            }
            else if (!string.IsNullOrWhiteSpace(childInfo?.HealthInsuranceCompanyOther))
            {
                healthInsuranceCompanyName = childInfo.HealthInsuranceCompanyOther;
            }

            var submissions = applicationConsents is null ? [] : ConsentHistory.Submissions(applicationConsents, application,
                policyTexts?.GetValueOrDefault(applicationConsents.OrganizerPrivacyPolicyVersion));
            var data = BuildPrintFormData(camp, application, isAdmin, childInfo, healthInsuranceCompanyName,
                primaryGuardian, secondaryGuardian, applicationConsents, submissions, customFieldValues[application.Id].ToList());
            return (application.Id, data);
        }).ToList();
    }

    private static Dictionary<Guid, T> FirstByApplication<T>(List<T> items, Func<T, Guid> applicationId) =>
        items.GroupBy(applicationId).ToDictionary(g => g.Key, g => g.First());

    private static PrintFormPdfData BuildPrintFormData(
        Camp camp,
        CampApplication application,
        bool isAdmin,
        ChildInfo? childInfo,
        string? healthInsuranceCompanyName,
        PrimaryGuardian? primaryGuardian,
        SecondaryGuardian? secondaryGuardian,
        ApplicationConsents? consents,
        List<ConsentSubmission> submissions,
        List<CustomFieldValue> customFieldValues,
        bool isParentOwner = false)
    {
        var data = new PrintFormPdfData
        {
            // Camp header
            CampName = camp.Name,
            EventType = camp.EventType,
            CampStartDate = camp.StartDate,
            CampEndDate = camp.EndDate,
            CampLocation = camp.Location,
            OrganizerName = camp.Organizer.OrganizationName,
            OrganizerContactEmail = camp.Organizer.ContactEmail,
            OrganizerContactPhone = camp.Organizer.ContactPhone,

            // A draft may have no child yet: do not infer a nationality from the print model's default.
            ChildNationality = null,
            SubmittedAt = application.SubmittedAt,

            // Without a guardian (the event may not ask for one) the family is reached at the e-mail of the account
            PrimaryGuardianEmail = ApplicationContact.EmailOf(primaryGuardian, application) ?? string.Empty,
        };

        // Child info
        if (childInfo is not null)
        {
            data.ChildFirstName = childInfo.FirstName;
            data.ChildLastName = childInfo.LastName;
            data.ChildDateOfBirth = childInfo.DateOfBirth;
            data.ChildGender = CzechLabels.ForGender(childInfo.Gender);
            data.ChildNationality = ApplicationFieldRules.ShownNationality(camp.FieldModes(), childInfo.Nationality);
            data.ChildBirthNumber = BirthNumberPolicy.IsVisible(camp, isParentOwner, isAdmin)
                ? childInfo.BirthNumber
                : null;
            data.ChildHealthInsuranceCompanyName = healthInsuranceCompanyName;
            data.ChildHealthRestrictions = childInfo.HealthRestrictions;
        }

        // Primary guardian
        if (primaryGuardian is not null)
        {
            data.PrimaryGuardianFirstName = primaryGuardian.FirstName;
            data.PrimaryGuardianLastName = primaryGuardian.LastName;
            data.PrimaryGuardianRelationship = CzechLabels.ForRelationship(primaryGuardian.Relationship);
            data.PrimaryGuardianPhone = primaryGuardian.Phone;
            data.PrimaryGuardianAddress = primaryGuardian.Address;
        }

        // Secondary guardian
        if (secondaryGuardian is not null && ApplicationContact.HasValue(secondaryGuardian))
        {
            data.HasSecondaryGuardian = true;
            data.SecondaryGuardianFirstName = secondaryGuardian.FirstName;
            data.SecondaryGuardianLastName = secondaryGuardian.LastName;
            data.SecondaryGuardianRelationship = CzechLabels.ForRelationship(secondaryGuardian.Relationship);
            data.SecondaryGuardianEmail = secondaryGuardian.Email;
            data.SecondaryGuardianPhone = secondaryGuardian.Phone;
            data.SecondaryGuardianAddress = secondaryGuardian.Address;
        }

        // Consents
        if (consents is not null)
        {
            foreach (var submission in submissions)
            {
                var title = $"Souhlasy – podání {PragueTime.ToPragueTime(submission.SubmittedAt):dd.MM.yyyy HH:mm}";
                data.ConsentSections.Add(ConsentHistory.Section(title, submission.Answers, submission.IsLegacy));
            }
            if (consents.Evidence is { } evidence && (submissions.Count == 0 || !submissions[^1].Answers.SequenceEqual(evidence.Answers)))
                data.ConsentSections.Add(ConsentHistory.Section("Souhlasy – dosud neodeslané změny", evidence.Answers, false));
            // Only what was sent counts: a draft of a completion neither adds nor removes a page. A legacy submission did not keep refusals.
            if (!isParentOwner && submissions.LastOrDefault() is { IsLegacy: false } latest)
                data.ConsentsToSign = latest.Answers.Where(a => a.Definition.Mode == ApplicationFieldMode.Optional && !a.Accepted).Select(a => a.Definition).ToList();
            data.DataProcessingConsent = consents.DataProcessingConsent;
            data.DataProcessingConsentAt = consents.DataProcessingConsentAt;
            data.CampTermsConsent = consents.CampTermsConsent;
            data.CampTermsConsentAt = consents.CampTermsConsentAt;
            data.OrganizerPrivacyPolicyConsent = consents.OrganizerPrivacyPolicyConsent;
            data.OrganizerPrivacyPolicyConsentAt = consents.OrganizerPrivacyPolicyConsentAt;
            data.OrganizerPrivacyPolicyVersion = consents.OrganizerPrivacyPolicyVersion;
            data.ParentNote = consents.ParentNote;
            if (data.ConsentSections.Count > 0 && !string.IsNullOrWhiteSpace(data.ParentNote))
                data.ConsentSections.Add(new("Poznámka", [new("Poznámka rodiče", data.ParentNote)]));
        }
        else if (application.SubmittedAt is not null)
        {
            data.ConsentSections.Add(ConsentHistory.Section("Souhlasy", [], legacy: true));
        }

        // Custom field values
        foreach (var cfv in customFieldValues)
        {
            var formattedValue = FormatCustomFieldValue(cfv);
            if (formattedValue is not null)
            {
                data.CustomFields.Add(new PrintFormCustomFieldData
                {
                    Label = cfv.CustomField.Label,
                    Value = formattedValue
                });
            }
        }

        return data;
    }

    public static string? FormatCustomFieldValue(CustomFieldValue cfv)
    {
        return cfv.CustomField.FieldType switch
        {
            CustomFieldType.ShortText or CustomFieldType.LongText => cfv.StringValue,
            CustomFieldType.Number => cfv.NumberValue?.ToString("N2", CzechCulture),
            CustomFieldType.Date => cfv.DateValue?.ToString("dd.MM.yyyy"),
            CustomFieldType.Checkbox => cfv.BoolValue == true ? "Ano" : "Ne",
            CustomFieldType.Select => CustomFieldOptionLabels.Labels(cfv.CustomField, cfv)?.FirstOrDefault(),
            CustomFieldType.MultiSelect => CustomFieldOptionLabels.Labels(cfv.CustomField, cfv) is { } labels
                ? string.Join(", ", labels)
                : null,
            CustomFieldType.File => cfv.FileValue is not null ? "Soubor nahrán" : null,
            _ => cfv.StringValue
        };
    }
}
