using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The options of a passkey ceremony (a registration or a sign-in) as the WebAuthn JSON the browser reads (<c>PublicKeyCredential.parse…OptionsFromJSON</c>),
/// and the id of the request the answer goes with. The options carry no personal data beyond the e-mail of the parent who registers a passkey of his own.
/// </summary>
public class PasskeyOptionsResponse
{
    public string RequestId { get; set; } = string.Empty;

    public string OptionsJson { get; set; } = string.Empty;
}

/// <summary>The answer of the authenticator to the options of a registration (<c>credential.toJSON()</c>) and the name the parent gives the passkey.</summary>
public class PasskeyRegisterRequest
{
    [Required]
    [StringLength(100)]
    public string RequestId { get; set; } = string.Empty;

    /// <summary>Optional; empty = „Přístupový klíč N“.</summary>
    [StringLength(100, ErrorMessage = "Název přístupového klíče může mít nejvýš 100 znaků.")]
    public string? Name { get; set; }

    [Required]
    [StringLength(PasskeyLimits.ResponseJsonMaxLength)]
    public string AttestationJson { get; set; } = string.Empty;
}

/// <summary>The answer of the authenticator to the options of a sign-in (<c>credential.toJSON()</c>).</summary>
public class PasskeySignInRequest
{
    [Required]
    [StringLength(100)]
    public string RequestId { get; set; } = string.Empty;

    [Required]
    [StringLength(PasskeyLimits.ResponseJsonMaxLength)]
    public string AssertionJson { get; set; } = string.Empty;
}

/// <summary>A passkey of the signed-in parent as the page Heslo a účet lists it.</summary>
public class PasskeyResponse
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime? LastUsedAt { get; set; }
}

public static class PasskeyLimits
{
    /// <summary>The longest JSON of an answer of an authenticator that is read (an RSA key and a credential id of 1023 bytes fit many times).</summary>
    public const int ResponseJsonMaxLength = 64_000;
}
