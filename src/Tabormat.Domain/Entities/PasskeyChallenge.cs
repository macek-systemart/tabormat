namespace Tabormat.Domain.Entities;

/// <summary>What a passkey ceremony is for.</summary>
public enum PasskeyChallengeKind
{
    /// <summary>A signed-in parent adds a passkey to the account (<see cref="PasskeyChallenge.UserId"/>).</summary>
    Register = 1,

    /// <summary>Somebody signs in with a passkey; the passkey itself says which account.</summary>
    Assert = 2,
}

/// <summary>
/// One WebAuthn ceremony between its options and its answer: the options the browser got (with the random challenge the authenticator signs) are kept here,
/// the browser keeps only the random id of the request, of which only the SHA-256 is stored. The answer spends the row once (<see cref="ConsumedAt"/>, one
/// conditional update), within <see cref="Lifetime"/>. A registration belongs to the account as it was at its start (<see cref="UserSecurityStamp"/>): a
/// reset or a change of the password before the answer makes it worthless, so a session stolen before the owner took the account back adds no passkey.
/// </summary>
public class PasskeyChallenge
{
    /// <summary>How long the browser and the authenticator may take (also the timeout in the options).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public Guid Id { get; set; }

    /// <summary>SHA-256 of the id of the request the browser sends back, hexadecimal.</summary>
    public string IdHash { get; set; } = string.Empty;

    public PasskeyChallengeKind Kind { get; set; }

    /// <summary>The parent who adds a passkey; null for a sign-in.</summary>
    public Guid? UserId { get; set; }

    /// <summary>The security stamp of the parent at the start of a registration; the answer compares it with the stamp of the account now.</summary>
    public Guid? UserSecurityStamp { get; set; }

    /// <summary>The options as JSON, the same text the browser got; the verification of the answer reads the challenge, the RP ID and the algorithms here.</summary>
    public string OptionsJson { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>When the answer came; null until then.</summary>
    public DateTime? ConsumedAt { get; set; }
}
