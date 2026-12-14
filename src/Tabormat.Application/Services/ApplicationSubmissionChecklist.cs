using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// What an application still lacks before it can be sent (D-120), see <see cref="IApplicationSubmissionChecklist"/>. It reads what the submission and the forms read and writes
/// nothing; the order of the gaps is the order of the wizard (child, guardian, consents, questions, documents).
/// </summary>
public class ApplicationSubmissionChecklist(
    IApplicationRepository applications,
    IChildInfoRepository children,
    IPrimaryGuardianRepository guardians,
    IApplicationConsentsRepository consents,
    IOrganizerPrivacyPolicyRepository privacyPolicies,
    IOrganizerConsentTextsRepository consentTexts,
    ICustomFieldRepository customFields,
    ICustomFieldValueRepository customFieldValues,
    ICampRequiredDocumentRepository requiredDocuments,
    IApplicationDocumentRepository documents) : IApplicationSubmissionChecklist
{
    public async Task<(SubmissionChecklist? Response, string? Error, int StatusCode)> GetAsync(
        Guid applicationId, Guid parentUserId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var application = await applications.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var gaps = new List<SubmissionGap>();
        var camp = application.Camp;
        var isResubmission = application.Status == ApplicationStatus.PendingCompletion;
        if (!isResubmission && (application.Status != ApplicationStatus.New || application.SubmittedAt is not null))
        {
            gaps.Add(new("already_submitted", "Přihláška už byla odeslána.", []));
            return (new SubmissionChecklist(applicationId, application.CampId, gaps), null, 200);
        }

        if (camp is null || camp.DeletedAt is not null)
        {
            gaps.Add(new("event_unavailable", "Akce už není k dispozici.", []));
            return (new SubmissionChecklist(applicationId, application.CampId, gaps), null, 200);
        }

        if (!isResubmission && !camp.IsRegistrationOpen)
        {
            gaps.Add(new("registration_closed", "Přihlašování na tuto akci není otevřeno.", []));
        }

        var child = await children.GetByApplicationIdAsync(applicationId, cancellationToken);
        if (child is null)
        {
            gaps.Add(new("child", "Chybí údaje o dítěti (jméno, příjmení, datum narození).", []));
        }
        else
        {
            if (camp.RequireBirthNumber && string.Equals(child.Nationality, "CZ", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(child.BirthNumber))
            {
                gaps.Add(new("child_birth_number", "U českého dítěte je potřeba rodné číslo. Doplní ho rodič v aplikaci.", []));
            }

            if (child.HealthInsuranceCompanyId is null && string.IsNullOrWhiteSpace(child.HealthInsuranceCompanyOther))
            {
                gaps.Add(new("child_health_insurance", "Chybí zdravotní pojišťovna dítěte. Doplní ji rodič v aplikaci.", []));
            }
        }

        if (await guardians.GetByApplicationIdAsync(applicationId, cancellationToken) is null)
        {
            gaps.Add(new("guardian", "Chybí údaje zákonného zástupce.", []));
        }

        var given = await consents.GetByApplicationIdAsync(applicationId, cancellationToken);
        var policy = await privacyPolicies.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        var texts = await consentTexts.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        // Without the organizer's policy or consent texts the parent cannot give the consents: say whose step it is, not the parent's.
        var organizerTextMissing = policy is null ? ConsentsService.OrganizerPolicyMissingError
            : !OrganizerConsentTextsService.IsComplete(texts) ? ConsentsService.ConsentTextsMissingError
            : null;
        if (organizerTextMissing is not null)
        {
            gaps.Add(new("consents", $"{organizerTextMissing} Doplní je pořadatel; rodič souhlasy udělí až potom.", []));
        }
        else if (given is null || !ApplicationLifecycleService.HasRequiredConsents(given, camp) || ConsentsService.CurrentWordingError(given, policy, texts) is not null)
        {
            gaps.Add(new("consents", "Chybí povinné souhlasy. Uděluje je rodič v aplikaci.", []));
        }

        var requiredFields = (await customFields.GetByCampIdAsync(application.CampId, cancellationToken)).Where(f => f.IsRequired).OrderBy(f => f.SortOrder).ToList();
        if (requiredFields.Count > 0)
        {
            var values = (await customFieldValues.GetByApplicationIdAsync(applicationId, cancellationToken)).ToDictionary(v => v.CustomFieldId);
            var missing = requiredFields
                .Where(f => !values.TryGetValue(f.Id, out var value) || !ApplicationSubmissionValidator.HasValue(f.FieldType, value))
                .Select(f => f.Label)
                .ToList();
            if (missing.Count > 0)
            {
                gaps.Add(new("custom_fields", "Chybí povinná pole.", missing));
            }
        }

        var required = (await requiredDocuments.GetByCampIdAsync(application.CampId, cancellationToken)).Where(d => d.SubmissionRequired).ToList();
        if (required.Count > 0)
        {
            var uploaded = (await documents.GetByApplicationIdAsync(applicationId, cancellationToken))
                .Where(d => d.Status != ApplicationDocumentStatus.Rejected)
                .Select(d => d.RequiredDocumentId)
                .ToHashSet();
            var missing = required.Where(d => !uploaded.Contains(d.Id)).Select(d => d.Name).ToList();
            if (missing.Count > 0)
            {
                gaps.Add(new("documents", "Chybí povinné dokumenty. Nahrává je rodič v aplikaci.", missing));
            }
        }

        return (new SubmissionChecklist(applicationId, application.CampId, gaps, isResubmission), null, 200);
    }
}
