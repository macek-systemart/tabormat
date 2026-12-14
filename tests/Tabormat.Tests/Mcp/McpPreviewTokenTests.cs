using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.Mcp;
using Tabormat.Application.Settings;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The token a preview of a bulk action hands out (D-120, R4): it is worth something only for the call it was made for. Every part of what it is bound to is changed in turn here, and
/// the token has to stop being valid; the parts that are only spelled differently (the order of ids, repeats) must not.
/// </summary>
[TestFixture]
public class McpPreviewTokenTests
{
    private const string Secret = "unit-test-secret-of-the-jwt-for-the-preview-tokens-0123456789";

    private static readonly DateTimeOffset Start = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid GrantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid CampId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid B = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid C = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");

    private FakeTimeProvider _time = null!;
    private McpPreviewToken _tokens = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(Start);
        _tokens = new McpPreviewToken(Options.Create(new JwtSettings { SecretKey = Secret }), _time);
    }

    private static McpCaller Caller(Guid? user = null, Guid? grant = null) => new(user ?? UserId, UserRole.Organizer, grant ?? GrantId);

    private static McpPreviewBinding Binding(McpCaller? caller = null, string tool = "bulk_update_application_status") =>
        McpPreviewBinding.For(tool, caller ?? Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C]).Add("newStatus", ApplicationStatus.Approved)
            .Add("rejectionReason", null).WouldApply([A, B]);

    [Test]
    public void ATokenIsValidForTheBindingItWasMadeFor()
    {
        var (token, _) = _tokens.Issue(Binding());

        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Valid));
    }

    [Test]
    public void ATokenSaysWhenItRunsOut_TenMinutesAfterThePreview()
    {
        var (_, expiresAt) = _tokens.Issue(Binding());

        Assert.That(expiresAt, Is.EqualTo(Start + TimeSpan.FromMinutes(10)));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void ACallWithoutAToken_IsMissingOne(string? token) =>
        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Missing));

    [Test]
    public void ATokenOfAnotherUser_IsNotValid()
    {
        var (token, _) = _tokens.Issue(Binding(Caller(user: Guid.NewGuid())));

        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    [Test]
    public void ATokenOfAnotherGrant_IsNotValid_EvenForTheSameUser()
    {
        var (token, _) = _tokens.Issue(Binding(Caller(grant: Guid.NewGuid())));

        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    [Test]
    public void ACallerWithoutAGrant_IsNotTheCallerWithOne()
    {
        var (token, _) = _tokens.Issue(Binding(new McpCaller(UserId, UserRole.Organizer, null)));

        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    [Test]
    public void ATokenOfAnotherTool_IsNotValid()
    {
        var (token, _) = _tokens.Issue(Binding(tool: "send_invoices"));

        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    private static IEnumerable<TestCaseData> ChangedArguments()
    {
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", Guid.NewGuid()).AddIds("applicationIds", [A, B, C])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", null).WouldApply([A, B])).SetName("another_camp");
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", null).WouldApply([A, B])).SetName("a_shorter_list");
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C, Guid.NewGuid()])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", null).WouldApply([A, B])).SetName("a_longer_list");
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C])
            .Add("newStatus", ApplicationStatus.Rejected).Add("rejectionReason", null).WouldApply([A, B])).SetName("another_status");
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", "Důvod").WouldApply([A, B])).SetName("a_text_that_was_null");
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", "").WouldApply([A, B])).SetName("an_empty_text_is_not_null");
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", null).Add("extra", true).WouldApply([A, B])).SetName("an_argument_more");
        yield return new TestCaseData(McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", null)
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", null).WouldApply([A, B])).SetName("no_list_is_not_the_list");
    }

    [TestCaseSource(nameof(ChangedArguments))]
    public void ATokenForOtherArguments_IsNotValid(McpPreviewBinding changed)
    {
        var (token, _) = _tokens.Issue(Binding());

        Assert.That(_tokens.Check(token, changed), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    [Test]
    public void ATokenForAnotherOutcomeOfThePreview_IsNotValid_WhichIsHowAChangedStateIsFound()
    {
        var (token, _) = _tokens.Issue(Binding());
        var stateMoved = McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", null).WouldApply([A, B, C]);
        var nothingLeft = McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("campId", CampId).AddIds("applicationIds", [A, B, C])
            .Add("newStatus", ApplicationStatus.Approved).Add("rejectionReason", null).WouldApply([]);

        Assert.That(_tokens.Check(token, stateMoved), Is.EqualTo(McpPreviewCheck.Invalid), "one more thing would change now");
        Assert.That(_tokens.Check(token, nothingLeft), Is.EqualTo(McpPreviewCheck.Invalid), "nothing would change now");
    }

    [Test]
    public void TheOrderOfIdsAndTheirRepeats_AreNoChange()
    {
        var (token, _) = _tokens.Issue(Binding());
        var respelled = McpPreviewBinding.For("bulk_update_application_status", Caller()).Add("rejectionReason", null).Add("newStatus", ApplicationStatus.Approved)
            .AddIds("applicationIds", [C, A, A, B, B]).Add("campId", CampId).WouldApply([B, A, B]);

        Assert.That(_tokens.Check(token, respelled), Is.EqualTo(McpPreviewCheck.Valid));
    }

    [Test]
    public void ATokenIsValidUntilItsLastSecond_AndThenIsExpired()
    {
        var (token, _) = _tokens.Issue(Binding());

        _time.Advance(McpPreviewToken.Lifetime - TimeSpan.FromSeconds(2));
        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Valid));

        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Expired));
    }

    [Test]
    public void AnExpiredToken_ForAnotherBinding_IsInvalid_NotExpired_SoItSaysNothingAboutWhatItWasFor()
    {
        var (token, _) = _tokens.Issue(Binding());
        _time.Advance(McpPreviewToken.Lifetime + TimeSpan.FromMinutes(1));

        Assert.That(_tokens.Check(token, Binding(tool: "send_invoices")), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    [Test]
    public void ATokenWithALaterExpiryWrittenIn_IsNotValid_BecauseTheExpiryIsSigned()
    {
        var (token, _) = _tokens.Issue(Binding());
        var bytes = FromBase64Url(token);
        bytes[8] ^= 0x01; // the lowest bit of the expiry: one more second
        _time.Advance(McpPreviewToken.Lifetime + TimeSpan.FromSeconds(1));

        Assert.That(_tokens.Check(Base64Url(bytes), Binding()), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    [Test]
    public void ATokenWithOneBitChangedAnywhere_IsNotValid()
    {
        var (token, _) = _tokens.Issue(Binding());
        var original = FromBase64Url(token);

        for (var index = 0; index < original.Length; index++)
        {
            var changed = (byte[])original.Clone();
            changed[index] ^= 0x01;
            Assert.That(_tokens.Check(Base64Url(changed), Binding()), Is.EqualTo(McpPreviewCheck.Invalid), $"byte {index}");
        }
    }

    [TestCase("not a token")]
    [TestCase("AAAA")]
    [TestCase("!!!!")]
    [TestCase("eyJhbGciOiJIUzI1NiJ9.e30.x")]
    public void SomethingThatIsNotAToken_IsInvalid(string text) =>
        Assert.That(_tokens.Check(text, Binding()), Is.EqualTo(McpPreviewCheck.Invalid));

    [Test]
    public void ATokenOfAnotherServerWithAnotherSecret_IsNotValid()
    {
        var other = new McpPreviewToken(Options.Create(new JwtSettings { SecretKey = Secret + "-another" }), _time);
        var (token, _) = other.Issue(Binding());

        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    [Test]
    public void TwoInstancesWithTheSameSecret_CheckEachOthersTokens_BecauseNothingIsStored()
    {
        var other = new McpPreviewToken(Options.Create(new JwtSettings { SecretKey = Secret }), _time);
        var (token, _) = other.Issue(Binding());

        Assert.That(_tokens.Check(token, Binding()), Is.EqualTo(McpPreviewCheck.Valid));
    }

    [Test]
    public void ATokenIsPlainUrlSafeText_OfOneLength()
    {
        var (first, _) = _tokens.Issue(Binding());
        var (second, _) = _tokens.Issue(Binding(Caller(user: Guid.NewGuid())));

        Assert.That(first, Does.Match("^[A-Za-z0-9_-]+$"));
        Assert.That(second, Has.Length.EqualTo(first.Length));
        Assert.That(second, Is.Not.EqualTo(first));
    }

    [Test]
    public void TheFieldsOfABinding_CannotBeMovedToMakeTwoBindingsLookAlike()
    {
        var one = McpPreviewBinding.For("t", Caller()).Add("a", "bc").Add("d", "e");
        var other = McpPreviewBinding.For("t", Caller()).Add("a", "b").Add("cd", "e");
        var (token, _) = _tokens.Issue(one);

        Assert.That(_tokens.Check(token, other), Is.EqualTo(McpPreviewCheck.Invalid));
    }

    // ===== One preview is one real call (S6) =====

    [Test]
    public void ATokenThatWasClaimed_CannotBeClaimedAgain_UntilItIsGivenBack()
    {
        var (token, _) = _tokens.Issue(Binding());

        var first = _tokens.Claim(token, Binding(), out var release);
        var second = _tokens.Claim(token, Binding(), out var none);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(McpPreviewCheck.Valid));
            Assert.That((object?)release, Is.Not.Null);
            Assert.That(second, Is.EqualTo(McpPreviewCheck.Used));
            Assert.That((object?)none, Is.Null, "a token that was not taken has nothing to give back");
        });

        release!();

        Assert.That(_tokens.Claim(token, Binding(), out _), Is.EqualTo(McpPreviewCheck.Valid), "a call that ran nothing gives the token back");
    }

    [Test]
    public void GivingTheTokenBackTwice_IsHarmless_AndTheTokenIsThenTakenOnce()
    {
        var (token, _) = _tokens.Issue(Binding());
        _tokens.Claim(token, Binding(), out var release);

        release!();
        release();

        Assert.That(_tokens.Claim(token, Binding(), out _), Is.EqualTo(McpPreviewCheck.Valid));
        Assert.That(_tokens.Claim(token, Binding(), out _), Is.EqualTo(McpPreviewCheck.Used));
    }

    [Test]
    public void AClaimThatFindsTheTokenInvalidMissingOrExpired_TakesNothing()
    {
        var (token, _) = _tokens.Issue(Binding());

        var otherBinding = _tokens.Claim(token, Binding(tool: "send_invoices"), out var release1);
        var missing = _tokens.Claim(null, Binding(), out var release2);
        var garbage = _tokens.Claim("not a token", Binding(), out var release3);

        Assert.Multiple(() =>
        {
            Assert.That(otherBinding, Is.EqualTo(McpPreviewCheck.Invalid));
            Assert.That(missing, Is.EqualTo(McpPreviewCheck.Missing));
            Assert.That(garbage, Is.EqualTo(McpPreviewCheck.Invalid));
            Assert.That((release1, release2, release3), Is.EqualTo(((Action?)null, (Action?)null, (Action?)null)));
            Assert.That(_tokens.Claim(token, Binding(), out _), Is.EqualTo(McpPreviewCheck.Valid), "what was refused did not use the token up");
        });

        _time.Advance(McpPreviewToken.Lifetime + TimeSpan.FromSeconds(1));
        Assert.That(_tokens.Claim(token, Binding(), out var expiredRelease), Is.EqualTo(McpPreviewCheck.Expired));
        Assert.That((object?)expiredRelease, Is.Null);
    }

    [Test]
    public void OfAnyNumberOfCallsThatClaimTheSameTokenAtOnce_ExactlyOneRuns()
    {
        var (token, _) = _tokens.Issue(Binding());
        var results = new System.Collections.Concurrent.ConcurrentBag<McpPreviewCheck>();

        Parallel.For(0, 256, new ParallelOptions { MaxDegreeOfParallelism = 32 }, index => results.Add(_tokens.Claim(token, Binding(), out _)));

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r == McpPreviewCheck.Valid), Is.EqualTo(1), "one call takes the preview");
            Assert.That(results.Count(r => r == McpPreviewCheck.Used), Is.EqualTo(255), "every other is told it was used");
        });
    }

    [Test]
    public void TwoTokensOfTwoPreviews_AreTakenSeparately()
    {
        var (first, _) = _tokens.Issue(Binding());
        _time.Advance(TimeSpan.FromSeconds(1));
        var (second, _) = _tokens.Issue(Binding());

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(_tokens.Claim(first, Binding(), out _), Is.EqualTo(McpPreviewCheck.Valid));
            Assert.That(_tokens.Claim(second, Binding(), out _), Is.EqualTo(McpPreviewCheck.Valid), "using the first preview does not use the second");
        });
    }

    [Test]
    public void WhatWasClaimed_IsKnownOnlyToTheInstanceThatTookIt_ASingleInstanceOfTheApiIsAssumed()
    {
        // The limit of the design, pinned so that nobody takes it for a guarantee (docs/ARCHITECTURE.md §9): the claims live in the memory of one process.
        var other = new McpPreviewToken(Options.Create(new JwtSettings { SecretKey = Secret }), _time);
        var (token, _) = _tokens.Issue(Binding());

        var here = _tokens.Claim(token, Binding(), out _);
        var there = other.Claim(token, Binding(), out _);

        Assert.That((here, there), Is.EqualTo((McpPreviewCheck.Valid, McpPreviewCheck.Valid)));
    }

    /// <summary>A clock that answers with the moment it is set to and moves on by a step at every reading, so a claim that reads it twice sees two moments.</summary>
    private sealed class TickingTime(DateTimeOffset now, TimeSpan step) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow()
        {
            var current = Now;
            Now += step;
            return current;
        }
    }

    [Test]
    public void AClaimReadsTheClockOnce_SoTheClaimOfTheFirstCallIsNotDroppedBetweenTheCheckAndTheCleanupOfTheSecond()
    {
        // The token runs out at the tenth minute. The second claim comes in the last millisecond it is valid: a claim that read the clock again for its cleanup would see the moment the token runs out,
        // drop the claim of the first call as expired and let the token be taken a second time.
        var time = new TickingTime(Start, TimeSpan.FromMilliseconds(1));
        var tokens = new McpPreviewToken(Options.Create(new JwtSettings { SecretKey = Secret }), time);
        var (token, _) = tokens.Issue(Binding());

        time.Now = Start.AddSeconds(1);
        var first = tokens.Claim(token, Binding(), out _);
        time.Now = Start.Add(McpPreviewToken.Lifetime).AddMilliseconds(-1);
        var second = tokens.Claim(token, Binding(), out _);

        Assert.That((first, second), Is.EqualTo((McpPreviewCheck.Valid, McpPreviewCheck.Used)));
    }

    [Test]
    public void ATokenThatRanOut_IsExpired_AndTheCleanupThatFollowsADifferentClaimDoesNotBringItBack()
    {
        var time = new TickingTime(Start, TimeSpan.Zero);
        var tokens = new McpPreviewToken(Options.Create(new JwtSettings { SecretKey = Secret }), time);
        var (token, _) = tokens.Issue(Binding());
        var (other, _) = tokens.Issue(Binding(tool: "send_invoices"));
        tokens.Claim(token, Binding(), out _);

        time.Now = Start.Add(McpPreviewToken.Lifetime);
        var late = tokens.Claim(token, Binding(), out _);
        var otherLate = tokens.Claim(other, Binding(tool: "send_invoices"), out _);

        Assert.That((late, otherLate), Is.EqualTo((McpPreviewCheck.Expired, McpPreviewCheck.Expired)));
    }

    private static byte[] FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + ((4 - padded.Length % 4) % 4), '='));
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
