namespace Tabormat.Domain.Entities;

/// <summary>
/// A passkey of a parent (a WebAuthn credential the authenticator keeps itself, discoverable): its id, its public key (COSE, only ES256 on P-256 or RS256) and
/// what the authenticator said about it. The private key never leaves the authenticator; the instance keeps nothing secret here. The handle of the user the
/// authenticator stores with it is the 16 bytes of <see cref="User.Id"/>, no name or e-mail. The row goes with the account (erasure) and with a reset of the
/// password through the mailbox (whoever proves the mailbox decides which keys sign in to it), like <see cref="ExternalLogin"/>.
/// </summary>
public class PasskeyCredential
{
    /// <summary>The longest name a parent gives a passkey.</summary>
    public const int NameMaxLength = 100;

    /// <summary>The longest credential id WebAuthn allows (bytes).</summary>
    public const int CredentialIdMaxLength = 1023;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>The id of the credential (<c>rawId</c>), unique in the instance: the sign-in finds the passkey by it.</summary>
    public byte[] CredentialId { get; set; } = [];

    /// <summary>The public key in COSE (CBOR), as the authenticator gave it at the registration.</summary>
    public byte[] PublicKey { get; set; } = [];

    /// <summary>The signature counter of the last sign-in; an authenticator that counts must always send a higher one (a lower one may be a clone).</summary>
    public long SignCount { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>How the browser reaches the authenticator (<c>internal</c>, <c>hybrid</c>, <c>usb</c> …), a hint for the next ceremony.</summary>
    public string[]? Transports { get; set; }

    /// <summary>The passkey may be synced to other devices of the person (WebAuthn flag BE).</summary>
    public bool IsBackupEligible { get; set; }

    /// <summary>The passkey is synced (WebAuthn flag BS) as of the last ceremony.</summary>
    public bool IsBackedUp { get; set; }

    /// <summary>The model of the authenticator, when it says it (null or zeros for most passkeys with the attestation <c>none</c>).</summary>
    public Guid? AaGuid { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? LastUsedAt { get; set; }
}
