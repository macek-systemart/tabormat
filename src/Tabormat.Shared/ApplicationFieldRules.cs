using Tabormat.Shared.Enums;

namespace Tabormat.Shared;

/// <summary>The fields of the child that an event can ask for; the name is locked and checked on its own.</summary>
public sealed record ChildFieldValues(DateTime? DateOfBirth, Gender? Gender, string? Nationality, string? BirthNumber, bool HasInsurance, string? HealthRestrictions);

/// <summary>The fields of a guardian. The e-mail of the first guardian is the one of the account, so it says nothing about whether the parent filled the guardian in.</summary>
public sealed record GuardianFieldValues(string? FirstName, string? LastName, Relationship? Relationship, string? Phone, string? Email, string? Address);

/// <summary>
/// What an application lacks under the modes of its event, in one place: the server checks every write and the submission with it and the wizard its steps, so the form never accepts what
/// the API refuses. The format of a value (a birth number, a phone, a length) is checked by the rules of that value.
/// </summary>
public static class ApplicationFieldRules
{
    /// <summary>The nationality of a child nobody was asked about.</summary>
    public const string DefaultNationality = "CZ";

    public static bool IsCzech(string? nationality) =>
        string.IsNullOrWhiteSpace(nationality) || string.Equals(nationality.Trim(), DefaultNationality, StringComparison.OrdinalIgnoreCase);

    /// <summary>The nationality a reader sees: at an event that does not ask for it the Czech one says nothing (it is the default), another one is an answer from the time it was asked for.</summary>
    public static string? ShownNationality(ApplicationFieldModes modes, string? nationality) =>
        modes.IsHidden(ApplicationFieldCatalog.ChildNationality) && IsCzech(nationality) ? null : nationality;

    /// <summary>A required birth number is required of Czech children only.</summary>
    public static bool RequiresBirthNumber(ApplicationFieldModes modes, string? nationality) =>
        modes.IsRequired(ApplicationFieldCatalog.ChildBirthNumber) && IsCzech(nationality);

    /// <summary>The date of birth of a Czech child whose birth number the event takes is the one the number gives.</summary>
    public static bool DerivesDateOfBirth(ApplicationFieldModes modes, string? nationality, string? birthNumber) =>
        !modes.IsHidden(ApplicationFieldCatalog.ChildBirthNumber) && IsCzech(nationality) && !string.IsNullOrWhiteSpace(birthNumber);

    /// <summary>The keys of the required fields of the child without a value, in the order of the form.</summary>
    public static IReadOnlyList<string> MissingOfChild(ApplicationFieldModes modes, ChildFieldValues child)
    {
        var missing = new List<string>();
        Add(missing, modes, ApplicationFieldCatalog.ChildDateOfBirth, child.DateOfBirth is not null);
        Add(missing, modes, ApplicationFieldCatalog.ChildGender, child.Gender is not null);
        Add(missing, modes, ApplicationFieldCatalog.ChildNationality, !string.IsNullOrWhiteSpace(child.Nationality));
        if (RequiresBirthNumber(modes, child.Nationality) && string.IsNullOrWhiteSpace(child.BirthNumber))
        {
            missing.Add(ApplicationFieldCatalog.ChildBirthNumber);
        }

        Add(missing, modes, ApplicationFieldCatalog.ChildInsurance, child.HasInsurance);
        Add(missing, modes, ApplicationFieldCatalog.ChildHealthRestrictions, !string.IsNullOrWhiteSpace(child.HealthRestrictions));
        return missing;
    }

    /// <summary>
    /// The keys of what the first guardian lacks. An optional guardian may stay empty as a whole; once the parent fills something in, its required fields are required. A required guardian
    /// whose fields are all optional needs at least one of them.
    /// </summary>
    public static IReadOnlyList<string> MissingOfPrimaryGuardian(ApplicationFieldModes modes, GuardianFieldValues? guardian)
    {
        if (modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardian))
        {
            return [];
        }

        var isFilled = IsPrimaryGuardianFilled(modes, guardian);
        if (!isFilled && !modes.IsRequired(ApplicationFieldCatalog.PrimaryGuardian))
        {
            return [];
        }

        var missing = new List<string>();
        Add(missing, modes, ApplicationFieldCatalog.PrimaryGuardianName, HasWholeName(guardian));
        Add(missing, modes, ApplicationFieldCatalog.PrimaryGuardianRelationship, guardian?.Relationship is not null);
        Add(missing, modes, ApplicationFieldCatalog.PrimaryGuardianPhone, !string.IsNullOrWhiteSpace(guardian?.Phone));
        Add(missing, modes, ApplicationFieldCatalog.PrimaryGuardianAddress, !string.IsNullOrWhiteSpace(guardian?.Address));
        if (!isFilled && missing.Count == 0 && ApplicationFieldCatalog.All.Any(f => f.Section == ApplicationFieldCatalog.PrimaryGuardian && !modes.IsHidden(f.Key)))
        {
            missing.Add(ApplicationFieldCatalog.PrimaryGuardian);
        }

        return missing;
    }

    /// <summary>
    /// The keys of what the second guardian lacks. A required second guardian has a name and a relationship to the child; of an optional one that the parent started to fill in, only the
    /// fields set as required are required.
    /// </summary>
    public static IReadOnlyList<string> MissingOfSecondaryGuardian(ApplicationFieldModes modes, GuardianFieldValues? guardian)
    {
        if (modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardian))
        {
            return [];
        }

        var isRequired = modes.IsRequired(ApplicationFieldCatalog.SecondaryGuardian);
        if (!isRequired && !IsSecondaryGuardianFilled(modes, guardian))
        {
            return [];
        }

        var missing = new List<string>();
        if (isRequired && (!HasWholeName(guardian) || guardian?.Relationship is null))
        {
            missing.Add(ApplicationFieldCatalog.SecondaryGuardian);
        }

        Add(missing, modes, ApplicationFieldCatalog.SecondaryGuardianPhone, !string.IsNullOrWhiteSpace(guardian?.Phone));
        Add(missing, modes, ApplicationFieldCatalog.SecondaryGuardianEmail, !string.IsNullOrWhiteSpace(guardian?.Email));
        Add(missing, modes, ApplicationFieldCatalog.SecondaryGuardianAddress, !string.IsNullOrWhiteSpace(guardian?.Address));
        return missing;
    }

    /// <summary>Whether the parent gave anything about the first guardian that the event asks for (the e-mail of the account does not count).</summary>
    public static bool IsPrimaryGuardianFilled(ApplicationFieldModes modes, GuardianFieldValues? guardian) =>
        guardian is not null
        && ((!modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianName) && HasAnyName(guardian))
            || (!modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianRelationship) && guardian.Relationship is not null)
            || (!modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianPhone) && !string.IsNullOrWhiteSpace(guardian.Phone))
            || (!modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianAddress) && !string.IsNullOrWhiteSpace(guardian.Address)));

    public static bool IsSecondaryGuardianFilled(ApplicationFieldModes modes, GuardianFieldValues? guardian) =>
        guardian is not null
        && !modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardian)
        && (HasAnyName(guardian)
            || guardian.Relationship is not null
            || (!modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianPhone) && !string.IsNullOrWhiteSpace(guardian.Phone))
            || (!modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianEmail) && !string.IsNullOrWhiteSpace(guardian.Email))
            || (!modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianAddress) && !string.IsNullOrWhiteSpace(guardian.Address)));

    /// <summary>The sentence for a missing field; the API answers with it and the forms may show it.</summary>
    public static string MissingMessage(string key) => key switch
    {
        ApplicationFieldCatalog.ChildDateOfBirth => "Datum narození je povinné.",
        ApplicationFieldCatalog.ChildGender => "Pohlaví dítěte je povinné.",
        ApplicationFieldCatalog.ChildNationality => "Státní občanství dítěte je povinné.",
        ApplicationFieldCatalog.ChildBirthNumber => "Pro české státní občanství je rodné číslo povinné.",
        ApplicationFieldCatalog.ChildInsurance => "Zdravotní pojišťovna dítěte je povinná.",
        ApplicationFieldCatalog.ChildHealthRestrictions => "Zdravotní omezení je povinné. Když dítě žádné nemá, napište to.",
        ApplicationFieldCatalog.PrimaryGuardian => "Údaje zákonného zástupce jsou povinné.",
        ApplicationFieldCatalog.PrimaryGuardianName => "Jméno a příjmení zákonného zástupce je povinné.",
        ApplicationFieldCatalog.PrimaryGuardianRelationship => "Vztah zákonného zástupce k dítěti je povinný.",
        ApplicationFieldCatalog.PrimaryGuardianPhone => "Telefon zákonného zástupce je povinný.",
        ApplicationFieldCatalog.PrimaryGuardianAddress => "Adresa zákonného zástupce je povinná.",
        ApplicationFieldCatalog.SecondaryGuardian => "Jméno, příjmení a vztah druhého zákonného zástupce k dítěti jsou povinné.",
        ApplicationFieldCatalog.SecondaryGuardianPhone => "Telefon druhého zákonného zástupce je povinný.",
        ApplicationFieldCatalog.SecondaryGuardianEmail => "E-mail druhého zákonného zástupce je povinný.",
        ApplicationFieldCatalog.SecondaryGuardianAddress => "Adresa druhého zákonného zástupce je povinná.",
        ApplicationFieldCatalog.ParentNote => "Poznámka rodiče je povinná.",
        _ => $"Pole „{ApplicationFieldCatalog.Find(key)?.Label ?? key}“ je povinné.",
    };

    private static void Add(List<string> missing, ApplicationFieldModes modes, string key, bool hasValue)
    {
        if (!hasValue && modes.IsRequired(key))
        {
            missing.Add(key);
        }
    }

    private static bool HasWholeName(GuardianFieldValues? guardian) => !string.IsNullOrWhiteSpace(guardian?.FirstName) && !string.IsNullOrWhiteSpace(guardian.LastName);

    private static bool HasAnyName(GuardianFieldValues guardian) => !string.IsNullOrWhiteSpace(guardian.FirstName) || !string.IsNullOrWhiteSpace(guardian.LastName);
}
