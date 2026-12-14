using System.Security.Cryptography;

namespace Tabormat.Tests.MailSecurity;

/// <summary>
/// AES-GCM protection of the passwords of an organizer's own mail servers (D-095): the API encrypts and decrypts them.
/// </summary>
[TestFixtureSource(nameof(Adapters))]
public class SecretProtectorTests(ISecretProtectorAdapter adapter)
{
    public static IEnumerable<ISecretProtectorAdapter> Adapters() => [new ApplicationProtectorAdapter()];

    public static string KeyOf(int seed) => Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(seed * 31 + i)).ToArray());

    private static readonly string KeyA = KeyOf(1);
    private static readonly string KeyB = KeyOf(2);
    private static readonly string KeyC = KeyOf(3);

    [TestCase("heslo")]
    [TestCase("Příliš žluťoučký kůň úpěl ďábelské ódy")]
    [TestCase("p@ss w0rd with spaces & symbols %$#\"'\\")]
    [TestCase("emoji 🔑 and a very long tail ................................................................................................")]
    public void EncryptThenDecrypt_ReturnsTheSecret(string secret)
    {
        var protector = adapter.Create(KeyA);

        Assert.That(protector.Decrypt(protector.Encrypt(secret)), Is.EqualTo(secret));
    }

    [Test]
    public void Encrypt_SameSecretTwice_GivesDifferentTextsAndNeitherHoldsTheSecret()
    {
        var protector = adapter.Create(KeyA);

        var first = protector.Encrypt("heslo-pro-test");
        var second = protector.Encrypt("heslo-pro-test");

        Assert.That(first, Is.Not.EqualTo(second), "random nonce");
        Assert.That(first, Does.Not.Contain("heslo-pro-test"));
    }

    // The format is stored in the database and sits in the queue: it is v1.{keyId}.{nonce}.{ciphertext}.{tag}, base64url without padding.
    [Test]
    public void Encrypt_WritesTheVersionedFormatWithTheKeyId()
    {
        var protector = adapter.Create(KeyA);

        var text = protector.Encrypt("heslo");

        var keyId = Convert.ToHexStringLower(SHA256.HashData(Convert.FromBase64String(KeyA)))[..8];
        Assert.That(text, Does.Match($"^v1\\.{keyId}\\.[A-Za-z0-9_-]{{16}}\\.[A-Za-z0-9_-]{{7}}\\.[A-Za-z0-9_-]{{22}}$"),
            "12 B nonce = 16 chars, 5 B ciphertext = 7 chars, 16 B tag = 22 chars");
    }

    // A ciphertext written by this format once must always decrypt: stored passwords outlive releases.
    [Test]
    public void Decrypt_ATextWrittenByTheFirstVersion_StillDecrypts()
    {
        const string stored = "v1.c591c90f.KoiW-WCllAoigSAB.npVPCSkQzz4.8fl7qnVhR2bE4WJD_Nq8CQ";

        Assert.That(adapter.Create(KeyA).Decrypt(stored), Is.EqualTo("Heslo-1!"));
    }

    [Test]
    public void Rotation_APreviousKeyStillDecryptsAndNewTextsUseTheCurrentKey()
    {
        var old = adapter.Create(KeyA).Encrypt("heslo");

        var rotated = adapter.Create(KeyB, KeyA);

        Assert.That(rotated.Decrypt(old), Is.EqualTo("heslo"));
        var fresh = rotated.Encrypt("heslo");
        Assert.That(fresh.Split('.')[1], Is.Not.EqualTo(old.Split('.')[1]), "encrypted with the new key");
        Assert.That(adapter.Create(KeyB).Decrypt(fresh), Is.EqualTo("heslo"), "the previous key is not needed for new texts");
    }

    [Test]
    public void Decrypt_TextOfAKeyThatIsGone_FailsAsUnknownKey()
    {
        var old = adapter.Create(KeyA).Encrypt("heslo");

        Assert.That(adapter.Create(KeyB).DecryptFailure(old), Is.EqualTo("UnknownKey"));
    }

    [Test]
    public void Decrypt_TextOfAnotherInstance_FailsAsUnknownKey()
    {
        var foreign = adapter.Create(KeyC).Encrypt("heslo");

        Assert.That(adapter.Create(KeyA, KeyB).DecryptFailure(foreign), Is.EqualTo("UnknownKey"));
    }

    // A header rewritten to name another key that is configured is caught by the authenticated key id.
    [Test]
    public void Decrypt_KeyIdRewrittenToAnotherKnownKey_FailsAsAuthenticationFailed()
    {
        var protector = adapter.Create(KeyA, KeyB);
        var parts = protector.Encrypt("heslo").Split('.');
        parts[1] = Convert.ToHexStringLower(SHA256.HashData(Convert.FromBase64String(KeyB)))[..8];

        Assert.That(protector.DecryptFailure(string.Join('.', parts)), Is.EqualTo("AuthenticationFailed"));
    }

    [TestCase(2, TestName = "Decrypt_ChangedNonce_FailsAsAuthenticationFailed")]
    [TestCase(3, TestName = "Decrypt_ChangedCiphertext_FailsAsAuthenticationFailed")]
    [TestCase(4, TestName = "Decrypt_ChangedTag_FailsAsAuthenticationFailed")]
    public void Decrypt_ChangedPart_FailsAsAuthenticationFailed(int part)
    {
        var protector = adapter.Create(KeyA);
        var parts = protector.Encrypt("heslo-pro-test").Split('.');
        parts[part] = FlipFirstCharacter(parts[part]);

        Assert.That(protector.DecryptFailure(string.Join('.', parts)), Is.EqualTo("AuthenticationFailed"));
    }

    [TestCase("")]
    [TestCase("heslo")]
    [TestCase("v1")]
    [TestCase("v1.ec2c5c06.JKMTA6Y4RKOGbWhf.MrCV3sUvA2I")]
    [TestCase("v1.ec2c5c06.JKMTA6Y4RKOGbWhf.MrCV3sUvA2I.1VspAZMHWI-Zi8TlcUIuZA.extra")]
    [TestCase("v2.ec2c5c06.JKMTA6Y4RKOGbWhf.MrCV3sUvA2I.1VspAZMHWI-Zi8TlcUIuZA")]
    [TestCase("v1.ec2c5c06.JKMTA6Y4RKOGbWh.MrCV3sUvA2I.1VspAZMHWI-Zi8TlcUIuZA", TestName = "Decrypt_ShortNonce_FailsAsMalformed")]
    [TestCase("v1.ec2c5c06.JKMTA6Y4RKOGbWhf..1VspAZMHWI-Zi8TlcUIuZA", TestName = "Decrypt_EmptyCiphertext_FailsAsMalformed")]
    [TestCase("v1.ec2c5c06.JKMTA6Y4RKOGbWhf.MrCV3sUvA2I.1VspAZMHWI-Zi8TlcUIu", TestName = "Decrypt_ShortTag_FailsAsMalformed")]
    [TestCase("v1.ec2c5c06.!!!!!!!!!!!!!!!!.MrCV3sUvA2I.1VspAZMHWI-Zi8TlcUIuZA", TestName = "Decrypt_NotBase64_FailsAsMalformed")]
    public void Decrypt_NotInTheFormat_FailsAsMalformed(string text)
    {
        Assert.That(adapter.Create(KeyA).DecryptFailure(text), Is.EqualTo("MalformedCiphertext"));
    }

    [Test]
    public void Decrypt_TooLongText_FailsAsMalformed()
    {
        Assert.That(adapter.Create(KeyA).DecryptFailure("v1." + new string('a', 5000)), Is.EqualTo("MalformedCiphertext"));
    }

    [Test]
    public void Decrypt_Null_FailsAsMalformed()
    {
        Assert.That(adapter.Create(KeyA).DecryptFailure(null!), Is.EqualTo("MalformedCiphertext"));
    }

    // The message of the exception is safe to log and to show: it holds neither the secret, nor the ciphertext, nor a key.
    [Test]
    public void FailureMessages_NeverHoldTheSecretTheCiphertextOrAKey()
    {
        var protector = adapter.Create(KeyA);
        var text = protector.Encrypt("tajne-heslo-123");
        var damaged = text[..^3] + "AAA";
        var foreign = adapter.Create(KeyC).Encrypt("tajne-heslo-123");

        foreach (var attempt in new[] { damaged, foreign, "garbage-tajne-heslo-123" })
        {
            var thrown = Assert.Catch<Exception>(() => protector.Decrypt(attempt));

            Assert.That(thrown.ToString(), Does.Not.Contain("tajne-heslo-123").And.Not.Contain(attempt).And.Not.Contain(KeyA).And.Not.Contain(KeyC));
        }
    }

    [Test]
    public void WithoutAKey_IsNotConfiguredAndBothOperationsFailAsNotConfigured()
    {
        var protector = adapter.Create(string.Empty);

        Assert.That(protector.IsConfigured, Is.False);
        Assert.That(protector.DecryptFailure("v1.ec2c5c06.JKMTA6Y4RKOGbWhf.MrCV3sUvA2I.1VspAZMHWI-Zi8TlcUIuZA"), Is.EqualTo("NotConfigured"));
        var ex = Assert.Catch<Exception>(() => protector.Encrypt("heslo"));
        Assert.That(Protector.FailureOf(ex), Is.EqualTo("NotConfigured"));
    }

    // docker compose passes an unset ${MAIL_SECRETS_KEY:-} as an empty string and an empty PreviousKeys__0 as a one-element array.
    [Test]
    public void BlankKeyAndBlankPreviousKeys_MeanNotConfigured()
    {
        var protector = adapter.Create("  ", string.Empty, " ");

        Assert.That(protector.IsConfigured, Is.False);
    }

    [TestCase("not base64!")]
    [TestCase("AAAA")]
    [TestCase("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void AnInvalidKey_FailsAsInvalidKey(string key)
    {
        var ex = Assert.Catch<Exception>(() => adapter.Create(key));

        Assert.That(Protector.FailureOf(ex), Is.EqualTo("InvalidKey"));
    }

    [Test]
    public void AnInvalidPreviousKey_FailsAsInvalidKey()
    {
        var ex = Assert.Catch<Exception>(() => adapter.Create(KeyA, "AAAA"));

        Assert.That(Protector.FailureOf(ex), Is.EqualTo("InvalidKey"));
    }

    [Test]
    public void Encrypt_EmptySecret_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => adapter.Create(KeyA).Encrypt(string.Empty));
    }

    [Test]
    public void AKeyWithSurroundingWhitespace_IsAccepted()
    {
        var text = adapter.Create(KeyA).Encrypt("heslo");

        Assert.That(adapter.Create($" {KeyA}\n").Decrypt(text), Is.EqualTo("heslo"));
    }

    private static string FlipFirstCharacter(string part) => (part[0] == 'A' ? 'B' : 'A') + part[1..];
}
