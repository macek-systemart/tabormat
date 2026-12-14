using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Application.Security;

/// <summary>
/// AES-256-GCM for the passwords of an organizer's own mail servers (D-095). Text format <c>v1.{keyId}.{nonce}.{ciphertext}.{tag}</c>
/// (the three binary parts in base64url, <c>keyId</c> = the first 8 hex characters of the SHA-256 of the key): the key id lets
/// a key rotate (the text names the key that made it) and is authenticated together with the version, so a changed header does not
/// decrypt. The format is stored in the database and in the e-mail outbox, so it never changes without a new version prefix.
/// The API encrypts the password and decrypts it when it sends through the organizer's server.
/// </summary>
public sealed class SecretProtector : ISecretProtector
{
    private const string Version = "v1";
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int MaxCiphertextLength = 4096;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly string? _currentKeyId;
    private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

    public SecretProtector(IOptions<MailSecretsSettings> options)
    {
        var settings = options.Value;
        if (!string.IsNullOrWhiteSpace(settings.Key))
        {
            _currentKeyId = AddKey(settings.Key);
        }

        // A blank entry is an unset variable (MailSecrets__PreviousKeys__0=), not a key.
        foreach (var previous in (settings.PreviousKeys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)))
        {
            AddKey(previous);
        }
    }

    public bool IsConfigured => _currentKeyId is not null;

    public string Encrypt(string plaintext)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        if (_currentKeyId is null)
        {
            throw new SecretProtectionException(SecretProtectionFailure.NotConfigured);
        }

        var plain = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagSize];

            using var aes = new AesGcm(_keys[_currentKeyId], TagSize);
            aes.Encrypt(nonce, plain, cipher, tag, Aad(_currentKeyId));

            return $"{Version}.{_currentKeyId}.{Base64Url.EncodeToString(nonce)}.{Base64Url.EncodeToString(cipher)}.{Base64Url.EncodeToString(tag)}";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public string Decrypt(string ciphertext)
    {
        if (_keys.Count == 0)
        {
            throw new SecretProtectionException(SecretProtectionFailure.NotConfigured);
        }

        var parts = ciphertext is { Length: > 0 and <= MaxCiphertextLength } ? ciphertext.Split('.') : [];
        if (parts.Length != 5 || parts[0] != Version)
        {
            throw new SecretProtectionException(SecretProtectionFailure.MalformedCiphertext);
        }

        var keyId = parts[1];
        if (!TryDecode(parts[2], NonceSize, out var nonce) || !TryDecode(parts[4], TagSize, out var tag)
            || !TryDecode(parts[3], null, out var cipher) || cipher.Length == 0)
        {
            throw new SecretProtectionException(SecretProtectionFailure.MalformedCiphertext);
        }

        if (!_keys.TryGetValue(keyId, out var key))
        {
            throw new SecretProtectionException(SecretProtectionFailure.UnknownKey);
        }

        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, Aad(keyId));
            return StrictUtf8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or DecoderFallbackException)
        {
            throw new SecretProtectionException(SecretProtectionFailure.AuthenticationFailed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>The id a ciphertext carries for <paramref name="key"/>: the first 8 hex characters of its SHA-256.</summary>
    internal static string KeyId(byte[] key) => Convert.ToHexStringLower(SHA256.HashData(key))[..8];

    internal static bool TryParseKey(string? value, out byte[] key)
    {
        key = [];
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            key = Convert.FromBase64String(text);
            return key.Length == KeySize;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private string AddKey(string value)
    {
        if (!TryParseKey(value, out var key))
        {
            throw new SecretProtectionException(SecretProtectionFailure.InvalidKey);
        }

        var id = KeyId(key);
        _keys[id] = key;
        return id;
    }

    private static byte[] Aad(string keyId) => Encoding.ASCII.GetBytes($"{Version}.{keyId}");

    private static bool TryDecode(string text, int? expectedLength, out byte[] bytes)
    {
        bytes = [];
        try
        {
            bytes = Base64Url.DecodeFromChars(text);
            return expectedLength is null || bytes.Length == expectedLength;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
