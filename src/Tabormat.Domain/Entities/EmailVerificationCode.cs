namespace Tabormat.Domain.Entities;

/// <summary>
/// Ověřovací kód poslaný e-mailem po registraci (D-059). Platí jen nejnovější kód účtu: nový kód starší odvolá. Kód
/// platí omezenou dobu a snese jen několik chybných pokusů; řádky zůstávají kvůli limitu nových kódů za hodinu a maže je
/// denní retence. Samotný kód se neukládá, jen jeho hash.
/// </summary>
public class EmailVerificationCode
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>SHA-256 (Base64) z Id účtu a kódu: kód má jen 6 číslic, proto hash nese i účet.</summary>
    public string CodeHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>
    /// Pokusy o ověření: každý se započítá před porovnáním kódu (podmíněný UPDATE), správný kód se tím zároveň spotřebuje.
    /// </summary>
    public int Attempts { get; set; }

    /// <summary>Kdy kód ověřil účet; null = nepoužitý.</summary>
    public DateTime? UsedAt { get; set; }

    /// <summary>Kdy kód nahradil novější kód (nebo ho zrušilo ověření jiným kódem); null = neodvolaný.</summary>
    public DateTime? RevokedAt { get; set; }

    public User User { get; set; } = null!;
}
