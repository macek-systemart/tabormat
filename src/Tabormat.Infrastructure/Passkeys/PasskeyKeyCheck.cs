using System.Formats.Cbor;

namespace Tabormat.Infrastructure.Passkeys;

/// <summary>
/// What an answer of an authenticator must be before the library reads it. Fido2NetLib builds the public key of a credential while it parses the answer, and an
/// Ed25519 key (COSE OKP) or certificate loads NSec and its native libsodium, which the instance never needs: the options ask only for ES256 and RS256. So the
/// answer is read here first, with <see cref="CborReader"/> in the strict mode the library reads it with (a key given twice is malformed, so both read the
/// same entry), and anything else is refused before the library sees it: a registration whose key is not EC2 on
/// P-256 with ES256 or RSA with RS256, whose attestation is not <c>none</c> or <c>packed</c> self attestation (a certificate chain would bring a key of its own),
/// and an assertion that carries attested credential data (a key) at all.
/// </summary>
public static class PasskeyKeyCheck
{
    public const int Es256 = -7;
    public const int Rs256 = -257;

    private const int KeyTypeEc2 = 2;
    private const int KeyTypeRsa = 3;
    private const int CurveP256 = 1;

    // rpIdHash (32), flags (1), signCount (4).
    private const int AuthDataHeaderLength = 37;
    private const byte FlagAttestedCredentialData = 0x40;

    /// <summary>The attestation object of a registration: null when it may go to the library, otherwise why not (for the log, no data of the person).</summary>
    public static string? RefuseAttestation(byte[]? attestationObject)
    {
        if (attestationObject is not { Length: > 0 })
        {
            return "no attestation object";
        }

        try
        {
            var reader = new CborReader(attestationObject, CborConformanceMode.Strict);
            string? format = null;
            byte[]? authData = null;
            var selfAttestation = true;
            var entries = reader.ReadStartMap() ?? throw new CborContentException("indefinite map");
            for (var i = 0; i < entries; i++)
            {
                switch (reader.ReadTextString())
                {
                    case "fmt":
                        format = reader.ReadTextString();
                        break;
                    case "authData":
                        authData = reader.ReadByteString();
                        break;
                    case "attStmt":
                        selfAttestation = IsWithoutCertificates(reader);
                        break;
                    default:
                        reader.SkipValue();
                        break;
                }
            }

            reader.ReadEndMap();
            if (format is not ("none" or "packed") || !selfAttestation)
            {
                return $"attestation format {format ?? "missing"}{(selfAttestation ? "" : " with a certificate")}";
            }

            return authData is null ? "no authenticator data" : RefuseCredentialKey(authData);
        }
        catch (Exception ex) when (ex is CborContentException or InvalidOperationException or FormatException or OverflowException)
        {
            return "malformed attestation object";
        }
    }

    /// <summary>The authenticator data of an assertion: null when it may go to the library (no attested credential data), otherwise why not.</summary>
    public static string? RefuseAssertion(byte[]? authenticatorData) =>
        authenticatorData is not { Length: >= AuthDataHeaderLength } ? "short authenticator data"
        : (authenticatorData[32] & FlagAttestedCredentialData) != 0 ? "attested credential data in an assertion"
        : null;

    /// <summary>The COSE key of the attested credential data: EC2 P-256 ES256 or RSA RS256, nothing else.</summary>
    private static string? RefuseCredentialKey(byte[] authData)
    {
        if (authData.Length < AuthDataHeaderLength || (authData[32] & FlagAttestedCredentialData) == 0)
        {
            return "no attested credential data";
        }

        // aaguid (16), the length of the credential id (2, big-endian), the credential id, then the key (one CBOR map; extensions may follow it).
        var position = AuthDataHeaderLength + 16;
        if (authData.Length < position + 2)
        {
            return "short attested credential data";
        }

        var idLength = (authData[position] << 8) | authData[position + 1];
        position += 2 + idLength;
        if (authData.Length <= position)
        {
            return "short attested credential data";
        }

        var reader = new CborReader(authData.AsMemory(position), CborConformanceMode.Strict, allowMultipleRootLevelValues: true);
        int? keyType = null, algorithm = null, curve = null;
        var entries = reader.ReadStartMap() ?? throw new CborContentException("indefinite map");
        for (var i = 0; i < entries; i++)
        {
            // kty (1) and alg (3) are integers; crv (-1) is an integer of an EC2 key, while an RSA key keeps its modulus under the same label.
            var label = reader.ReadInt32();
            if (label == 1)
            {
                keyType = reader.ReadInt32();
            }
            else if (label == 3)
            {
                algorithm = reader.ReadInt32();
            }
            else if (label == -1 && reader.PeekState() is CborReaderState.UnsignedInteger or CborReaderState.NegativeInteger)
            {
                curve = reader.ReadInt32();
            }
            else
            {
                reader.SkipValue();
            }
        }

        reader.ReadEndMap();
        var allowed = (keyType, algorithm, curve) is (KeyTypeEc2, Es256, CurveP256) or (KeyTypeRsa, Rs256, null);
        return allowed ? null : $"key type {keyType?.ToString() ?? "missing"}, algorithm {algorithm?.ToString() ?? "missing"}, curve {curve?.ToString() ?? "none"}";
    }

    /// <summary>Reads the attestation statement: false when it carries a certificate chain (<c>x5c</c>) or an ECDAA key.</summary>
    private static bool IsWithoutCertificates(CborReader reader)
    {
        var entries = reader.ReadStartMap() ?? throw new CborContentException("indefinite map");
        var without = true;
        for (var i = 0; i < entries; i++)
        {
            if (reader.PeekState() == CborReaderState.TextString)
            {
                without &= reader.ReadTextString() is not ("x5c" or "ecdaaKeyId");
            }
            else
            {
                reader.SkipValue();
            }

            reader.SkipValue();
        }

        reader.ReadEndMap();
        return without;
    }
}
