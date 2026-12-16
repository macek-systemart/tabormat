using Tabormat.Shared.Enums;

namespace Tabormat.Shared;

/// <summary>
/// Czech labels of the enums shown to people (D-055): one word per value for the UI, PDFs, e-mails, exports and API
/// messages, so a change of the terminology or a new value is one edit. A missing or undefined value gives null and each
/// caller keeps its own placeholder („—“, „“, the raw value …).
/// </summary>
public static class CzechLabels
{
    public static string? ForGender(Gender? gender) => gender switch
    {
        Gender.Male => "Chlapec",
        Gender.Female => "Dívka",
        Gender.Other => "Jiné",
        _ => null
    };

    public static string? ForRelationship(Relationship? relationship) => relationship switch
    {
        Relationship.Mother => "Matka",
        Relationship.Father => "Otec",
        Relationship.Guardian => "Zákonný zástupce",
        Relationship.Other => "Jiné",
        _ => null
    };

    /// <summary>The type of a custom question, as the organizer picks and reads it.</summary>
    public static string? ForCustomFieldType(CustomFieldType? fieldType) => fieldType switch
    {
        CustomFieldType.ShortText => "Krátký text",
        CustomFieldType.LongText => "Dlouhý text",
        CustomFieldType.Number => "Číslo",
        CustomFieldType.Date => "Datum",
        CustomFieldType.Select => "Výběr (jeden)",
        CustomFieldType.MultiSelect => "Výběr (více)",
        CustomFieldType.Checkbox => "Zaškrtávací pole",
        CustomFieldType.File => "Soubor",
        _ => null
    };

    /// <summary>The word of the application status badge, the status filters, the parent's detail, exports and messages.</summary>
    public static string? ForApplicationStatus(ApplicationStatus? status) => status switch
    {
        ApplicationStatus.New => "Nová",
        ApplicationStatus.PendingCompletion => "Čeká na doplnění",
        ApplicationStatus.Approved => "Schváleno",
        ApplicationStatus.Rejected => "Zamítnuto",
        ApplicationStatus.Cancelled => "Zrušeno",
        ApplicationStatus.Waitlisted => "Náhradník",
        _ => null
    };

    /// <summary>A substitute with its place in the line (D-128), "Náhradník — pořadí 3": the badge, the parent's list and detail. Without a known place just the status word.</summary>
    public static string ForWaitlisted(int? position) =>
        position is { } place ? $"{ForApplicationStatus(ApplicationStatus.Waitlisted)} — pořadí {place}" : ForApplicationStatus(ApplicationStatus.Waitlisted)!;

    /// <summary>The word of the state of an offered place (D-129): the waitlist of the organizer and the offer the parent reads.</summary>
    public static string? ForWaitlistOfferStatus(WaitlistOfferStatus? status) => status switch
    {
        WaitlistOfferStatus.Pending => "Čeká na odpověď",
        WaitlistOfferStatus.Accepted => "Přijato",
        WaitlistOfferStatus.Declined => "Odmítnuto",
        WaitlistOfferStatus.Expired => "Vypršelo",
        WaitlistOfferStatus.Cancelled => "Zrušeno",
        _ => null
    };

    /// <summary>The word of the invoice status badge and filters, also in the participant exports.</summary>
    public static string? ForInvoiceStatus(InvoiceStatus? status) => status switch
    {
        InvoiceStatus.Draft => "Koncept",
        InvoiceStatus.Issued => "Vystaveno",
        InvoiceStatus.Sent => "Odesláno",
        InvoiceStatus.Paid => "Uhrazeno",
        // D-053; neuter like the rest of the series ("Uhrazeno", "Odesláno"), not "uhrazena" as D-053 words it.
        InvoiceStatus.PartiallyPaid => "Částečně uhrazeno",
        InvoiceStatus.Overdue => "Po splatnosti",
        InvoiceStatus.Cancelled => "Stornováno",
        _ => null
    };
}
