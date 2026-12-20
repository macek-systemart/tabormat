using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Application;

// D-059: the e-mail verification code of a registration: a new code revokes the previous one, at most N codes an hour,
// the code is stored hashed with a 30-minute lifetime and 5 attempts, and travels in the e-mail body and in the link's
// fragment (never in the subject, B-155).
[TestFixture]
public class EmailVerificationServiceTests
{
    private static readonly DateTime Now = new(2026, 11, 27, 9, 0, 0, DateTimeKind.Utc);

    private Mock<IEmailVerificationCodeRepository> _codes = null!;
    private Mock<IEmailQueueService> _emailQueue = null!;
    private Mock<IEmailTemplateRenderer> _renderer = null!;
    private List<EmailMessage> _sent = null!;
    private List<EmailVerificationCode> _added = null!;
    private Dictionary<string, string>? _renderedVariables;
    private Mock<IPasswordHasher> _passwordHasher = null!;
    private EmailVerificationService _service = null!;
    private User _user = null!;

    private const string RegistrationPassword = "Heslo-Registrace-1";

    [SetUp]
    public void SetUp()
    {
        _codes = new Mock<IEmailVerificationCodeRepository>();
        _added = [];
        _codes.Setup(x => x.AddAsync(It.IsAny<EmailVerificationCode>(), It.IsAny<CancellationToken>()))
            .Callback<EmailVerificationCode, CancellationToken>((c, _) => _added.Add(c))
            .Returns(Task.CompletedTask);
        _emailQueue = new Mock<IEmailQueueService>();
        _sent = [];
        _emailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => _sent.Add(m))
            .ReturnsAsync(true);
        _renderer = new Mock<IEmailTemplateRenderer>();
        // No template: the service falls back to plain text, so the tests see exactly what it would put in.
        _renderer.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid, Dictionary<string, string>, CancellationToken>((_, _, v, _) => _renderedVariables = v)
            .ReturnsAsync((null as RenderedEmailResponse, "Template not found", 404));
        _passwordHasher = new Mock<IPasswordHasher>();
        _passwordHasher.Setup(x => x.VerifyPassword(It.IsAny<string>(), It.IsAny<string>()))
            .Returns((string password, string hash) => hash == $"hash:{password}");
        _service = new EmailVerificationService(
            _codes.Object,
            _emailQueue.Object,
            _renderer.Object,
            _passwordHasher.Object,
            Options.Create(new EmailVerificationSettings { CodeLifetimeMinutes = 30, MaxAttempts = 5, MaxCodesPerHour = 5 }),
            Options.Create(new FrontendSettings { BaseUrl = "https://app.tabormat.test/" }),
            new FakeTimeProvider(new DateTimeOffset(Now)),
            NullLogger<EmailVerificationService>.Instance);
        _user = new User
        {
            Id = Guid.NewGuid(),
            Email = "jana.novak@tabormat.test",
            SecurityStamp = Guid.NewGuid(),
            PasswordHash = $"hash:{RegistrationPassword}"
        };
    }

    // ========== TrySendCodeAsync ==========

    [Test]
    public async Task TrySendCode_RevokesThePreviousCode_StoresOnlyTheHash_AndMailsTheCodeAndTheLink()
    {
        var calls = new List<string>();
        _codes.Setup(x => x.RevokeOpenAsync(_user.Id, Now, It.IsAny<CancellationToken>())).Callback(() => calls.Add("revoke")).Returns(Task.CompletedTask);
        _codes.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => calls.Add("save")).Returns(Task.CompletedTask);

        var sent = await _service.TrySendCodeAsync(_user);

        Assert.That(sent, Is.True);
        var stored = _added.Single();
        var code = _renderedVariables!["code"];
        var mail = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(calls, Is.EqualTo(new[] { "revoke", "save" }), "older codes stop working before the new one exists");
            Assert.That(code, Does.Match("^[0-9]{6}$"));
            Assert.That(stored.UserId, Is.EqualTo(_user.Id));
            Assert.That(stored.CodeHash, Is.EqualTo(VerificationCodes.Hash(_user.Id, _user.SecurityStamp, code)),
                "bound to the account and to this registration (its security stamp)");
            Assert.That(stored.CodeHash, Does.Not.Contain(code));
            Assert.That(stored.CreatedAt, Is.EqualTo(Now));
            Assert.That(stored.ExpiresAt, Is.EqualTo(Now.AddMinutes(30)));
            Assert.That(stored.Attempts, Is.Zero);
            Assert.That(_renderedVariables["verifyLink"],
                Is.EqualTo($"https://app.tabormat.test/auth/verify-email#email=jana.novak%40tabormat.test&code={code}"),
                "the code travels in the fragment, which never reaches the server's access log");
            Assert.That(_renderedVariables["email"], Is.EqualTo("jana.novak@tabormat.test"));
            Assert.That(_renderedVariables["validMinutes"], Is.EqualTo("30"));
            Assert.That(mail.TemplateCode, Is.EqualTo(EmailVerificationService.CodeTemplate));
            Assert.That(mail.To, Is.EqualTo("jana.novak@tabormat.test"));
            Assert.That(mail.Priority, Is.EqualTo(1));
            Assert.That(mail.Body, Does.Contain(code));
            Assert.That(mail.Subject, Does.Not.Contain(code), "subjects are logged");
            Assert.That(mail.Subject, Is.EqualTo("Ověřte svůj e-mail"), "the fallback of a template that cannot be rendered looks no name up and names no software");
        });
    }

    [Test]
    public async Task TrySendCode_HourlyLimitReached_SendsNothingAndKeepsTheLastCode()
    {
        _codes.Setup(x => x.CountCreatedSinceAsync(_user.Id, Now.AddHours(-1), It.IsAny<CancellationToken>())).ReturnsAsync(5);

        var sent = await _service.TrySendCodeAsync(_user);

        Assert.That(sent, Is.False);
        Assert.That(_added, Is.Empty);
        Assert.That(_sent, Is.Empty);
        _codes.Verify(x => x.RevokeOpenAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task TrySendCode_UnderTheLimit_Sends()
    {
        _codes.Setup(x => x.CountCreatedSinceAsync(_user.Id, Now.AddHours(-1), It.IsAny<CancellationToken>())).ReturnsAsync(4);

        Assert.That(await _service.TrySendCodeAsync(_user), Is.True);
        Assert.That(_sent, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task TrySendCode_EveryCodeIsNew()
    {
        await _service.TrySendCodeAsync(_user);
        var first = _renderedVariables!["code"];
        var codes = new HashSet<string> { first };
        for (var i = 0; i < 20; i++)
        {
            await _service.TrySendCodeAsync(_user);
            codes.Add(_renderedVariables!["code"]);
        }

        Assert.That(codes, Has.Count.GreaterThan(15), "codes are random, not derived from the account or the clock");
    }

    [Test]
    public async Task ContactCode_IsBoundToPurposeAddressAndAccountStamp_WithoutDisclosingTheAccount()
    {
        const string address = "kontakt@tabormat.test";
        Assert.That(await _service.TrySendContactCodeAsync(_user, address), Is.True);
        var mail = _sent.Single();
        var code = Regex.Match(mail.Body, "[0-9]{6}").Value;
        Assert.That(code, Has.Length.EqualTo(6));
        Assert.That(mail.To, Is.EqualTo(address));
        Assert.That(mail.Body, Does.Not.Contain(_user.Email));
        Assert.That(mail.Subject, Does.Not.Contain(code));
        Assert.That(SentEmailLog.Create(Guid.NewGuid(), mail, Tabormat.Shared.Enums.ApplicationEmailType.System, Now, null).BodyText, Is.Null);
        Latest(_added.Single());
        Assert.That(await Check(code), Is.EqualTo(VerificationCodeCheck.Wrong));
        Assert.That(await _service.CheckContactCodeAsync(_user, "jiny@tabormat.test", code), Is.EqualTo(VerificationCodeCheck.Wrong));
        var stamp = _user.SecurityStamp;
        _user.SecurityStamp = Guid.NewGuid();
        Assert.That(await _service.CheckContactCodeAsync(_user, address, code), Is.EqualTo(VerificationCodeCheck.Wrong));
        _user.SecurityStamp = stamp;
        Assert.That(await _service.CheckContactCodeAsync(_user, address, code), Is.EqualTo(VerificationCodeCheck.Verified));
    }

    [Test]
    public async Task ContactCode_RegistrationCodeAndExpiredOrExhaustedCodesAreRejected()
    {
        const string address = "kontakt@tabormat.test";
        Latest(OpenCode());
        Assert.That(await _service.CheckContactCodeAsync(_user, address, "123456"), Is.EqualTo(VerificationCodeCheck.Wrong));
        Latest(OpenCode(minutesLeft: 0));
        Assert.That(await _service.CheckContactCodeAsync(_user, address, "123456"), Is.EqualTo(VerificationCodeCheck.Expired));
        Latest(OpenCode(attempts: 5));
        Assert.That(await _service.CheckContactCodeAsync(_user, address, "123456"), Is.EqualTo(VerificationCodeCheck.TooManyAttempts));
    }

    // ========== SendExistingAccountNoticeAsync ==========

    [Test]
    public async Task ExistingAccountNotice_LinksToSignInAndPasswordReset_AndCarriesNoCode()
    {
        await _service.SendExistingAccountNoticeAsync(_user);

        var mail = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(mail.TemplateCode, Is.EqualTo(EmailVerificationService.ExistingAccountTemplate));
            Assert.That(mail.To, Is.EqualTo("jana.novak@tabormat.test"));
            Assert.That(mail.Priority, Is.EqualTo(1));
            Assert.That(_renderedVariables!["loginLink"], Is.EqualTo("https://app.tabormat.test/auth/login"));
            Assert.That(_renderedVariables["forgotPasswordLink"], Is.EqualTo("https://app.tabormat.test/auth/forgot-password"));
            Assert.That(Regex.IsMatch(mail.Body, "[0-9]{6}"), Is.False);
            Assert.That(mail.Subject, Is.EqualTo("Účet s tímto e-mailem už máte"));
            Assert.That(_added, Is.Empty);
        });
    }

    // ========== RevokeCodesAsync ==========

    [Test]
    public async Task RevokeCodes_RevokesEveryOpenCodeOfTheAccount()
    {
        await _service.RevokeCodesAsync(_user);

        _codes.Verify(x => x.RevokeOpenAsync(_user.Id, Now, It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(_sent, Is.Empty);
    }

    // ========== CheckCodeAsync ==========

    private EmailVerificationCode OpenCode(string code = "123456", int attempts = 0, int minutesLeft = 10) => new()
    {
        Id = Guid.NewGuid(),
        UserId = _user.Id,
        CodeHash = VerificationCodes.Hash(_user.Id, _user.SecurityStamp, code),
        CreatedAt = Now.AddMinutes(minutesLeft - 30),
        ExpiresAt = Now.AddMinutes(minutesLeft),
        Attempts = attempts,
    };

    private void Latest(EmailVerificationCode? code, bool reserves = true, bool marksUsed = true)
    {
        _codes.Setup(x => x.GetLatestOpenAsync(_user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(code);
        if (code is not null)
        {
            _codes.Setup(x => x.TryReserveAttemptAsync(code.Id, 5, Now, It.IsAny<CancellationToken>())).ReturnsAsync(reserves);
            _codes.Setup(x => x.TryMarkUsedAsync(code.Id, Now, It.IsAny<CancellationToken>())).ReturnsAsync(marksUsed);
        }
    }

    private Task<VerificationCodeCheck> Check(string code, string password = RegistrationPassword) =>
        _service.CheckCodeAsync(_user, code, password);

    [Test]
    public async Task Check_RightCodeAndPassword_TakesAnAttemptThenUsesTheCode()
    {
        var code = OpenCode();
        Latest(code);
        var calls = new List<string>();
        _codes.Setup(x => x.TryReserveAttemptAsync(code.Id, 5, Now, It.IsAny<CancellationToken>())).Callback(() => calls.Add("attempt")).ReturnsAsync(true);
        _passwordHasher.Setup(x => x.VerifyPassword(RegistrationPassword, _user.PasswordHash)).Callback(() => calls.Add("password")).Returns(true);
        _codes.Setup(x => x.TryMarkUsedAsync(code.Id, Now, It.IsAny<CancellationToken>())).Callback(() => calls.Add("use")).ReturnsAsync(true);

        var result = await Check("123456");

        Assert.That(result, Is.EqualTo(VerificationCodeCheck.Verified));
        Assert.That(calls, Is.EqualTo(new[] { "attempt", "password", "use" }), "the BCrypt runs only after the attempt is taken");
    }

    [Test]
    public async Task Check_WrongCodeWithAttemptsLeft_IsWrong_AndTheCodeStaysOpen()
    {
        var code = OpenCode(attempts: 3);
        Latest(code);

        var result = await Check("654321");

        Assert.That(result, Is.EqualTo(VerificationCodeCheck.Wrong));
        _codes.Verify(x => x.TryReserveAttemptAsync(code.Id, 5, Now, It.IsAny<CancellationToken>()), Times.Once);
        _codes.Verify(x => x.TryMarkUsedAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // D-059, pre-verification takeover: the right code proves only the mailbox. Whoever registered the owner's address
    // (his password is on the account) cannot get the owner to activate it: the owner's own password does not match, and
    // the mismatch answers exactly like a wrong code and takes an attempt.
    [Test]
    public async Task Check_RightCodeWithAnotherPassword_IsWrong_TakesAnAttempt_AndDoesNotUseTheCode()
    {
        var code = OpenCode(attempts: 1);
        Latest(code);

        var result = await Check("123456", "Heslo-Majitele-1");

        Assert.That(result, Is.EqualTo(VerificationCodeCheck.Wrong));
        _codes.Verify(x => x.TryReserveAttemptAsync(code.Id, 5, Now, It.IsAny<CancellationToken>()), Times.Once);
        _codes.Verify(x => x.TryMarkUsedAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Check_RightCodeWithAnotherPasswordOnTheLastAttempt_IsTooManyAttempts()
    {
        Latest(OpenCode(attempts: 4));

        Assert.That(await Check("123456", "Heslo-Majitele-1"), Is.EqualTo(VerificationCodeCheck.TooManyAttempts));
    }

    // The fifth wrong code says right away that only a new code helps.
    [Test]
    public async Task Check_WrongCodeOnTheLastAttempt_IsTooManyAttempts()
    {
        Latest(OpenCode(attempts: 4));

        Assert.That(await Check("654321"), Is.EqualTo(VerificationCodeCheck.TooManyAttempts));
    }

    // Used-up attempts stop even the right code: guessing ends at 5 per code.
    [Test]
    public async Task Check_AttemptsUsedUp_IsTooManyAttemptsEvenForTheRightCode()
    {
        var code = OpenCode(attempts: 5);
        Latest(code);

        Assert.That(await Check("123456"), Is.EqualTo(VerificationCodeCheck.TooManyAttempts));
        _codes.Verify(x => x.TryReserveAttemptAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
        _codes.Verify(x => x.TryMarkUsedAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordHasher.Verify(x => x.VerifyPassword(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    // A concurrent request took the last attempt between the read and the conditional UPDATE.
    [Test]
    public async Task Check_AttemptNotReserved_IsTooManyAttempts()
    {
        Latest(OpenCode(attempts: 4), reserves: false);

        Assert.That(await Check("123456"), Is.EqualTo(VerificationCodeCheck.TooManyAttempts));
        _codes.Verify(x => x.TryMarkUsedAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(0)]
    [TestCase(-5)]
    public async Task Check_ExpiredCode_IsExpired_WithoutTakingAnAttempt(int minutesLeft)
    {
        Latest(OpenCode(minutesLeft: minutesLeft));

        Assert.That(await Check("123456"), Is.EqualTo(VerificationCodeCheck.Expired));
        _codes.Verify(x => x.TryReserveAttemptAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Check_NoOpenCode_IsWrong_AfterTheSameBCrypt()
    {
        Latest(null);

        Assert.That(await Check("123456"), Is.EqualTo(VerificationCodeCheck.Wrong));
        _passwordHasher.Verify(x => x.VerifyAgainstDummyHash(RegistrationPassword), Times.Once);
    }

    // Two requests with the right code: the one that used the code verifies, the other is told the code no longer works.
    [Test]
    public async Task Check_RightCodeUsedConcurrently_IsWrong()
    {
        Latest(OpenCode(), marksUsed: false);

        Assert.That(await Check("123456"), Is.EqualTo(VerificationCodeCheck.Wrong));
    }

    // The hash binds the code to its account: another account's code with the same digits does not match.
    [Test]
    public async Task Check_CodeOfAnotherAccount_DoesNotMatch()
    {
        var code = OpenCode();
        code.CodeHash = VerificationCodes.Hash(Guid.NewGuid(), _user.SecurityStamp, "123456");
        Latest(code);

        Assert.That(await Check("123456"), Is.EqualTo(VerificationCodeCheck.Wrong));
    }

    // The hash binds the code to its registration: after a new registration of the pending account (a new security
    // stamp) a code issued for the previous one does not match, even if it were still open.
    [Test]
    public async Task Check_CodeOfAPreviousRegistration_DoesNotMatch()
    {
        var code = OpenCode();
        Latest(code);
        _user.SecurityStamp = Guid.NewGuid();

        Assert.That(await Check("123456"), Is.EqualTo(VerificationCodeCheck.Wrong));
        _codes.Verify(x => x.TryMarkUsedAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}

[TestFixture]
public class VerificationCodesTests
{
    [Test]
    public void Generate_IsAlwaysSixDigits()
    {
        for (var i = 0; i < 500; i++)
        {
            Assert.That(VerificationCodes.Generate(), Does.Match("^[0-9]{6}$"));
        }
    }

    [TestCase("123456", "123456")]
    [TestCase(" 123456 ", "123456")]
    [TestCase("123 456", "123456")]
    [TestCase("123-456", "123456")]
    [TestCase("004217", "004217")]
    [TestCase("12345", null)]
    [TestCase("1234567", null)]
    [TestCase("12a456", null)]
    [TestCase("１２３４５６", null)]
    [TestCase("", null)]
    [TestCase("   ", null)]
    [TestCase(null, null)]
    public void Normalize_AcceptsSixDigitsAsTypedOrPasted(string? input, string? expected)
    {
        Assert.That(VerificationCodes.Normalize(input), Is.EqualTo(expected));
    }

    [Test]
    public void Hash_DependsOnTheAccountTheRegistrationAndTheCode()
    {
        var user = Guid.NewGuid();
        var registration = Guid.NewGuid();
        var first = VerificationCodes.Hash(user, registration, "123456");
        var second = VerificationCodes.Hash(user, registration, "123456");

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.EqualTo(first), "deterministic");
            Assert.That(VerificationCodes.Hash(user, registration, "123457"), Is.Not.EqualTo(first));
            Assert.That(VerificationCodes.Hash(Guid.NewGuid(), registration, "123456"), Is.Not.EqualTo(first));
            Assert.That(VerificationCodes.Hash(user, Guid.NewGuid(), "123456"), Is.Not.EqualTo(first), "another registration");
            Assert.That(first.Length, Is.LessThanOrEqualTo(64), "fits the column");
            Assert.That(VerificationCodes.Matches(first, user, registration, "123456"), Is.True);
            Assert.That(VerificationCodes.Matches(first, user, registration, "000000"), Is.False);
            Assert.That(VerificationCodes.Matches(first, user, Guid.NewGuid(), "123456"), Is.False);
        });
    }
}
