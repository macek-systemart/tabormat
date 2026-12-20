using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Passkeys;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// What an answer of an authenticator must be before Fido2NetLib reads it (PasskeyKeyCheck): only ES256 on P-256 and RS256 keys, only the attestation
/// <c>none</c> or packed self attestation, no key in a sign-in, and CBOR the library would read the same way (a key given twice is malformed). And the relying
/// party of the instance: the ASCII form of its host and origin, named after its brand or neutrally.
/// </summary>
public class PasskeyKeyCheckTests
{
    private static byte[] Cose(params (int Label, object Value)[] entries)
    {
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(entries.Length);
        foreach (var (label, value) in entries)
        {
            writer.WriteInt32(label);
            switch (value)
            {
                case int number:
                    writer.WriteInt32(number);
                    break;
                case byte[] bytes:
                    writer.WriteByteString(bytes);
                    break;
                default:
                    throw new ArgumentException(nameof(value));
            }
        }

        writer.WriteEndMap();
        return writer.Encode();
    }

    private static byte[] Es256(int curve = 1, int algorithm = -7) =>
        Cose((1, 2), (3, algorithm), (-1, curve), (-2, RandomNumberGenerator.GetBytes(32)), (-3, RandomNumberGenerator.GetBytes(32)));

    private static byte[] Rs256(int algorithm = -257) =>
        Cose((1, 3), (3, algorithm), (-1, RandomNumberGenerator.GetBytes(256)), (-2, new byte[] { 1, 0, 1 }));

    private static byte[] AuthData(byte[]? coseKey, bool attested = true)
    {
        var data = new List<byte>(SHA256.HashData(Encoding.UTF8.GetBytes("localhost")));
        data.Add((byte)(0x05 | (attested ? 0x40 : 0)));
        data.AddRange(new byte[4]);
        if (attested)
        {
            data.AddRange(new byte[16]);
            data.Add(0);
            data.Add(16);
            data.AddRange(RandomNumberGenerator.GetBytes(16));
            data.AddRange(coseKey ?? []);
        }

        return [.. data];
    }

    private static byte[] Attestation(byte[] authData, string format = "none", bool withCertificate = false, bool authDataTwice = false, byte[]? secondAuthData = null)
    {
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(authDataTwice ? 4 : 3);
        writer.WriteTextString("fmt");
        writer.WriteTextString(format);
        writer.WriteTextString("attStmt");
        if (withCertificate)
        {
            writer.WriteStartMap(2);
            writer.WriteTextString("alg");
            writer.WriteInt32(-7);
            writer.WriteTextString("x5c");
            writer.WriteStartArray(1);
            writer.WriteByteString(RandomNumberGenerator.GetBytes(64));
            writer.WriteEndArray();
            writer.WriteEndMap();
        }
        else
        {
            writer.WriteStartMap(0);
            writer.WriteEndMap();
        }

        writer.WriteTextString("authData");
        writer.WriteByteString(authData);
        if (authDataTwice)
        {
            writer.WriteTextString("authData");
            writer.WriteByteString(secondAuthData!);
        }

        writer.WriteEndMap();
        return writer.Encode();
    }

    [Test]
    public void AnEs256KeyOnP256_AndAnRs256Key_GoToTheLibrary()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(Es256()))), Is.Null);
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(Rs256()))), Is.Null);
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(Es256()), format: "packed")), Is.Null, "packed self attestation");
        });
    }

    [Test]
    public void AnyOtherKey_IsRefused()
    {
        var keys = new Dictionary<string, byte[]>
        {
            ["Ed25519 (OKP, EdDSA)"] = Cose((1, 1), (3, -8), (-1, 6), (-2, RandomNumberGenerator.GetBytes(32))),
            ["EC2 on P-384"] = Es256(curve: 2),
            ["EC2 with ES384"] = Es256(algorithm: -35),
            ["EC2 with EdDSA"] = Es256(algorithm: -8),
            ["RSA with PS256"] = Rs256(algorithm: -37),
            ["RSA with RS1"] = Rs256(algorithm: -65535),
            ["no key type"] = Cose((3, -7), (-1, 1)),
            ["no algorithm"] = Cose((1, 2), (-1, 1)),
        };

        Assert.Multiple(() =>
        {
            foreach (var (what, key) in keys)
            {
                Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(key))), Is.Not.Null, what);
            }
        });
    }

    [Test]
    public void AnAttestationWithACertificate_OrOfAnotherFormat_IsRefused()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(Es256()), format: "packed", withCertificate: true)), Is.EqualTo("attestation format packed with a certificate"));
            foreach (var format in new[] { "tpm", "android-key", "android-safetynet", "fido-u2f", "apple", "" })
            {
                Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(Es256()), format: format)), Does.StartWith("attestation format"), format);
            }
        });
    }

    // The library reads CBOR strictly: a map with a key twice is malformed for both, so the check never reads another entry than the library would.
    [Test]
    public void AKeyGivenTwice_IsMalformed()
    {
        var ed25519 = Cose((1, 1), (3, -8), (-1, 6), (-2, RandomNumberGenerator.GetBytes(32)));
        var twoKeyTypes = Cose((1, 1), (1, 2), (3, -7), (-1, 1), (-2, RandomNumberGenerator.GetBytes(32)), (-3, RandomNumberGenerator.GetBytes(32)));

        Assert.Multiple(() =>
        {
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(Es256()), authDataTwice: true, secondAuthData: AuthData(ed25519))),
                Is.EqualTo("malformed attestation object"));
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(twoKeyTypes))), Is.EqualTo("malformed attestation object"));
        });
    }

    [Test]
    public void AnAttestationWithoutAKey_OrNotCbor_IsRefused()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PasskeyKeyCheck.RefuseAttestation(null), Is.EqualTo("no attestation object"));
            Assert.That(PasskeyKeyCheck.RefuseAttestation([0xFF, 0x00]), Is.EqualTo("malformed attestation object"));
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData(null, attested: false))), Is.EqualTo("no attested credential data"));
            Assert.That(PasskeyKeyCheck.RefuseAttestation(Attestation(AuthData([]))), Is.EqualTo("short attested credential data"));
        });
    }

    [Test]
    public void AnAssertion_WithAKey_OrTooShort_IsRefused()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PasskeyKeyCheck.RefuseAssertion(AuthData(null, attested: false)), Is.Null);
            Assert.That(PasskeyKeyCheck.RefuseAssertion(AuthData(Es256())), Is.EqualTo("attested credential data in an assertion"));
            Assert.That(PasskeyKeyCheck.RefuseAssertion(new byte[36]), Is.EqualTo("short authenticator data"));
            Assert.That(PasskeyKeyCheck.RefuseAssertion(null), Is.EqualTo("short authenticator data"));
        });
    }

    // Browsers send the ASCII form of the host (the origin and the hash of the RP ID), so an instance on an international domain is the relying party in it.
    [TestCase("http://localhost:15081", "localhost", "http://localhost:15081")]
    [TestCase("https://prihlasky.example.cz", "prihlasky.example.cz", "https://prihlasky.example.cz")]
    [TestCase("https://prihlasky.example.cz:8443/", "prihlasky.example.cz", "https://prihlasky.example.cz:8443")]
    [TestCase("https://přihlášky.example.cz", "xn--pihlky-sta07ggc.example.cz", "https://xn--pihlky-sta07ggc.example.cz")]
    public void TheRelyingParty_IsTheAsciiHostAndOriginOfTheFrontend(string baseUrl, string id, string origin)
    {
        Assert.That(PasskeyService.RelyingParty(baseUrl), Is.EqualTo((id, origin)));
    }

    [Test]
    public void TheRelyingParty_IsNamedAfterTheBrand_OrNeutrally()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PasskeyService.RelyingPartyName(new BrandInfo("Astronomický tábor z.s.", "Astrotábor", null, null)), Is.EqualTo("Astrotábor"));
            Assert.That(PasskeyService.RelyingPartyName(new BrandInfo("Astronomický tábor z.s.", null, null, null)), Is.EqualTo("Astronomický tábor z.s."));
            Assert.That(PasskeyService.RelyingPartyName(new BrandInfo(null, null, null, null)), Is.EqualTo("Přihlášky"));
        });
    }
}
