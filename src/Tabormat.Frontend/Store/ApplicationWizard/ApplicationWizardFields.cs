using Tabormat.Shared;

namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>
/// Which parts of the application the wizard shows under the modes of the camp's fields, and what of its state counts.
/// The steps, the rules, the review and the requests ask here, so none of them shows, checks or sends a hidden field.
/// </summary>
public static class ApplicationWizardFields
{
    /// <summary>The first guardian: hidden as a whole, or left without a single field to fill in (the e-mail is the account's).</summary>
    public static bool HasPrimaryGuardian(ApplicationFieldModes fields) =>
        ApplicationFieldCatalog.All.Any(f => f.Section == ApplicationFieldCatalog.PrimaryGuardian && !fields.IsHidden(f.Key));

    /// <summary>The second guardian always has a name and a relationship to fill in.</summary>
    public static bool HasSecondaryGuardian(ApplicationFieldModes fields) => !fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardian);

    /// <summary>Whether the camp has the step „Zákonní zástupci“.</summary>
    public static bool HasGuardians(ApplicationFieldModes fields) => HasPrimaryGuardian(fields) || HasSecondaryGuardian(fields);

    /// <summary>The second guardian is part of this application: the camp requires them, or the parent added them.</summary>
    public static bool FillsSecondaryGuardian(ApplicationWizardState state, ApplicationFieldModes fields) =>
        HasSecondaryGuardian(fields) && (state.HasSecondaryGuardian || fields.IsRequired(ApplicationFieldCatalog.SecondaryGuardian));

    /// <summary>The nationality that counts: at a camp that does not ask for it every child is Czech, whatever a draft holds.</summary>
    public static string Nationality(ApplicationWizardState state, ApplicationFieldModes fields) =>
        fields.IsHidden(ApplicationFieldCatalog.ChildNationality) ? ApplicationFieldRules.DefaultNationality : state.Nationality;

    public static ChildFieldValues Child(ApplicationWizardState state, ApplicationFieldModes fields) => new(
        state.DateOfBirth?.ToDateTime(TimeOnly.MinValue), state.Gender, Nationality(state, fields), state.BirthNumber,
        state.HealthInsuranceCompanyId.HasValue, state.HealthRestrictions);

    public static GuardianFieldValues PrimaryGuardian(ApplicationWizardState state) => new(
        state.PrimaryGuardianFirstName, state.PrimaryGuardianLastName, state.PrimaryGuardianRelationship,
        state.PrimaryGuardianPhone, state.PrimaryGuardianEmail, state.PrimaryGuardianAddress);

    public static GuardianFieldValues SecondaryGuardian(ApplicationWizardState state) => new(
        state.SecondaryGuardianFirstName, state.SecondaryGuardianLastName, state.SecondaryGuardianRelationship,
        state.SecondaryGuardianPhone, state.SecondaryGuardianEmail, state.SecondaryGuardianAddress);
}
