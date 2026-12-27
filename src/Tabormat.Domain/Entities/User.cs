using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class User
{
    public Guid Id { get; set; }

    public string Email { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>
    /// Whether the owner of the account knows its password. False for an account that came from a sign-in with Google: its hash is of random bytes nobody
    /// knows, so a step that otherwise asks for the password asks for a fresh sign-in instead. Setting a password (with a fresh sign-in) or a reset of the
    /// password through the mailbox makes it true. Every account made before the sign-in with Google has one.
    /// </summary>
    public bool HasPassword { get; set; } = true;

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

    public string? RegistrationNotice { get; set; }
    public int? RegistrationNoticeVersion { get; set; }
    public int? RegistrationPolicyVersion { get; set; }
    public Guid? RegistrationOrganizerId { get; set; }
    public DateTime? RegistrationConfirmedAt { get; set; }

    /// <summary>Kdy byl účet smazán (anonymizován); null = aktivní účet.</summary>
    public DateTime? DeletedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
