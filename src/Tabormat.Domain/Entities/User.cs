using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class User
{
    public Guid Id { get; set; }

    public string Email { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>
    /// Razítko zabezpečení: je v access tokenu (claim sstamp) a nová hodnota po změně nebo resetu hesla zneplatní
    /// všechny dosud vydané access tokeny (kontroluje ho JwtBearer OnTokenValidated).
    /// </summary>
    public Guid SecurityStamp { get; set; }

    public UserRole Role { get; set; }

    /// <summary>
    /// Kdy majitel prokázal, že e-mail účtu je jeho (kód z e-mailu po registraci nebo odkaz pro reset hesla), D-059.
    /// null = neověřený účet, který se nepřihlásí. Účty založené před D-059 ověřila migrace.
    /// </summary>
    public DateTime? EmailVerifiedAt { get; set; }

    /// <summary>Kdy byl účet smazán (anonymizován); null = aktivní účet.</summary>
    public DateTime? DeletedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
