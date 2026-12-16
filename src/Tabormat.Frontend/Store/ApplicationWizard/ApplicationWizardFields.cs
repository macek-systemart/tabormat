using Tabormat.Shared;

namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>
/// Which parts of the application the wizard shows under the modes of the camp's fields, and what of its state counts.
/// The steps, the rules, the review and the requests ask here, so none of them shows, checks or sends a hidden field.
/// </summary>
public static class ApplicationWizardFields
{
    /// <summary>The second guardian always has a name and a relationship to fill in.</summary>
    public static bool HasSecondaryGuardian(ApplicationFieldModes fields) => !fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardian);

    /// <summary>Whether the camp has the step „Zákonní zástupci“.</summary>
    public static bool HasGuardians(ApplicationFieldModes fields) => fields.HasPrimaryGuardian || HasSecondaryGuardian(fields);

    /// <summary>The second guardian is part of this application: the camp requires them, or the parent added them.</summary>
    public static bool FillsSecondaryGuardian(ApplicationWizardState state, ApplicationFieldModes fields) =>
        HasSecondaryGuardian(fields) && (state.HasSecondaryGuardian || fields.IsRequired(ApplicationFieldCatalog.SecondaryGuardian));

    /// <summary>
    /// The nationality that counts. A camp that does not ask for it goes by what the server holds from the time it did, as the server itself does, and every other child is Czech; a choice
    /// the parent made here before the camp hid the question was never saved, so it does not count.
    /// </summary>
    public static string Nationality(ApplicationWizardState state, ApplicationFieldModes fields) =>
        fields.IsHidden(ApplicationFieldCatalog.ChildNationality) ? state.SavedNationality ?? ApplicationFieldRules.DefaultNationality : state.Nationality;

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
