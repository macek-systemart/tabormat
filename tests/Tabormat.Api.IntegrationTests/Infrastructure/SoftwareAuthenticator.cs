using System.Buffers.Binary;
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// A WebAuthn authenticator in software for the tests of passkeys: one discoverable credential with an ECDSA P-256 key (ES256), or an RSA key (RS256, as
/// Windows Hello) when <see cref="RsaKey"/> is set. It answers the options the API
/// gives the browser the way a browser and an authenticator do: <c>clientDataJSON</c> with the challenge, the origin and the type, the authenticator data with
/// the hash of the RP ID, the flags and the counter (and, at the registration, the attested credential data with the COSE key), the attestation object in CBOR
/// with the format <c>none</c>, and assertions signed over the authenticator data and the hash of the client data (DER, as authenticators sign). The JSON is
/// what <c>PublicKeyCredential.toJSON()</c> gives. Every part a test needs to get wrong can be changed per call.
/// </summary>
public sealed class SoftwareAuthenticator : IDisposable
{
    public const string Origin = "http://localhost:15081";
    public const string RpId = "localhost";

    private const byte UserPresent = 0x01;
    private const byte UserVerified = 0x04;
    private const byte BackupEligible = 0x08;
    private const byte BackedUp = 0x10;
    private const byte AttestedCredentialData = 0x40;

    public ECDsa Key { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    /// <summary>An RSA key instead of <see cref="Key"/>: the credential is RS256.</summary>
    public RSA? RsaKey { get; init; }

    public byte[] CredentialId { get; init; } = RandomNumberGenerator.GetBytes(32);

    /// <summary>The handle of the user the credential was made for (from the options of the registration).</summary>
    public byte[]? UserHandle { get; private set; }

    /// <summary>The signature counter; an authenticator that <see cref="Counts"/> raises it before every assertion.</summary>
    public uint Counter { get; set; }

    public bool Counts { get; init; }

    /// <summary>The answer to the options of a registration (<c>navigator.credentials.create</c>).</summary>
    public string Register(
        string optionsJson, string origin = Origin, string rpId = RpId, string type = "webauthn.create", byte[]? coseKey = null, string format = "none",
        bool withCertificate = false)
    {
        var options = JsonNode.Parse(optionsJson)!;
        UserHandle = Base64Url.DecodeFromChars(options["user"]!["id"]!.GetValue<string>());
        var clientData = ClientData(type, options["challenge"]!.GetValue<string>(), origin);
        var key = coseKey ?? (RsaKey is not null ? CoseRs256(RsaKey) : CoseEs256(Key));

        var authData = new List<byte>();
        authData.AddRange(SHA256.HashData(Encoding.UTF8.GetBytes(rpId)));
        authData.Add(UserPresent | UserVerified | BackupEligible | BackedUp | AttestedCredentialData);
        authData.AddRange(BigEndian(Counter));
        authData.AddRange(new byte[16]);
        authData.Add((byte)(CredentialId.Length >> 8));
        authData.Add((byte)CredentialId.Length);
        authData.AddRange(CredentialId);
        authData.AddRange(key);

        var attestation = new CborWriter(CborConformanceMode.Lax);
        attestation.WriteStartMap(3);
        attestation.WriteTextString("fmt");
        attestation.WriteTextString(format);
        attestation.WriteTextString("attStmt");
        if (withCertificate)
        {
            attestation.WriteStartMap(3);
            attestation.WriteTextString("alg");
            attestation.WriteInt32(-7);
            attestation.WriteTextString("sig");
            attestation.WriteByteString(RandomNumberGenerator.GetBytes(70));
            attestation.WriteTextString("x5c");
            attestation.WriteStartArray(1);
            attestation.WriteByteString(RandomNumberGenerator.GetBytes(300));
            attestation.WriteEndArray();
            attestation.WriteEndMap();
        }
        else
        {
            attestation.WriteStartMap(0);
            attestation.WriteEndMap();
        }

        attestation.WriteTextString("authData");
        attestation.WriteByteString([.. authData]);
        attestation.WriteEndMap();

        return new JsonObject
        {
            ["id"] = Base64Url.EncodeToString(CredentialId),
            ["rawId"] = Base64Url.EncodeToString(CredentialId),
            ["type"] = "public-key",
            ["authenticatorAttachment"] = "platform",
            ["response"] = new JsonObject
            {
                ["clientDataJSON"] = Base64Url.EncodeToString(clientData),
                ["attestationObject"] = Base64Url.EncodeToString(attestation.Encode()),
                ["transports"] = new JsonArray("internal", "hybrid"),
            },
            ["clientExtensionResults"] = new JsonObject { ["credProps"] = new JsonObject { ["rk"] = true } },
        }.ToJsonString();
    }

    /// <summary>The answer to the options of a sign-in (<c>navigator.credentials.get</c>).</summary>
    public string Assert(
        string optionsJson, string origin = Origin, string rpId = RpId, ECDsa? signer = null, byte[]? userHandle = null, bool withoutUserHandle = false,
        uint? counter = null, bool withAttestedData = false)
    {
        var options = JsonNode.Parse(optionsJson)!;
        var clientData = ClientData("webauthn.get", options["challenge"]!.GetValue<string>(), origin);
        if (counter is null && Counts)
        {
            Counter++;
        }

        var authData = new List<byte>();
        authData.AddRange(SHA256.HashData(Encoding.UTF8.GetBytes(rpId)));
        authData.Add((byte)(UserPresent | UserVerified | BackupEligible | BackedUp | (withAttestedData ? AttestedCredentialData : 0)));
        authData.AddRange(BigEndian(counter ?? Counter));
        if (withAttestedData)
        {
            authData.AddRange(new byte[16]);
            authData.Add((byte)(CredentialId.Length >> 8));
            authData.Add((byte)CredentialId.Length);
            authData.AddRange(CredentialId);
            authData.AddRange(CoseEd25519());
        }

        byte[] signed = [.. authData, .. SHA256.HashData(clientData)];
        var signature = signer is null && RsaKey is not null
            ? RsaKey.SignData(signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : (signer ?? Key).SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var response = new JsonObject
        {
            ["clientDataJSON"] = Base64Url.EncodeToString(clientData),
            ["authenticatorData"] = Base64Url.EncodeToString([.. authData]),
            ["signature"] = Base64Url.EncodeToString(signature),
        };
        if (!withoutUserHandle)
        {
            response["userHandle"] = Base64Url.EncodeToString(userHandle ?? UserHandle!);
        }

        return new JsonObject
        {
            ["id"] = Base64Url.EncodeToString(CredentialId),
            ["rawId"] = Base64Url.EncodeToString(CredentialId),
            ["type"] = "public-key",
            ["authenticatorAttachment"] = "platform",
            ["response"] = response,
            ["clientExtensionResults"] = new JsonObject(),
        }.ToJsonString();
    }

    /// <summary>The COSE key (EC2, P-256, ES256) of <paramref name="key"/>, in the order authenticators write it.</summary>
    public static byte[] CoseEs256(ECDsa key)
    {
        var point = key.ExportParameters(false).Q;
        var cose = new CborWriter(CborConformanceMode.Lax);
        cose.WriteStartMap(5);
        cose.WriteInt32(1);
        cose.WriteInt32(2);
        cose.WriteInt32(3);
        cose.WriteInt32(-7);
        cose.WriteInt32(-1);
        cose.WriteInt32(1);
        cose.WriteInt32(-2);
        cose.WriteByteString(point.X!);
        cose.WriteInt32(-3);
        cose.WriteByteString(point.Y!);
        cose.WriteEndMap();
        return cose.Encode();
    }

    /// <summary>The COSE key (RSA, RS256) of <paramref name="key"/>: the modulus under -1, the exponent under -2.</summary>
    public static byte[] CoseRs256(RSA key)
    {
        var parameters = key.ExportParameters(false);
        var cose = new CborWriter(CborConformanceMode.Lax);
        cose.WriteStartMap(4);
        cose.WriteInt32(1);
        cose.WriteInt32(3);
        cose.WriteInt32(3);
        cose.WriteInt32(-257);
        cose.WriteInt32(-1);
        cose.WriteByteString(parameters.Modulus!);
        cose.WriteInt32(-2);
        cose.WriteByteString(parameters.Exponent!);
        cose.WriteEndMap();
        return cose.Encode();
    }

    /// <summary>An Ed25519 key (COSE OKP, EdDSA): the kind the instance refuses before the library reads it. Random bytes, nothing is ever signed with it.</summary>
    public static byte[] CoseEd25519()
    {
        var cose = new CborWriter(CborConformanceMode.Lax);
        cose.WriteStartMap(4);
        cose.WriteInt32(1);
        cose.WriteInt32(1);
        cose.WriteInt32(3);
        cose.WriteInt32(-8);
        cose.WriteInt32(-1);
        cose.WriteInt32(6);
        cose.WriteInt32(-2);
        cose.WriteByteString(RandomNumberGenerator.GetBytes(32));
        cose.WriteEndMap();
        return cose.Encode();
    }

    private static byte[] ClientData(string type, string challenge, string origin) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["type"] = type, ["challenge"] = challenge, ["origin"] = origin, ["crossOrigin"] = false }.ToJsonString());

    private static byte[] BigEndian(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    public void Dispose()
    {
        Key.Dispose();
        RsaKey?.Dispose();
    }
}
