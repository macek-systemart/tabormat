using Tabormat.Application.Security;

namespace Tabormat.Tests.OAuth;

/// <summary>The credentials of the OAuth sign-in of the MCP server (D-108): generation, shape, hash and PKCE.</summary>
[TestFixture]
public class OAuthTokensTests
{
    // RFC 7636 appendix B.
    private const string Rfc7636Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    private const string Rfc7636Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

    [Test]
    public void S256_Rfc7636Vector()
    {
        Assert.That(OAuthTokens.S256(Rfc7636Verifier), Is.EqualTo(Rfc7636Challenge));
        Assert.That(OAuthTokens.VerifierMatches(Rfc7636Verifier, Rfc7636Challenge), Is.True);
    }

    [Test]
    public void VerifierMatches_OtherVerifier_IsRefused()
    {
        var other = new string('a', 43);

        Assert.That(OAuthTokens.VerifierMatches(other, Rfc7636Challenge), Is.False);
    }

    [Test]
    public void VerifierMatches_PlainMethod_IsNotAccepted()
    {
        // "plain" would send the challenge as the verifier: it is a challenge, not something that hashes to itself.
        Assert.That(OAuthTokens.VerifierMatches(Rfc7636Challenge, Rfc7636Challenge), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("short")]
    [TestCase("012345678901234567890123456789012345678901")] // 42
    public void IsValidVerifier_TooShortOrMissing_IsFalse(string? verifier)
    {
        Assert.That(OAuthTokens.IsValidVerifier(verifier), Is.False);
        Assert.That(OAuthTokens.VerifierMatches(verifier, Rfc7636Challenge), Is.False);
    }

    [Test]
    public void IsValidVerifier_Boundaries()
    {
        Assert.That(OAuthTokens.IsValidVerifier(new string('a', 43)), Is.True);
        Assert.That(OAuthTokens.IsValidVerifier(new string('a', 128)), Is.True);
        Assert.That(OAuthTokens.IsValidVerifier(new string('a', 129)), Is.False);
        Assert.That(OAuthTokens.IsValidVerifier("-._~" + new string('A', 39)), Is.True);
    }

    [TestCase('+')]
    [TestCase('/')]
    [TestCase('=')]
    [TestCase(' ')]
    [TestCase('\n')]
    [TestCase('\u00e9')]
    public void IsValidVerifier_CharacterOutsideTheUnreservedSet_IsFalse(char bad)
    {
        Assert.That(OAuthTokens.IsValidVerifier(new string('a', 42) + bad), Is.False);
    }

    [Test]
    public void IsValidChallenge_OnlyTheShapeOfASha256()
    {
        Assert.That(OAuthTokens.IsValidChallenge(Rfc7636Challenge), Is.True);
        Assert.That(OAuthTokens.IsValidChallenge(Rfc7636Challenge[..42]), Is.False);
        Assert.That(OAuthTokens.IsValidChallenge(Rfc7636Challenge + "a"), Is.False);
        Assert.That(OAuthTokens.IsValidChallenge(Rfc7636Challenge[..42] + "="), Is.False);
        Assert.That(OAuthTokens.IsValidChallenge(Rfc7636Challenge[..42] + "+"), Is.False);
        Assert.That(OAuthTokens.IsValidChallenge(null), Is.False);
    }

    [Test]
    public void NewToken_HasThePrefixAnd256BitsOfEntropy()
    {
        var access = OAuthTokens.NewToken(OAuthTokens.AccessPrefix);
        var refresh = OAuthTokens.NewToken(OAuthTokens.RefreshPrefix);
        var code = OAuthTokens.NewToken(OAuthTokens.CodePrefix);

        Assert.That(access, Does.StartWith("tmat_").And.Length.EqualTo(5 + 43));
        Assert.That(refresh, Does.StartWith("tmatr_").And.Length.EqualTo(6 + 43));
        Assert.That(code, Does.StartWith("tmatc_").And.Length.EqualTo(6 + 43));
        Assert.That(OAuthTokens.IsAccessTokenShape(access), Is.True);
        Assert.That(OAuthTokens.IsRefreshTokenShape(refresh), Is.True);
        Assert.That(OAuthTokens.IsCodeShape(code), Is.True);
    }

    [Test]
    public void ALinkToken_HasItsOwnPrefixAndShape_AndNoOtherKindIsOne()
    {
        var link = OAuthTokens.NewToken(OAuthTokens.LinkPrefix);

        Assert.That(link, Does.StartWith("tmatl_").And.Length.EqualTo(6 + 43));
        Assert.That(OAuthTokens.IsLinkShape(link), Is.True);
        Assert.That(OAuthTokens.IsLinkShape(OAuthTokens.NewToken(OAuthTokens.AccessPrefix)), Is.False);
        Assert.That(OAuthTokens.IsLinkShape(OAuthTokens.NewToken(OAuthTokens.RefreshPrefix)), Is.False);
        Assert.That(OAuthTokens.IsLinkShape(OAuthTokens.NewToken(OAuthTokens.CodePrefix)), Is.False);
        Assert.That(OAuthTokens.IsAccessTokenShape(link), Is.False, "a link is not a bearer token");
        Assert.That(OAuthTokens.IsRefreshTokenShape(link), Is.False);
        Assert.That(OAuthTokens.IsLinkShape(link + "a"), Is.False);
        Assert.That(OAuthTokens.IsLinkShape(link[..^1] + "+"), Is.False);
        Assert.That(OAuthTokens.IsLinkShape(null), Is.False);
        Assert.That(OAuthTokens.IsLinkShape(""), Is.False);
    }

    [Test]
    public void NewToken_IsUnique()
    {
        var tokens = Enumerable.Range(0, 1000).Select(_ => OAuthTokens.NewToken(OAuthTokens.AccessPrefix)).ToHashSet();

        Assert.That(tokens, Has.Count.EqualTo(1000));
    }

    [Test]
    public void Shapes_AreDistinctPerKind()
    {
        var access = OAuthTokens.NewToken(OAuthTokens.AccessPrefix);
        var refresh = OAuthTokens.NewToken(OAuthTokens.RefreshPrefix);

        // A refresh token is never accepted where an access token is expected (and the prefix "tmat_" is not the start of "tmatr_").
        Assert.That(OAuthTokens.IsAccessTokenShape(refresh), Is.False);
        Assert.That(OAuthTokens.IsRefreshTokenShape(access), Is.False);
        Assert.That(OAuthTokens.IsCodeShape(access), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("tmat_")]
    [TestCase("tmat_short")]
    [TestCase("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2ln")] // a JWT of the SPA
    public void IsAccessTokenShape_OtherValues_IsFalse(string? value)
    {
        Assert.That(OAuthTokens.IsAccessTokenShape(value), Is.False);
    }

    [Test]
    public void IsAccessTokenShape_WrongAlphabetOrLength_IsFalse()
    {
        var good = OAuthTokens.NewToken(OAuthTokens.AccessPrefix);

        Assert.That(OAuthTokens.IsAccessTokenShape(good + "a"), Is.False);
        Assert.That(OAuthTokens.IsAccessTokenShape(good[..^1]), Is.False);
        Assert.That(OAuthTokens.IsAccessTokenShape(good[..^1] + "+"), Is.False);
        Assert.That(OAuthTokens.IsAccessTokenShape(good[..^1] + " "), Is.False);
        Assert.That(OAuthTokens.IsAccessTokenShape(good.ToUpperInvariant()), Is.False);
    }

    [Test]
    public void Hash_IsLowerCaseSha256Hex()
    {
        // SHA-256("abc") of the FIPS 180-2 examples.
        Assert.That(OAuthTokens.Hash("abc"), Is.EqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
    }

    [Test]
    public void Hash_DiffersPerValue_AndIsStable()
    {
        var token = OAuthTokens.NewToken(OAuthTokens.AccessPrefix);

        var first = OAuthTokens.Hash(token);
        var second = OAuthTokens.Hash(token);

        Assert.That(second, Is.EqualTo(first));
        Assert.That(first, Is.Not.EqualTo(OAuthTokens.Hash(token + "a")));
        Assert.That(first, Does.Not.Contain(token));
    }

    [Test]
    public void NewRequestId_Is256BitsOfBase64Url()
    {
        var id = OAuthTokens.NewRequestId();

        Assert.That(id, Has.Length.EqualTo(43));
        Assert.That(OAuthTokens.IsValidChallenge(id), Is.True, "the same alphabet and length as a challenge");
        Assert.That(OAuthTokens.NewRequestId(), Is.Not.EqualTo(id));
    }

    [Test]
    public void NewClientId_IsNotASecretNorAnAddress()
    {
        var id = OAuthTokens.NewClientId();

        Assert.That(id, Does.StartWith("dcr_").And.Length.EqualTo(4 + 32));
        Assert.That(Uri.TryCreate(id, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("http", StringComparison.Ordinal), Is.False,
            "a dynamic client id must never be mistaken for a metadata document address");
    }
}
