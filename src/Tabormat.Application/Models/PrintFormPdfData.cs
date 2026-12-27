using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

public class PrintFormPdfData
{
    // Camp header
    public string CampName { get; set; } = string.Empty;
    /// <summary>Type of the event: the consent line names it („podmínkami tábora“, „podmínkami soustředění“, „podmínkami akce“).</summary>
    public EventType EventType { get; set; } = EventType.Camp;
    public DateTime CampStartDate { get; set; }
    public DateTime CampEndDate { get; set; }
    public string? CampLocation { get; set; }
    public string OrganizerName { get; set; } = string.Empty;
    public string? OrganizerContactEmail { get; set; }
    public string? OrganizerContactPhone { get; set; }

    // Child info
    public string ChildFirstName { get; set; } = string.Empty;
    public string ChildLastName { get; set; } = string.Empty;
    public DateTime? ChildDateOfBirth { get; set; }
    public string? ChildGender { get; set; }
    /// <summary>ISO 3166-1 alpha-2 code; the PDF prints its Czech name (<c>Tabormat.Shared.Countries</c>). Null when the event does not ask for it.</summary>
    public string? ChildNationality { get; set; } = "CZ";
    public string? ChildBirthNumber { get; set; }
    public string? ChildHealthInsuranceCompanyName { get; set; }
    public string? ChildHealthRestrictions { get; set; }

    // Primary guardian; the names are empty when the event does not ask for him, the e-mail is then the one of the account
    public string PrimaryGuardianFirstName { get; set; } = string.Empty;
    public string PrimaryGuardianLastName { get; set; } = string.Empty;
    public string? PrimaryGuardianRelationship { get; set; }
    public string PrimaryGuardianEmail { get; set; } = string.Empty;
    public string PrimaryGuardianPhone { get; set; } = string.Empty;
    public string? PrimaryGuardianAddress { get; set; }

    // Secondary guardian (optional)
    public bool HasSecondaryGuardian { get; set; }
    public string? SecondaryGuardianFirstName { get; set; }
    public string? SecondaryGuardianLastName { get; set; }
    public string? SecondaryGuardianRelationship { get; set; }
    public string? SecondaryGuardianEmail { get; set; }
    public string? SecondaryGuardianPhone { get; set; }
    public string? SecondaryGuardianAddress { get; set; }

    // Consents
    public List<ParentFormSection> ConsentSections { get; set; } = [];
    /// <summary>Optional consents not given in the latest submission: the organizer's print form adds a page to sign for each. Empty in the parent's form.</summary>
    public List<ConsentDefinition> ConsentsToSign { get; set; } = [];
    public bool DataProcessingConsent { get; set; }
    public DateTime? DataProcessingConsentAt { get; set; }
    public bool CampTermsConsent { get; set; }
    public DateTime? CampTermsConsentAt { get; set; }
    public bool OrganizerPrivacyPolicyConsent { get; set; }
    public DateTime? OrganizerPrivacyPolicyConsentAt { get; set; }
    public int OrganizerPrivacyPolicyVersion { get; set; }
    public string? ParentNote { get; set; }

    // Custom field values
    public List<PrintFormCustomFieldData> CustomFields { get; set; } = new();

    // Application metadata
    public DateTime? SubmittedAt { get; set; }
}

public class PrintFormCustomFieldData
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}
