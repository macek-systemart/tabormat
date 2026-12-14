using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

public interface IEmailQueueService
{
    /// <summary>
    /// Zařadí e-mail k odeslání. <c>true</c> = zpráva je trvale uložena (outbox v hlavní DB) a dispatcher ji
    /// odešle SMTP serverem, i když je ten právě nedostupný (zpráva čeká a pokusy se opakují); <c>false</c> = zpráva se
    /// nezařadila (např. adresa bez příjemce). Chyba databáze se propaguje jako výjimka.
    /// </summary>
    Task<bool> PublishEmailAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
