using System.Text.RegularExpressions;
using Tabormat.Frontend.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>
/// The rules of the application wizard's steps, as messages keyed by the field names the steps read their errors by.
/// The birth number, e-mail and phone rules are the server's (<see cref="BirthNumber"/> and <see cref="ContactRules"/>
/// in Shared), and so is what the camp requires (<see cref="ApplicationFieldRules"/>), so the wizard never accepts what the
/// API rejects; the messages are the wizard's own. A field the camp hides is not checked, even when a draft has a value in
/// it, and every message belongs to a field on the page. The page decides when a step is checked
/// (<c>Pages/Parent/ApplicationWizard.razor</c>).
/// </summary>
public static class ApplicationWizardValidator
{
    /// <summary>The terms consent exists only when the camp has terms with a text.</summary>
    public static bool ShowsCampTermsConsent(CampDetailResponse? camp)
        => camp?.TermsEnabled == true && !string.IsNullOrWhiteSpace(camp?.TermsText);

    /// <summary>Step „Údaje o dítěti“.</summary>
    /// <param name="today">Today in Prague: the date of birth must be before it.</param>
    public static Dictionary<string, string> ValidateChild(ApplicationWizardState state, CampDetailResponse? camp, DateOnly today)
    {
        var errors = new Dictionary<string, string>();
        var fields = ApplicationFieldModes.FromResponse(camp?.FieldSettings);
        var missing = ApplicationFieldRules.MissingOfChild(fields, ApplicationWizardFields.Child(state, fields));

        if (string.IsNullOrWhiteSpace(state.FirstName))
        {
            errors["FirstName"] = "Jméno je povinné";
        }
        else if (state.FirstName.Length < 2)
        {
            errors["FirstName"] = "Jméno musí mít alespoň 2 znaky";
        }

        if (string.IsNullOrWhiteSpace(state.LastName))
        {
            errors["LastName"] = "Příjmení je povinné";
        }
        else if (state.LastName.Length < 2)
        {
            errors["LastName"] = "Příjmení musí mít alespoň 2 znaky";
        }

        if (missing.Contains(ApplicationFieldCatalog.ChildDateOfBirth))
        {
            errors["DateOfBirth"] = "Datum narození je povinné";
        }
        else if (!fields.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth) && ApplicationWizardFields.DateOfBirth(state, fields) is { } dateOfBirth)
        {
            if (dateOfBirth >= today)
            {
                errors["DateOfBirth"] = "Datum narození musí být v minulosti";
            }
            else if (camp is not null)
            {
                var age = AgeAt(dateOfBirth, DateOnly.FromDateTime(camp.StartDate));
                var eventGenitive = EventTypeLabelService.GetName(camp.EventType, CzechCase.Genitive);

                if (camp.MinAge.HasValue && age < camp.MinAge.Value)
                {
                    errors["DateOfBirth"] = $"Dítě nesplňuje minimální věk {eventGenitive} ({CzechPlural.Years(camp.MinAge.Value)})";
                }
                else if (camp.MaxAge.HasValue && age > camp.MaxAge.Value)
                {
                    errors["DateOfBirth"] = $"Dítě překračuje maximální věk {eventGenitive} ({CzechPlural.Years(camp.MaxAge.Value)})";
                }
            }
        }

        if (missing.Contains(ApplicationFieldCatalog.ChildGender))
        {
            errors["Gender"] = "Pohlaví je povinné";
        }

        if (missing.Contains(ApplicationFieldCatalog.ChildNationality))
        {
            errors["Nationality"] = "Státní občanství je povinné";
        }

        if (missing.Contains(ApplicationFieldCatalog.ChildBirthNumber))
        {
            errors["BirthNumber"] = "Rodné číslo je povinné pro české státní občanství";
        }
        else if (!fields.IsHidden(ApplicationFieldCatalog.ChildBirthNumber) && !string.IsNullOrWhiteSpace(state.BirthNumber))
        {
            if (ApplicationFieldRules.IsCzech(ApplicationWizardFields.Nationality(state, fields)) && BirthNumberError(state.BirthNumber) is { } birthNumberError)
            {
                errors["BirthNumber"] = birthNumberError;
            }
            else if (state.BirthNumber.Trim().Length > 20)
            {
                errors["BirthNumber"] = "Rodné číslo může mít maximálně 20 znaků";
            }
        }

        if (missing.Contains(ApplicationFieldCatalog.ChildInsurance) && state.HealthInsuranceCompanyOther is null)
        {
            errors["HealthInsuranceCompanyId"] = "Zdravotní pojišťovna je povinná";
        }

        if (!fields.IsHidden(ApplicationFieldCatalog.ChildInsurance) && state.HealthInsuranceCompanyOther is { } otherInsurance)
        {
            if (string.IsNullOrWhiteSpace(otherInsurance))
            {
                errors["HealthInsuranceCompanyOther"] = "Název pojišťovny je povinný";
            }
            else if (otherInsurance.Length > 100)
            {
                errors["HealthInsuranceCompanyOther"] = "Název pojišťovny může mít maximálně 100 znaků";
            }
        }

        if (missing.Contains(ApplicationFieldCatalog.ChildHealthRestrictions))
        {
            errors["HealthRestrictions"] = "Zdravotní omezení je povinné. Když dítě žádné nemá, napište to";
        }
        else if (!fields.IsHidden(ApplicationFieldCatalog.ChildHealthRestrictions) && state.HealthRestrictions?.Length > 1000)
        {
            errors["HealthRestrictions"] = "Zdravotní omezení může mít maximálně 1000 znaků";
        }

        return errors;
    }

    /// <summary>The problem of a birth number as the child step shows it; null when the number is valid.</summary>
    // The rules are the server's (BirthNumber in Shared), so a number the form accepts is not refused by the API (P7).
    public static string? BirthNumberError(string birthNumber)
        => BirthNumber.Check(birthNumber.Replace(" ", string.Empty)) switch
        {
            BirthNumberProblem.None => null,
            BirthNumberProblem.Month => "Rodné číslo obsahuje neplatný měsíc",
            BirthNumberProblem.Day => "Rodné číslo obsahuje neplatný den",
            BirthNumberProblem.Checksum => "Rodné číslo nemá platný kontrolní součet (není dělitelné 11)",
            _ => "Rodné číslo má neplatný formát"
        };

    /// <summary>The date of birth encoded in a valid birth number, or null (shared rules, <see cref="BirthNumber"/>).</summary>
    public static DateOnly? DateOfBirthFromBirthNumber(string birthNumber)
    {
        var normalized = birthNumber.Replace(" ", string.Empty);
        return BirthNumber.Check(normalized) == BirthNumberProblem.None ? BirthNumber.DateOfBirth(normalized) : null;
    }

    /// <summary>The age in whole years on a day (the camp's start).</summary>
    public static int AgeAt(DateOnly dateOfBirth, DateOnly referenceDate)
        => Age.At(dateOfBirth, referenceDate);

    /// <summary>Step „Zákonní zástupci“: the first guardian as the camp asks for them, the second one when the camp requires them or the parent added them.</summary>
    public static Dictionary<string, string> ValidateGuardians(ApplicationWizardState state, ApplicationFieldModes fields)
    {
        var errors = new Dictionary<string, string>();

        if (fields.HasPrimaryGuardian)
        {
            var missing = ApplicationFieldRules.MissingOfPrimaryGuardian(fields, ApplicationWizardFields.PrimaryGuardian(state));
            var hasName = !fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianName);
            ValidateGuardian(
                ApplicationWizardFields.PrimaryGuardian(state) with
                {
                    FirstName = hasName ? state.PrimaryGuardianFirstName : null,
                    LastName = hasName ? state.PrimaryGuardianLastName : null,
                    Phone = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianPhone) ? null : state.PrimaryGuardianPhone,
                    Address = fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianAddress) ? null : state.PrimaryGuardianAddress
                },
                needsName: missing.Contains(ApplicationFieldCatalog.PrimaryGuardianName),
                needsRelationship: missing.Contains(ApplicationFieldCatalog.PrimaryGuardianRelationship),
                needsEmail: fields.IsRequired(ApplicationFieldCatalog.PrimaryGuardian),
                needsPhone: missing.Contains(ApplicationFieldCatalog.PrimaryGuardianPhone),
                needsAddress: missing.Contains(ApplicationFieldCatalog.PrimaryGuardianAddress),
                fieldPrefix: "PrimaryGuardian",
                errors);

            // A required guardian none of whose fields is required: any of them will do, so the first one on the page says it.
            if (missing.Contains(ApplicationFieldCatalog.PrimaryGuardian))
            {
                errors[FirstFieldOfPrimaryGuardian(fields)] = "Vyplňte o zástupci aspoň jeden údaj";
            }
        }

        if (ApplicationWizardFields.FillsSecondaryGuardian(state, fields))
        {
            // Stricter than the API where the second guardian is optional: one the parent added has a name and a relationship.
            var missing = ApplicationFieldRules.MissingOfSecondaryGuardian(fields, ApplicationWizardFields.SecondaryGuardian(state));
            ValidateGuardian(
                ApplicationWizardFields.SecondaryGuardian(state) with
                {
                    Phone = fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardianPhone) ? null : state.SecondaryGuardianPhone,
                    Email = fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardianEmail) ? null : state.SecondaryGuardianEmail,
                    Address = fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardianAddress) ? null : state.SecondaryGuardianAddress
                },
                needsName: true,
                needsRelationship: true,
                needsEmail: fields.IsRequired(ApplicationFieldCatalog.SecondaryGuardianEmail),
                needsPhone: fields.IsRequired(ApplicationFieldCatalog.SecondaryGuardianPhone),
                needsAddress: fields.IsRequired(ApplicationFieldCatalog.SecondaryGuardianAddress),
                fieldPrefix: "SecondaryGuardian",
                errors);
        }

        return errors;
    }

    private static string FirstFieldOfPrimaryGuardian(ApplicationFieldModes fields) =>
        !fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianName) ? "PrimaryGuardianFirstName"
        : !fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianRelationship) ? "PrimaryGuardianRelationship"
        : !fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianPhone) ? "PrimaryGuardianPhone"
        : "PrimaryGuardianAddress";

    private static void ValidateGuardian(
        GuardianFieldValues guardian,
        bool needsName,
        bool needsRelationship,
        bool needsEmail,
        bool needsPhone,
        bool needsAddress,
        string fieldPrefix,
        Dictionary<string, string> errors)
    {
        if (string.IsNullOrWhiteSpace(guardian.FirstName))
        {
            if (needsName)
            {
                errors[$"{fieldPrefix}FirstName"] = "Jméno je povinné";
            }
        }
        else if (guardian.FirstName.Length < 2)
        {
            errors[$"{fieldPrefix}FirstName"] = "Jméno musí mít alespoň 2 znaky";
        }
        else if (guardian.FirstName.Length > 50)
        {
            errors[$"{fieldPrefix}FirstName"] = "Jméno může mít maximálně 50 znaků";
        }

        if (string.IsNullOrWhiteSpace(guardian.LastName))
        {
            if (needsName)
            {
                errors[$"{fieldPrefix}LastName"] = "Příjmení je povinné";
            }
        }
        else if (guardian.LastName.Length < 2)
        {
            errors[$"{fieldPrefix}LastName"] = "Příjmení musí mít alespoň 2 znaky";
        }
        else if (guardian.LastName.Length > 50)
        {
            errors[$"{fieldPrefix}LastName"] = "Příjmení může mít maximálně 50 znaků";
        }

        if (needsRelationship && !guardian.Relationship.HasValue)
        {
            errors[$"{fieldPrefix}Relationship"] = "Vztah k dítěti je povinný";
        }

        if (string.IsNullOrWhiteSpace(guardian.Email))
        {
            if (needsEmail)
            {
                errors[$"{fieldPrefix}Email"] = "E-mail je povinný";
            }
        }
        else if (!ContactRules.IsValidEmail(guardian.Email))
        {
            errors[$"{fieldPrefix}Email"] = "E-mail nemá platný formát";
        }

        if (string.IsNullOrWhiteSpace(guardian.Phone))
        {
            if (needsPhone)
            {
                errors[$"{fieldPrefix}Phone"] = "Telefon je povinný";
            }
        }
        else if (PhoneError(guardian.Phone) is { } phoneError)
        {
            errors[$"{fieldPrefix}Phone"] = phoneError;
        }

        if (string.IsNullOrWhiteSpace(guardian.Address))
        {
            if (needsAddress)
            {
                errors[$"{fieldPrefix}Address"] = "Adresa je povinná";
            }
        }
        else if (guardian.Address.Length > 200)
        {
            errors[$"{fieldPrefix}Address"] = "Adresa může mít maximálně 200 znaků";
        }
    }

    // The rules are the server's (ContactRules in Shared), so a phone the form accepts is not refused by the API (A4).
    private static string? PhoneError(string phone)
        => ContactRules.CheckPhone(phone.Trim()) switch
        {
            PhoneNumberProblem.None => null,
            PhoneNumberProblem.InvalidCharacters => "Telefonní číslo obsahuje neplatné znaky",
            PhoneNumberProblem.TooShort => "Telefonní číslo je příliš krátké",
            PhoneNumberProblem.TooLong => "Telefonní číslo je příliš dlouhé",
            _ => "Telefon bez předvolby musí mít 9 číslic"
        };

    /// <summary>The error of a consent box whose label is the organizer's own text.</summary>
    public const string ConfirmThisConsent = "Pro pokračování potvrďte tento souhlas";

    public const string ConsentTextsMissing = "Pořadatel zatím nevyplnil texty souhlasů, přihlášku proto nelze odeslat.";

    /// <summary>The box confirming the organizer's privacy policy: shown with the policy and the organizer's text of the confirmation.</summary>
    public static bool ShowsPrivacyPolicyConsent(ApplicationWizardState state)
        => !string.IsNullOrWhiteSpace(state.OrganizerPrivacyPolicyContent) && state.PrivacyPolicyConsentText is not null;

    /// <summary>Step „Souhlasy“.</summary>
    public static Dictionary<string, string> ValidateConsents(ApplicationWizardState state, CampDetailResponse? camp)
    {
        var errors = new Dictionary<string, string>();

        // The boxes carry the organizer's own wording (Tabormat ships none); without it the application cannot be sent.
        if (state.DataProcessingText is null)
        {
            errors["ConsentTexts"] = ConsentTextsMissing;
        }
        else if (!state.DataProcessingConsent)
        {
            errors["DataProcessingConsent"] = ConfirmThisConsent;
        }

        if (ShowsCampTermsConsent(camp) && !state.CampTermsConsent)
        {
            var eventGenitive = EventTypeLabelService.GetName(camp?.EventType ?? EventType.Camp, CzechCase.Genitive);
            errors["CampTermsConsent"] = $"Pro pokračování musíte souhlasit s podmínkami {eventGenitive}";
        }

        if (ShowsPrivacyPolicyConsent(state) && !state.OrganizerPrivacyPolicyConsent)
        {
            errors["OrganizerPrivacyPolicyConsent"] = ConfirmThisConsent;
        }

        var fields = ApplicationFieldModes.FromResponse(camp?.FieldSettings);
        if (fields.IsRequired(ApplicationFieldCatalog.ParentNote) && string.IsNullOrWhiteSpace(state.ParentNote))
        {
            errors["ParentNote"] = "Poznámka rodiče je povinná";
        }
        else if (!fields.IsHidden(ApplicationFieldCatalog.ParentNote) && state.ParentNote?.Length > 1000)
        {
            errors["ParentNote"] = "Poznámka rodiče může mít maximálně 1000 znaků";
        }

        return errors;
    }

    /// <summary>
    /// Step „Dokumenty“: the documents the organizer requires before submission are uploaded; one the organizer rejected
    /// (completion of a submitted application, B-056) counts as missing, as on the server.
    /// </summary>
    public static Dictionary<string, string> ValidateDocuments(
        ApplicationWizardState state,
        IEnumerable<RequiredDocumentResponse> requiredDocuments)
    {
        var errors = new Dictionary<string, string>();

        foreach (var doc in requiredDocuments.Where(d => d.SubmissionRequired))
        {
            if (!state.UploadedDocuments.TryGetValue(doc.Id, out var uploaded))
            {
                errors[$"Document_{doc.Id}"] = $"Dokument „{doc.Name}“ je povinný pro odeslání přihlášky.";
            }
            else if (uploaded.IsRejected)
            {
                errors[$"Document_{doc.Id}"] = $"Dokument „{doc.Name}“ pořadatel zamítl, nahrajte ho znovu.";
            }
        }

        return errors;
    }

    /// <summary>Step „Doplňující údaje“: the organizer's rules of each field.</summary>
    /// <param name="uploadErrors">Why a picked file could not be read, by custom field; shown as that field's error.</param>
    public static Dictionary<string, string> ValidateCustomFields(
        ApplicationWizardState state,
        IEnumerable<CustomFieldResponse> customFields,
        IReadOnlyDictionary<Guid, string> uploadErrors)
    {
        var errors = new Dictionary<string, string>();

        foreach (var customField in customFields)
        {
            var fieldKey = ApplicationWizardCustomFields.ValidationKey(customField.Id);
            state.CustomFieldValues.TryGetValue(customField.Id, out var fieldValue);

            switch (customField.FieldType)
            {
                case CustomFieldType.ShortText:
                case CustomFieldType.LongText:
                {
                    var textValue = fieldValue?.StringValue?.Trim();
                    if (string.IsNullOrWhiteSpace(textValue))
                    {
                        if (customField.IsRequired)
                        {
                            errors[fieldKey] = $"Pole „{customField.Label}“ je povinné";
                        }

                        continue;
                    }

                    if (customField.ValidationMinLength.HasValue &&
                        textValue.Length < customField.ValidationMinLength.Value)
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ musí mít alespoň {PluralForms.Characters(customField.ValidationMinLength.Value)}";
                        continue;
                    }

                    if (customField.ValidationMaxLength.HasValue &&
                        textValue.Length > customField.ValidationMaxLength.Value)
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ může mít maximálně {PluralForms.Characters(customField.ValidationMaxLength.Value)}";
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(customField.ValidationRegex))
                    {
                        try
                        {
                            if (!Regex.IsMatch(textValue, customField.ValidationRegex))
                            {
                                errors[fieldKey] = $"Pole „{customField.Label}“ má neplatný formát";
                            }
                        }
                        catch (ArgumentException)
                        {
                            // Ignore invalid regex definitions from API to keep form usable.
                        }
                    }

                    break;
                }

                case CustomFieldType.Number:
                {
                    if (fieldValue?.NumberValue is null)
                    {
                        if (customField.IsRequired)
                        {
                            errors[fieldKey] = $"Pole „{customField.Label}“ je povinné";
                        }

                        continue;
                    }

                    var numberValue = fieldValue.NumberValue.Value;
                    if (customField.ValidationMinValue.HasValue &&
                        numberValue < customField.ValidationMinValue.Value)
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ musí být alespoň {CzechFormat.Number(customField.ValidationMinValue.Value)}";
                        continue;
                    }

                    if (customField.ValidationMaxValue.HasValue &&
                        numberValue > customField.ValidationMaxValue.Value)
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ může být maximálně {CzechFormat.Number(customField.ValidationMaxValue.Value)}";
                    }

                    break;
                }

                case CustomFieldType.Date:
                {
                    if (fieldValue?.DateValue is null)
                    {
                        if (customField.IsRequired)
                        {
                            errors[fieldKey] = $"Pole „{customField.Label}“ je povinné";
                        }

                        continue;
                    }

                    var dateValue = fieldValue.DateValue.Value;
                    if (customField.ValidationMinDate.HasValue)
                    {
                        var minDate = DateOnly.FromDateTime(customField.ValidationMinDate.Value.Date);
                        if (dateValue < minDate)
                        {
                            errors[fieldKey] = $"Pole „{customField.Label}“ musí být od {minDate:dd.MM.yyyy}";
                            continue;
                        }
                    }

                    if (customField.ValidationMaxDate.HasValue)
                    {
                        var maxDate = DateOnly.FromDateTime(customField.ValidationMaxDate.Value.Date);
                        if (dateValue > maxDate)
                        {
                            errors[fieldKey] = $"Pole „{customField.Label}“ musí být do {maxDate:dd.MM.yyyy}";
                        }
                    }

                    break;
                }

                case CustomFieldType.Select:
                {
                    var selectedValue = fieldValue?.StringValue;
                    if (string.IsNullOrWhiteSpace(selectedValue))
                    {
                        if (customField.IsRequired)
                        {
                            errors[fieldKey] = $"Pole „{customField.Label}“ je povinné";
                        }

                        continue;
                    }

                    var allowedOptions = ApplicationWizardCustomFields.Options(customField)
                        .Select(ApplicationWizardCustomFields.OptionValue)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (allowedOptions.Count > 0 && !allowedOptions.Contains(selectedValue))
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ obsahuje neplatnou hodnotu";
                    }

                    break;
                }

                case CustomFieldType.MultiSelect:
                {
                    var selectedValues = fieldValue?.MultiSelectValues?
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray() ?? Array.Empty<string>();

                    if (selectedValues.Length == 0)
                    {
                        if (customField.IsRequired)
                        {
                            errors[fieldKey] = $"Pole „{customField.Label}“ je povinné";
                        }

                        continue;
                    }

                    var allowedOptions = ApplicationWizardCustomFields.Options(customField)
                        .Select(ApplicationWizardCustomFields.OptionValue)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (selectedValues.Any(value => !allowedOptions.Contains(value)))
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ obsahuje neplatnou hodnotu";
                        continue;
                    }

                    if (customField.ValidationMaxSelectCount.HasValue &&
                        selectedValues.Length > customField.ValidationMaxSelectCount.Value)
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ může mít maximálně {CzechPlural.Format(customField.ValidationMaxSelectCount.Value, "vybranou možnost", "vybrané možnosti", "vybraných možností")}";
                    }

                    break;
                }

                case CustomFieldType.Checkbox:
                {
                    var boolValue = fieldValue?.BoolValue ?? false;
                    if (customField.IsRequired && !boolValue)
                    {
                        errors[fieldKey] = $"Pole „{customField.Label}“ musíte potvrdit";
                    }

                    break;
                }

                case CustomFieldType.File:
                {
                    var fileName = fieldValue?.FileName;
                    if (string.IsNullOrWhiteSpace(fileName))
                    {
                        if (customField.IsRequired)
                        {
                            errors[fieldKey] = $"Nahrajte soubor pro pole „{customField.Label}“";
                        }

                        continue;
                    }

                    var acceptedTypes = ApplicationWizardCustomFields.AcceptedFileTypes(customField);
                    if (acceptedTypes.Length > 0)
                    {
                        var extension = Path.GetExtension(fileName).Trim().TrimStart('.').ToUpperInvariant();
                        var allowed = acceptedTypes
                            .Select(type => type.TrimStart('.').ToUpperInvariant())
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);

                        if (!string.IsNullOrEmpty(extension) && !allowed.Contains(extension))
                        {
                            errors[fieldKey] = $"Soubor v poli „{customField.Label}“ má nepodporovaný typ";
                        }
                    }

                    break;
                }
            }
        }

        foreach (var uploadError in uploadErrors)
        {
            errors[ApplicationWizardCustomFields.ValidationKey(uploadError.Key)] = uploadError.Value;
        }

        return errors;
    }
}
