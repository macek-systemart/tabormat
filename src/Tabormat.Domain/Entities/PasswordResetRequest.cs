namespace Tabormat.Domain.Entities;

/// <summary>
/// Žádost o reset hesla (forgot-password), uložená trvale ještě v rámci požadavku, ať e-mail patří existujícímu účtu,
/// nebo ne. Token a e-mail s odkazem vytvoří na pozadí <c>PasswordResetRequestProcessor</c>, jen pro existující účet;
/// žádost tak nezmizí při restartu ani nasazení. Zpracované a prošlé žádosti maže denní retence.
/// </summary>
public class PasswordResetRequest
{
    public Guid Id { get; set; }

    /// <summary>E-mail tak, jak ho uživatel zadal (dohledá se stejně jako při přihlášení).</summary>
    public string Email { get; set; } = string.Empty;

    public DateTime RequestedAt { get; set; }

    /// <summary>Počet neúspěšných pokusů o zpracování.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Nejdřívější čas dalšího pokusu o zpracování (UTC).</summary>
    public DateTime NextAttemptAt { get; set; }

    /// <summary>Kdy byla žádost vyřízena (nebo kdy to zpracování vzdalo); null = čeká.</summary>
    public DateTime? ProcessedAt { get; set; }
}
