using System.Text.Json.Serialization;

namespace Tabormat.Api.Mcp;

/// <summary>Why an application is rejected: a choice, not a sentence the assistant writes (D-120, third correction round).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpRejectionReason>))]
public enum McpRejectionReason
{
    CapacityFull,
    AgeOutOfRange,
    NotEligible,
    DuplicateApplication,
    Other,
}

/// <summary>What the parent is asked to complete in an application: a choice, not a sentence the assistant writes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpCompletionRequest>))]
public enum McpCompletionRequest
{
    ChildData,
    GuardianData,
    Documents,
    Consents,
    Other,
}

/// <summary>Why a document of an application is rejected: a choice, not a sentence the assistant writes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpDocumentRejectionReason>))]
public enum McpDocumentRejectionReason
{
    Unreadable,
    WrongDocument,
    InvalidOrExpired,
    Incomplete,
    MissingSignature,
    Other,
}

/// <summary>Why an invoice is cancelled: a choice, not a sentence the assistant writes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpInvoiceCancelReason>))]
public enum McpInvoiceCancelReason
{
    IssuedByMistake,
    ApplicationCancelled,
    Replaced,
    Other,
}

/// <summary>Why a payment is returned: a choice, not a sentence the assistant writes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<McpRefundReason>))]
public enum McpRefundReason
{
    Overpaid,
    ApplicationCancelled,
    EventCancelled,
    Other,
}

/// <summary>
/// The texts a parent reads because an assistant decided something (D-120, third correction round): a text that an assistant writes never reaches a parent in the same call, so where the
/// parent is told a reason (a rejection, a request to complete an application, the rejection of a document, the cancelling of an invoice, the return of a payment) the assistant chooses
/// one of a short list and the server puts in the Czech sentence written here. The sentence is the same for every organizer and every assistant; what is more than one of these says,
/// the organizer writes to the parent in the app (the choice <c>Other</c> says exactly that).
/// </summary>
public static class McpFixedTexts
{
    private const string OrganizerWillWrite = "Podrobnosti vám napíše pořadatel.";

    public static string? Of(McpRejectionReason? reason) => reason switch
    {
        null => null,
        McpRejectionReason.CapacityFull => "Kapacita akce je naplněna.",
        McpRejectionReason.AgeOutOfRange => "Věk dítěte neodpovídá určení akce.",
        McpRejectionReason.NotEligible => "Dítě nesplňuje podmínky účasti na akci.",
        McpRejectionReason.DuplicateApplication => "Pro dítě už existuje jiná přihláška na tuto akci.",
        _ => OrganizerWillWrite,
    };

    public static string? Of(McpCompletionRequest? request) => request switch
    {
        null => null,
        McpCompletionRequest.ChildData => "Prosíme o doplnění nebo opravu údajů o dítěti v přihlášce.",
        McpCompletionRequest.GuardianData => "Prosíme o doplnění nebo opravu údajů o zákonných zástupcích v přihlášce.",
        McpCompletionRequest.Documents => "Prosíme o doplnění dokumentů k přihlášce.",
        McpCompletionRequest.Consents => "Prosíme o doplnění souhlasů v přihlášce.",
        _ => OrganizerWillWrite,
    };

    public static string? Of(McpDocumentRejectionReason? reason) => reason switch
    {
        null => null,
        McpDocumentRejectionReason.Unreadable => "Dokument je nečitelný, nahrajte prosím čitelný sken nebo fotografii.",
        McpDocumentRejectionReason.WrongDocument => "Nahraný soubor není požadovaný dokument.",
        McpDocumentRejectionReason.InvalidOrExpired => "Dokument je neplatný nebo prošlý.",
        McpDocumentRejectionReason.Incomplete => "Dokument je neúplný, chybí strany nebo údaje.",
        McpDocumentRejectionReason.MissingSignature => "V dokumentu chybí podpis.",
        _ => OrganizerWillWrite,
    };

    public static string? Of(McpInvoiceCancelReason? reason) => reason switch
    {
        null => null,
        McpInvoiceCancelReason.IssuedByMistake => "Faktura byla vystavena omylem.",
        McpInvoiceCancelReason.ApplicationCancelled => "Přihláška byla zrušena.",
        McpInvoiceCancelReason.Replaced => "Faktura byla nahrazena novou.",
        _ => OrganizerWillWrite,
    };

    public static string? Of(McpRefundReason? reason) => reason switch
    {
        null => null,
        McpRefundReason.Overpaid => "Platba byla vyšší než částka k úhradě.",
        McpRefundReason.ApplicationCancelled => "Přihláška byla zrušena.",
        McpRefundReason.EventCancelled => "Akce se nekoná.",
        _ => OrganizerWillWrite,
    };
}
