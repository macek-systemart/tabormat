namespace Tabormat.Frontend.Services;

/// <summary>
/// Czech descriptions of the e-mail template merge variables (the names themselves are the technical
/// <c>{{camelCase}}</c> keys the server substitutes). An unknown variable falls back to its key.
/// </summary>
public static class EmailTemplateVariables
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["amount"] = "Částka",
        ["applicationUrl"] = "Odkaz na přihlášku (pořadatel)",
        ["body"] = "Text zprávy",
        ["campEndDate"] = "Datum ukončení",
        ["campParentInfo"] = "Informace pro rodiče (text z karty akce)",
        ["campName"] = "Název akce",
        ["campStartDate"] = "Datum zahájení",
        ["campTerm"] = "Termín akce",
        ["cancelReason"] = "Důvod zrušení",
        ["childName"] = "Jméno dítěte",
        ["childSurname"] = "Příjmení dítěte",
        ["completionMessage"] = "Zpráva k doplnění",
        ["currency"] = "Měna",
        ["documentName"] = "Název dokumentu",
        ["dueDate"] = "Datum splatnosti",
        ["email"] = "E-mail",
        ["guardianName"] = "Jméno zástupce",
        ["invoiceNumber"] = "Číslo faktury",
        ["missingItems"] = "Seznam toho, co rodiči chybí (u každého jeho vlastní)",
        ["invoiceUrl"] = "Odkaz na fakturu",
        ["organizerEmail"] = "E-mail pořadatele",
        ["organizerName"] = "Název pořadatele",
        ["organizerPhone"] = "Telefon pořadatele",
        ["paidAt"] = "Datum úhrady",
        ["parentApplicationUrl"] = "Odkaz na přihlášku (rodič)",
        ["paymentMethod"] = "Způsob platby",
        ["offerValidUntil"] = "Nabídka místa platí do",
        ["paymentNote"] = "Informace o platbě (u akce zdarma, že se neplatí)",
        ["refundReason"] = "Důvod vrácení platby",
        ["rejectionReason"] = "Důvod zamítnutí",
        ["resetLink"] = "Odkaz pro obnovení hesla",
        ["signature"] = "Podpis pořadatele (kontakty a blok akce)",
        ["subject"] = "Předmět",
        ["waitlistPosition"] = "Pořadí na čekací listině",
    };

    public static string Label(string variable) => Labels.TryGetValue(variable, out var label) ? label : variable;
}
