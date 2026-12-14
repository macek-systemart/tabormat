namespace Tabormat.Shared;

/// <summary>
/// The quick replies the platform suggests to an organizer (D-125, from the analysis of what organizers write most often): the receipt of a certificate, a payment received, what is missing,
/// the information for the start and the confirmation of an application. They are not created for the organizer: the settings offer them with "Přidat", so nothing is in his list that he did not
/// choose, and the texts can change here without touching what he already has. The signature is not part of them; it is appended the way it always is.
/// </summary>
public static class ReplySnippetDefaults
{
    public sealed record Suggestion(string Key, string Name, string Body);

    /// <summary>The key of the reply the readiness table offers for "Urgovat vybrané".</summary>
    public const string MissingItemsKey = "missing-items";

    public static readonly IReadOnlyList<Suggestion> All =
    [
        new("application-received", "Potvrzení přijetí přihlášky",
            "Dobrý den,\n\npřihlášku {{childName}} na {{campName}} ({{campTerm}}) jsme přijali a zpracujeme ji. O dalším postupu vás budeme informovat.\n\nStav přihlášky můžete sledovat zde: {{applicationUrl}}"),
        new("document-received", "Posudek přijat",
            "Dobrý den,\n\nposudek pro {{childName}} jsme v pořádku přijali, děkujeme. Nic dalšího k němu už není potřeba."),
        new("payment-received", "Platba přijata",
            "Dobrý den,\n\nplatbu za {{childName}} ({{campName}}) jsme obdrželi, děkujeme. Doklad najdete v přihlášce: {{applicationUrl}}"),
        new(MissingItemsKey, "Co chybí",
            "Dobrý den, {{guardianName}},\n\nu přihlášky {{childName}} na {{campName}} nám ještě chybí:\n\n{{missingItems}}\n\nDoplnit to můžete přímo v přihlášce: {{applicationUrl}}\n\nDěkujeme."),
        new("departure-info", "Informace k nástupu",
            "Dobrý den,\n\n{{campName}} začíná {{campTerm}}. Všechny informace k nástupu najdete v přihlášce {{childName}}: {{applicationUrl}}\n\nPokud si nejste čímkoli jistí, odpovězte na tento e-mail."),
    ];

    /// <summary>The subject the reminder of the readiness table starts with.</summary>
    public const string MissingItemsSubject = "Co ještě chybí u přihlášky: {{childName}}";
}
