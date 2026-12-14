namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// Data zprávy (adresa příjemce, příloha) nejdou převést na MIME zprávu. Opakováním se to nespraví,
/// zpráva jde rovnou do DLQ. Chyby konfigurace služby (např. neplatná adresa odesílatele) tímto typem nejsou.
/// </summary>
public sealed class InvalidEmailMessageException : Exception
{
    public InvalidEmailMessageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
