using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public enum PasswordConfirmationResult
{
    Confirmed,
    Wrong,

    /// <summary>Příliš mnoho neúspěšných pokusů: heslo se vůbec neověřovalo (ani správné se nepřijme).</summary>
    Locked
}

/// <summary>
/// Ověření hesla přihlášeného uživatele při citlivé akci (změna hesla, výmaz účtu). Prochází stejnými počítadly jako
/// přihlášení (<see cref="Services.LoginLockout"/>), takže ukradený access token nedovolí hesla zkoušet bez limitu a
/// pokusy z této cesty se sčítají s pokusy o přihlášení.
/// </summary>
public interface IPasswordConfirmationService
{
    /// <summary>
    /// Zarezervuje pokus pro e-mail uživatele a síť klienta ještě před BCryptem (zamčená síť nebo vyčerpaný strop účtu →
    /// <see cref="PasswordConfirmationResult.Locked"/> bez ověření). Správné heslo pokus vrátí hned, ještě než volající
    /// zkontroluje cokoli dalšího, takže uživatel se správným heslem se nezamkne vlastními dalšími chybami.
    /// </summary>
    Task<PasswordConfirmationResult> ConfirmAsync(User user, string password, string clientNetwork, CancellationToken cancellationToken = default);
}
