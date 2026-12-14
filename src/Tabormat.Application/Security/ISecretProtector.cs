namespace Tabormat.Application.Security;

/// <summary>Encrypts and decrypts the passwords of an organizer's own mail servers (D-095).</summary>
public interface ISecretProtector
{
    /// <summary>False without <c>MailSecrets:Key</c>: the feature is off and both methods throw <see cref="SecretProtectionException"/>.</summary>
    bool IsConfigured { get; }

    /// <summary>Encrypts with the current key. Never returns the same text twice for the same secret (random nonce).</summary>
    /// <exception cref="SecretProtectionException">There is no key.</exception>
    string Encrypt(string plaintext);

    /// <summary>Decrypts text written by <see cref="Encrypt"/> with the current or a previous key.</summary>
    /// <exception cref="SecretProtectionException">Not configured, not in the format, a key that is gone, or damaged text.</exception>
    string Decrypt(string ciphertext);
}
