namespace Tabormat.Application.Interfaces;

/// <summary>
/// Výmaz účtů (čl. 17 GDPR). Účet se anonymizuje na místě — řádky, na které vážou účetní doklady
/// (přihlášky s fakturami a platbami), zůstávají, osobní údaje z nich mizí.
/// </summary>
public interface IAccountDeletionService
{
    /// <summary>
    /// Rodič smaže vlastní účet; jiný účet (pořadatele, administrátora) samoobslužně smazat nejde (400). Heslo se ověřuje přes <see cref="IPasswordConfirmationService"/> (počítadla jako u přihlášení):
    /// zamčená síť nebo vyčerpaný strop účtu → 429, nesprávné heslo → 400, chybějící heslo → 400 dřív, než se ověřuje. Účet bez hesla (založený přes Google)
    /// potvrzuje čerstvým přihlášením (<paramref name="authenticatedAt"/> do 15 minut, jinak 403); heslo se u něj nečte.
    /// </summary>
    Task<(string? Error, int StatusCode)> DeleteOwnAccountAsync(
        Guid userId, string? password, DateTime? authenticatedAt, string clientNetwork, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pořadatel vymaže účet rodiče na jeho žádost (čl. 17 GDPR; rodič napíše e-mail), bez hesla rodiče. Rodič je určený e-mailem svého účtu a musí mít
    /// u pořadatele odeslanou přihlášku, jinak je odpověď 404 stejná jako pro neexistující účet. Účet se anonymizuje jako při samoobslužném smazání
    /// (rozpracované přihlášky zmizí, odeslané zůstávají pořadateli) a přihláška na neskončenou akci výmaz zastaví (409). Administrátor za pořadatele nejedná (403).
    /// S <paramref name="eraseApplicationData"/> se z odeslaných přihlášek rodiče vymažou i údaje o dítěti a rodině (dítě a zástupci anonymizovaní, dokumenty,
    /// soubory, odpovědi, logistika, žádosti o opravu, historie změn a záznamy e-mailů smazané); přihlášky, faktury a platby zůstávají.
    /// </summary>
    Task<(string? Error, int StatusCode)> EraseParentAccountAsync(
        Guid organizerId, Guid callerUserId, bool callerIsAdmin, string parentEmail, bool eraseApplicationData = false, CancellationToken cancellationToken = default);
}
