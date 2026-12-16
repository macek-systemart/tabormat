using Tabormat.Shared.Enums;

namespace Tabormat.Shared;

/// <summary>The part of the application a field belongs to.</summary>
public enum ApplicationFieldGroup
{
    Account,
    Child,
    PrimaryGuardian,
    SecondaryGuardian,
    Note
}

/// <summary>
/// A built-in field of the application. <paramref name="Key"/> is stored with the events and stands in the API, so it never changes. <paramref name="Section"/> is the key of the section
/// the field belongs to: a hidden section hides its fields. A locked field is always required and no event changes it.
/// </summary>
public sealed record ApplicationFieldDefinition(
    string Key, string Label, ApplicationFieldGroup Group, ApplicationFieldMode DefaultMode, string? Section = null, bool IsLocked = false)
{
    private static readonly IReadOnlyList<ApplicationFieldMode> AllModes = [ApplicationFieldMode.Hidden, ApplicationFieldMode.Optional, ApplicationFieldMode.Required];

    private static readonly IReadOnlyList<ApplicationFieldMode> LockedModes = [ApplicationFieldMode.Required];

    public IReadOnlyList<ApplicationFieldMode> AllowedModes => IsLocked ? LockedModes : AllModes;
}

/// <summary>
/// The built-in fields of the application and the mode an event has when its organizer set nothing. Only the name of the child and the e-mail of the parent's account are locked.
/// A default is what the server of version 1.0.0 enforced, so an event without settings refuses nothing it took before (the wizard used to ask for more than the server did). The questions an
/// organizer writes himself are custom fields, and the consents follow the texts of the organizer; neither is here.
/// </summary>
public static class ApplicationFieldCatalog
{
    public const string AccountEmail = "account.email";
    public const string ChildFirstName = "child.firstName";
    public const string ChildLastName = "child.lastName";
    public const string ChildDateOfBirth = "child.dateOfBirth";
    public const string ChildGender = "child.gender";
    public const string ChildNationality = "child.nationality";
    public const string ChildBirthNumber = "child.birthNumber";
    public const string ChildInsurance = "child.insurance";
    public const string ChildHealthRestrictions = "child.healthRestrictions";
    public const string PrimaryGuardian = "guardian1";
    public const string PrimaryGuardianName = "guardian1.name";
    public const string PrimaryGuardianRelationship = "guardian1.relationship";
    public const string PrimaryGuardianPhone = "guardian1.phone";
    public const string PrimaryGuardianAddress = "guardian1.address";
    public const string SecondaryGuardian = "guardian2";
    public const string SecondaryGuardianPhone = "guardian2.phone";
    public const string SecondaryGuardianEmail = "guardian2.email";
    public const string SecondaryGuardianAddress = "guardian2.address";
    public const string ParentNote = "parentNote";

    /// <summary>Every field in the order of the application.</summary>
    public static readonly IReadOnlyList<ApplicationFieldDefinition> All =
    [
        new(AccountEmail, "E-mail účtu rodiče", ApplicationFieldGroup.Account, ApplicationFieldMode.Required, IsLocked: true),
        new(ChildFirstName, "Jméno dítěte", ApplicationFieldGroup.Child, ApplicationFieldMode.Required, IsLocked: true),
        new(ChildLastName, "Příjmení dítěte", ApplicationFieldGroup.Child, ApplicationFieldMode.Required, IsLocked: true),
        new(ChildDateOfBirth, "Datum narození", ApplicationFieldGroup.Child, ApplicationFieldMode.Required),
        new(ChildGender, "Pohlaví", ApplicationFieldGroup.Child, ApplicationFieldMode.Optional),
        new(ChildNationality, "Státní občanství", ApplicationFieldGroup.Child, ApplicationFieldMode.Required),
        new(ChildBirthNumber, "Rodné číslo", ApplicationFieldGroup.Child, ApplicationFieldMode.Required),
        new(ChildInsurance, "Zdravotní pojišťovna", ApplicationFieldGroup.Child, ApplicationFieldMode.Required),
        new(ChildHealthRestrictions, "Zdravotní omezení", ApplicationFieldGroup.Child, ApplicationFieldMode.Optional),
        new(PrimaryGuardian, "Zákonný zástupce", ApplicationFieldGroup.PrimaryGuardian, ApplicationFieldMode.Required),
        new(PrimaryGuardianName, "Jméno a příjmení", ApplicationFieldGroup.PrimaryGuardian, ApplicationFieldMode.Required, PrimaryGuardian),
        new(PrimaryGuardianRelationship, "Vztah k dítěti", ApplicationFieldGroup.PrimaryGuardian, ApplicationFieldMode.Optional, PrimaryGuardian),
        new(PrimaryGuardianPhone, "Telefon", ApplicationFieldGroup.PrimaryGuardian, ApplicationFieldMode.Optional, PrimaryGuardian),
        new(PrimaryGuardianAddress, "Adresa", ApplicationFieldGroup.PrimaryGuardian, ApplicationFieldMode.Optional, PrimaryGuardian),
        new(SecondaryGuardian, "Druhý zákonný zástupce", ApplicationFieldGroup.SecondaryGuardian, ApplicationFieldMode.Optional),
        new(SecondaryGuardianPhone, "Telefon", ApplicationFieldGroup.SecondaryGuardian, ApplicationFieldMode.Optional, SecondaryGuardian),
        new(SecondaryGuardianEmail, "E-mail", ApplicationFieldGroup.SecondaryGuardian, ApplicationFieldMode.Optional, SecondaryGuardian),
        new(SecondaryGuardianAddress, "Adresa", ApplicationFieldGroup.SecondaryGuardian, ApplicationFieldMode.Optional, SecondaryGuardian),
        new(ParentNote, "Poznámka rodiče", ApplicationFieldGroup.Note, ApplicationFieldMode.Optional),
    ];

    private static readonly IReadOnlyDictionary<string, ApplicationFieldDefinition> ByKey = All.ToDictionary(f => f.Key, StringComparer.Ordinal);

    public static ApplicationFieldDefinition? Find(string key) => ByKey.GetValueOrDefault(key);
}
