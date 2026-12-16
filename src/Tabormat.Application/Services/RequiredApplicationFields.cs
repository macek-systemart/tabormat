using Tabormat.Domain.Entities;
using Tabormat.Shared;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// The built-in fields the event requires and the saved application lacks, in the order of the form: what both the submission (<see cref="ApplicationSubmissionValidator"/>) and the checklist
/// of the assistant (<see cref="ApplicationSubmissionChecklist"/>) refuse. The rules themselves are <see cref="ApplicationFieldRules"/>, the same ones every single save uses.
/// </summary>
internal static class RequiredApplicationFields
{
    public static List<string> MissingIn(
        CampApplication application, ChildInfo child, PrimaryGuardian? primaryGuardian, SecondaryGuardian? secondaryGuardian, string? parentNote)
    {
        var modes = application.FieldModes();
        var hasInsurance = child.HealthInsuranceCompanyId is not null || !string.IsNullOrWhiteSpace(child.HealthInsuranceCompanyOther);
        var missing = ApplicationFieldRules.MissingOfChild(modes,
                new ChildFieldValues(child.DateOfBirth, child.Gender, child.Nationality, child.BirthNumber, hasInsurance, child.HealthRestrictions))
            .Concat(ApplicationFieldRules.MissingOfPrimaryGuardian(modes, ApplicationContact.ValuesOf(primaryGuardian)))
            .Concat(ApplicationFieldRules.MissingOfSecondaryGuardian(modes, ApplicationContact.ValuesOf(secondaryGuardian)))
            .ToList();
        if (modes.IsRequired(ApplicationFieldCatalog.ParentNote) && string.IsNullOrWhiteSpace(parentNote))
        {
            missing.Add(ApplicationFieldCatalog.ParentNote);
        }

        return missing;
    }
}
