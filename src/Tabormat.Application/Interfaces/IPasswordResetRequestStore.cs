namespace Tabormat.Application.Interfaces;

/// <summary>
/// Trvalé úložiště žádostí o reset hesla (forgot-password). Endpoint žádost jen uloží a odpoví; token a e-mail
/// s odkazem vytvoří zpracování na pozadí, jen pro existující účet. Práce v požadavku (jeden zápis) je tak stejná pro
/// existující i neexistující e-mail a doba odpovědi existenci účtu neprozradí.
/// </summary>
public interface IPasswordResetRequestStore
{
    /// <summary>
    /// Uloží žádost do DB a probudí zpracování. Když žádost uložit nejde, vyhodí výjimku: endpoint pak nesmí potvrdit,
    /// že odkaz odeslal.
    /// </summary>
    Task AddAsync(string email, CancellationToken cancellationToken = default);
}
