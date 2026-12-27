using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>Allow-list for both parent views. Never serialize the entities, file paths, review notes or pickup persons.</summary>
internal static class ParentApplicationForm
{
    public static ParentApplicationFormResponse Build(PrintFormPdfData data, List<CampRequiredDocument> required,
        List<ApplicationDocument> documents, ApplicationLogistics? logistics, List<CampTransportOption> options)
    {
        var sections = new List<ParentFormSection>();
        void Section(string title, params (string Label, string? Value)[] rows)
        {
            var fields = rows.Where(r => !string.IsNullOrWhiteSpace(r.Value)).Select(r => new ParentFormField(r.Label, r.Value!)).ToList();
            if (fields.Count > 0) sections.Add(new(title, fields));
        }

        Section("Dítě",
            ("Jméno a příjmení", ApplicationContact.FullName(data.ChildFirstName, data.ChildLastName)),
            ("Datum narození", data.ChildDateOfBirth?.ToString("dd.MM.yyyy")),
            ("Pohlaví", data.ChildGender),
            ("Státní občanství", Countries.NameOf(data.ChildNationality) ?? data.ChildNationality),
            ("Rodné číslo", data.ChildBirthNumber),
            ("Zdravotní pojišťovna", data.ChildHealthInsuranceCompanyName),
            ("Zdravotní omezení", data.ChildHealthRestrictions));

        var name = ApplicationContact.FullName(data.PrimaryGuardianFirstName, data.PrimaryGuardianLastName);
        var contactOnly = name is null && data.PrimaryGuardianRelationship is null && string.IsNullOrWhiteSpace(data.PrimaryGuardianPhone)
            && string.IsNullOrWhiteSpace(data.PrimaryGuardianAddress);
        Section(contactOnly ? "Kontakt" : "Zákonný zástupce",
            ("Jméno a příjmení", name), ("Vztah k dítěti", data.PrimaryGuardianRelationship),
            ("E-mail", data.PrimaryGuardianEmail), ("Telefon", data.PrimaryGuardianPhone), ("Adresa", data.PrimaryGuardianAddress));
        if (data.HasSecondaryGuardian)
        {
            Section("Druhý zákonný zástupce",
                ("Jméno a příjmení", ApplicationContact.FullName(data.SecondaryGuardianFirstName, data.SecondaryGuardianLastName)),
                ("Vztah k dítěti", data.SecondaryGuardianRelationship), ("E-mail", data.SecondaryGuardianEmail),
                ("Telefon", data.SecondaryGuardianPhone), ("Adresa", data.SecondaryGuardianAddress));
        }

        Section("Odpovědi na otázky", data.CustomFields.Select(f => (f.Label, (string?)f.Value)).ToArray());
        if (data.ConsentSections.Count > 0)
            sections.AddRange(data.ConsentSections);
        else
            // An old draft cannot distinguish an unchecked item from a hidden one.
            Section("Souhlasy",
                ("Zpracování osobních údajů", data.DataProcessingConsent ? Consent(true, data.DataProcessingConsentAt) : null),
                ($"Podmínky {EventTypeLabelService.GetName(data.EventType, CzechCase.Genitive)}", data.CampTermsConsent ? Consent(true, data.CampTermsConsentAt) : null),
                ("Zásady ochrany osobních údajů pořadatele", data.OrganizerPrivacyPolicyConsent ? Consent(true, data.OrganizerPrivacyPolicyConsentAt, data.OrganizerPrivacyPolicyVersion) : null),
                ("Poznámka rodiče", data.ParentNote));

        var latest = documents.OrderByDescending(d => d.UploadedAt).DistinctBy(d => d.RequiredDocumentId).ToDictionary(d => d.RequiredDocumentId);
        Section("Dokumenty", required.Select(r => (r.Name, (string?)DocumentState(r, latest.GetValueOrDefault(r.Id), data.CampEndDate))).ToArray());

        var byId = ParticipantTransport.ById(options);
        var minor = SelfDepartureRules.IsMinorOn(data.ChildDateOfBirth, data.CampEndDate) == true;
        Section("Doprava a předání dítěte",
            ("Cesta tam", ParticipantTransport.Outbound(logistics, byId).Label),
            ("Cesta zpět", ParticipantTransport.Return(logistics, byId).Label),
            ("Souhlas se samostatným odjezdem", minor ? Consent(logistics?.SelfDepartureConsent == true, logistics?.SelfDepartureConsentAt, logistics?.SelfDepartureConsentVersion) : null),
            ("Dřívější vyzvednutí", logistics is null ? null : ApplicationLogisticsService.EarlyPickupSummary(logistics)));

        return new(data.CampName, data.OrganizerName, data.CampStartDate, data.CampEndDate, data.SubmittedAt, sections);
    }

    private static string Consent(bool given, DateTime? at, int? version = null) => !given ? "Ne" : "Ano"
        + (at is null ? "" : $" ({PragueTime.ToPragueTime(at.Value):dd.MM.yyyy HH:mm})")
        + (version > 0 ? $", verze {version}" : "");

    private static string DocumentState(CampRequiredDocument required, ApplicationDocument? document, DateTime endDate)
    {
        if (document is null) return "Nenahráno";
        if (document.Status == ApplicationDocumentStatus.Rejected) return "Zamítnuto";
        if (document.ValidityAcceptedAt is null && DocumentValidityRules.Evaluate(required, document.IssuedOn, endDate).IsExpired)
            return "Neplatný pro tuto akci";
        return document.Status == ApplicationDocumentStatus.Approved ? "Schváleno" : "Čeká na kontrolu";
    }
}
