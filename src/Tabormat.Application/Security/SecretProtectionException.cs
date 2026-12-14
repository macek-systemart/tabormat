namespace Tabormat.Application.Security;

/// <summary>Why a secret could not be encrypted or decrypted; the caller decides what the user or the log hears.</summary>
public enum SecretProtectionFailure
{
    /// <summary>There is no <c>MailSecrets:Key</c>.</summary>
    NotConfigured,

    /// <summary>A configured key is not 32 bytes of base64.</summary>
    InvalidKey,

    /// <summary>The text is not in the format <see cref="SecretProtector"/> writes.</summary>
    MalformedCiphertext,

    /// <summary>The text names a key that is neither the current nor a previous one (the key was removed or it is another instance's).</summary>
    UnknownKey,

    /// <summary>The key is known but the text does not authenticate: it was changed or damaged.</summary>
    AuthenticationFailed
}

/// <summary>
/// A secret that cannot be protected or unprotected. The message is fixed text per <see cref="Failure"/>: it never holds the
/// secret, the ciphertext or a key, so the exception is safe to log and to hand to the caller.
/// </summary>
public sealed class SecretProtectionException(SecretProtectionFailure failure) : Exception(MessageFor(failure))
{
    public SecretProtectionFailure Failure { get; } = failure;

    private static string MessageFor(SecretProtectionFailure failure) => failure switch
    {
        SecretProtectionFailure.NotConfigured => "The secret key (MailSecrets:Key) is not configured.",
        SecretProtectionFailure.InvalidKey => "A secret key (MailSecrets) is not 32 bytes of base64.",
        SecretProtectionFailure.MalformedCiphertext => "The protected secret is not in a supported format.",
        SecretProtectionFailure.UnknownKey => "The protected secret was encrypted with a key that is not configured.",
        SecretProtectionFailure.AuthenticationFailed => "The protected secret is damaged or was encrypted with another key.",
        _ => "The secret cannot be processed."
    };
}
