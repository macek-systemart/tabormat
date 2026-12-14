using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-059 (B-010): the registration answered 409 for a registered e-mail, so it told which e-mails have an account, and an
// account could be created on someone else's address. Now the registration answers the same for every e-mail and sends
// an e-mail: a new account a 6-digit code (also as a link), a registered e-mail the notice that it already has an account.
// The code verifies the account and signs it in; an unverified account does not sign in. All through the real API on
// PostgreSQL; the codes are read from the recorded e-mails, as the owner of the mailbox would read them.
public class EmailVerificationTests
{
    private const string WrongCode = "Kód nebo heslo nesouhlasí. Zkontrolujte je, nebo si pošlete nový kód.";
    private const string TooManyAttempts = "Kód jste zadali příliš mnohokrát špatně. Pošlete si nový kód.";
    private const string Expired = "Platnost kódu vypršela. Pošlete si nový kód.";
    private const string NotVerified = "Váš e-mail zatím není ověřený. Zadejte kód, který jsme vám poslali, nebo si pošlete nový.";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static RegisterRequest ParentRegistration(string email, string password = Sessions.Password) => new()
    {
        Email = email,
        Password = password,
        Role = UserRole.Parent,
    };

    private static RegisterRequest OrganizerRegistration(string email, string name = "IT Tábory z.s.", string password = Sessions.Password) => new()
    {
        Email = email,
        Password = password,
        Role = UserRole.Organizer,
        OrganizationName = name,
        BillingName = name,
        Street = "Testovací 1",
        City = "Praha",
        PostalCode = "110 00",
    };

    private Task<HttpResponseMessage> RegisterAsync(RegisterRequest request) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/register", request);

    private Task<HttpResponseMessage> VerifyAsync(
        string email, string code, TabormatApiFactory? factory = null, string password = Sessions.Password) =>
        (factory ?? _factory).CreateClient().PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Email = email, Code = code, Password = password });

    private Task<HttpResponseMessage> ResendAsync(string email) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/resend-code", new ResendVerificationCodeRequest { Email = email });

    private Task<HttpResponseMessage> LoginAsync(string email, string password = Sessions.Password) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password });

    private static async Task<string> ErrorOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["error"];

    private static string OtherCode(string code) => code == "000000" ? "111111" : "000000";

    // ===== Registration: the same answer for a new and an existing e-mail =====

    [Test]
    public async Task Register_NewAndRegisteredEmail_AnswerTheSameStatusAndBody_AndOnlyTheEmailsDiffer()
    {
        var registered = await _factory.RegisterParentAsync();
        var fresh = Sessions.UniqueEmail("parent");

        var forNew = await RegisterAsync(ParentRegistration(fresh));
        var forRegistered = await RegisterAsync(OrganizerRegistration(registered.Email.ToUpperInvariant()));

        Assert.Multiple(async () =>
        {
            Assert.That(forNew.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            Assert.That(forRegistered.StatusCode, Is.EqualTo(forNew.StatusCode));
            Assert.That(await forRegistered.Content.ReadAsStringAsync(), Is.EqualTo(await forNew.Content.ReadAsStringAsync()));
            Assert.That(forRegistered.Headers.Location, Is.Null);
            Assert.That(forNew.Headers.Location, Is.Null);
        });
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(fresh).Single().TemplateCode, Is.EqualTo("email-verification"));
        var notice = _factory.EmailQueue.RegistrationEmailsTo(registered.Email).Last();
        Assert.That(notice.TemplateCode, Is.EqualTo("registration-existing-account"));
        Assert.That(notice.Body, Does.Contain("/auth/login").And.Contain("/auth/forgot-password"));
        Assert.That(AccountEmailHeader.Of(notice.Body), Is.EqualTo(await AccountEmailHeader.ExpectedAsync(_factory.Services)));
        // The registered account is unchanged: still a parent with the original password.
        var login = await LoginAsync(registered.Email);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await login.Content.ReadFromJsonAsync<LoginResponse>())!.Role, Is.EqualTo(UserRole.Parent));
    }

    // B-193: anyone can register the address of somebody else again and again, from many IP addresses; the owner gets at most three notices an hour, and the
    // registration over the limit answers exactly like the others.
    [Test]
    public async Task Register_ARegisteredEmailAgainAndAgain_SendsAtMostThreeNoticesAnHour_AndAnswersTheSame()
    {
        var registered = await _factory.RegisterParentAsync();
        var answers = new List<(HttpStatusCode Status, string Body)>();

        for (var i = 0; i < AccountMailLimiter.PerHour + 2; i++)
        {
            var response = await RegisterAsync(ParentRegistration(registered.Email));
            answers.Add((response.StatusCode, await response.Content.ReadAsStringAsync()));
        }

        Assert.That(answers.Distinct().Single().Status, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(registered.Email).Count(e => e.TemplateCode == "registration-existing-account"),
            Is.EqualTo(AccountMailLimiter.PerHour));
    }

    // The code e-mail: the code in the body and in the link's fragment (never sent to the server, so never in an access
    // log, B-155), not in the subject; the high-priority queue like the password reset.
    [Test]
    public async Task Register_CodeEmail_CarriesTheCodeInTheBodyAndTheLinkFragment_NotInTheSubject()
    {
        var email = Sessions.UniqueEmail("parent");

        await RegisterAsync(ParentRegistration(email));

        var code = await _factory.VerificationCodeAsync(email);
        var mail = _factory.EmailQueue.RegistrationEmailsTo(email).Single();
        var header = await AccountEmailHeader.ExpectedAsync(_factory.Services);
        Assert.Multiple(() =>
        {
            Assert.That(code, Does.Match("^[0-9]{6}$"));
            Assert.That(AccountEmailHeader.Of(mail.Body), Is.EqualTo(header));
            Assert.That(mail.Body, Does.Contain($"http://localhost:15081/auth/verify-email#email={Uri.EscapeDataString(email)}"));
            Assert.That(mail.Body, Does.Contain($"code={code}"));
            Assert.That(mail.Body, Does.Not.Contain("/auth/verify-email?"));
            Assert.That(mail.Subject, Does.Not.Contain(code));
            Assert.That(mail.Priority, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Register_StoresOnlyTheHashOfTheCode()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        var code = await _factory.VerificationCodeAsync(email);

        var stored = await _factory.WithDbAsync(db => db.EmailVerificationCodes.AsNoTracking()
            .Where(c => c.User.Email == email).SingleAsync());

        Assert.That(stored.CodeHash, Is.Not.EqualTo(code).And.Not.Contain(code));
        Assert.That(stored.ExpiresAt - stored.CreatedAt, Is.EqualTo(TimeSpan.FromMinutes(30)));
        Assert.That(stored.Attempts, Is.Zero);
    }

    // ===== Verification signs in =====

    [Test]
    public async Task Verify_RightCode_VerifiesTheAccountAndSignsIn_ThenTheLoginWorks()
    {
        var email = Sessions.UniqueEmail("organizer");
        await RegisterAsync(OrganizerRegistration(email));
        var code = await _factory.VerificationCodeAsync(email);

        var response = await VerifyAsync(email.ToUpperInvariant(), $" {code[..3]} {code[3..]} ");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var session = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.That(session.Role, Is.EqualTo(UserRole.Organizer));
        Assert.That(session.OrganizerId, Is.Not.Null, "the organizer profile of the registration");
        var me = _factory.CreateClient();
        me.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        Assert.That((await me.GetAsync("/api/auth/me")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await LoginAsync(email)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var verifiedAt = await _factory.WithDbAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.EmailVerifiedAt).SingleAsync());
        Assert.That(verifiedAt, Is.Not.Null);

        // The code is used up: a second click on the link answers like a wrong code.
        var again = await VerifyAsync(email, code);
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(again), Is.EqualTo(WrongCode));
    }

    // An unknown e-mail and an already verified account answer exactly like a wrong code: the check does not tell which
    // e-mails have an account.
    [Test]
    public async Task Verify_UnknownEmailAndVerifiedAccount_AnswerLikeAWrongCode()
    {
        var verified = await _factory.RegisterParentAsync();

        var unknown = await VerifyAsync(Sessions.UniqueEmail("nobody"), "123456");
        var forVerified = await VerifyAsync(verified.Email, "123456");

        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(forVerified.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await forVerified.Content.ReadAsStringAsync(), Is.EqualTo(await unknown.Content.ReadAsStringAsync()));
        Assert.That(await ErrorOf(unknown), Is.EqualTo(WrongCode));
    }

    // Five attempts per code: four wrong codes are "wrong", the fifth says only a new code helps, and from then on even
    // the right code is refused.
    [Test]
    public async Task Verify_FiveWrongCodes_UseUpTheCode_EvenTheRightOneIsRefusedThen()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        var code = await _factory.VerificationCodeAsync(email);

        for (var i = 0; i < 4; i++)
        {
            var wrong = await VerifyAsync(email, OtherCode(code));
            Assert.That(await ErrorOf(wrong), Is.EqualTo(WrongCode), $"attempt {i + 1}");
        }
        var fifth = await VerifyAsync(email, OtherCode(code));
        var right = await VerifyAsync(email, code);

        Assert.That(fifth.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(fifth), Is.EqualTo(TooManyAttempts));
        Assert.That(right.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(right), Is.EqualTo(TooManyAttempts));
        Assert.That((await LoginAsync(email)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "still unverified");
    }

    // The attempt is taken by a conditional UPDATE before the comparison: concurrent guesses never get more than five.
    [Test]
    public async Task Verify_ConcurrentWrongCodes_CountAtMostFiveAttempts()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        var code = await _factory.VerificationCodeAsync(email);

        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => VerifyAsync(email, OtherCode(code))));

        Assert.That(answers.Select(a => a.StatusCode), Is.All.EqualTo(HttpStatusCode.BadRequest));
        var attempts = await _factory.WithDbAsync(db => db.EmailVerificationCodes.Where(c => c.User.Email == email).Select(c => c.Attempts).SingleAsync());
        Assert.That(attempts, Is.EqualTo(5));
        Assert.That(await ErrorOf(await VerifyAsync(email, code)), Is.EqualTo(TooManyAttempts));
    }

    [Test]
    public async Task Verify_CodeAfterThirtyMinutes_HasExpired_AndANewCodeWorks()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var factory = new TabormatApiFactory(timeProvider: time);
        var email = Sessions.UniqueEmail("parent");
        await factory.CreateClient().PostAsJsonAsync("/api/auth/register", ParentRegistration(email));
        var code = await factory.VerificationCodeAsync(email);

        time.Advance(TimeSpan.FromMinutes(30));
        var expired = await VerifyAsync(email, code, factory);
        await factory.CreateClient().PostAsJsonAsync("/api/auth/resend-code", new ResendVerificationCodeRequest { Email = email });
        var newCode = await factory.VerificationCodeAsync(email, codeEmails: 2);
        var verified = await VerifyAsync(email, newCode, factory);

        Assert.That(expired.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(expired), Is.EqualTo(Expired));
        Assert.That(verified.StatusCode, Is.EqualTo(HttpStatusCode.OK), await verified.Content.ReadAsStringAsync());
    }

    // ===== „Poslat nový kód“ =====

    [Test]
    public async Task Resend_NewCodeReplacesThePreviousOne()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        var first = await _factory.VerificationCodeAsync(email);

        var resent = await ResendAsync(email);
        var second = await _factory.VerificationCodeAsync(email, codeEmails: 2);

        Assert.That(resent.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        if (first != second)
        {
            Assert.That(await ErrorOf(await VerifyAsync(email, first)), Is.EqualTo(WrongCode), "the previous code stopped working");
        }
        Assert.That((await VerifyAsync(email, second)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // The answer is the same for an unverified account, a verified one and an unknown e-mail; only the first gets a code.
    [Test]
    public async Task Resend_AnswersTheSameForEveryEmail_AndSendsOnlyToAnUnverifiedAccount()
    {
        var unverified = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(unverified));
        await _factory.VerificationCodeAsync(unverified);
        var verified = await _factory.RegisterParentAsync();
        var unknown = Sessions.UniqueEmail("nobody");

        var answers = new[] { await ResendAsync(unverified), await ResendAsync(verified.Email), await ResendAsync(unknown) };

        Assert.That(answers.Select(a => a.StatusCode), Is.All.EqualTo(HttpStatusCode.Accepted));
        var bodies = await Task.WhenAll(answers.Select(a => a.Content.ReadAsStringAsync()));
        Assert.That(bodies.Distinct().Count(), Is.EqualTo(1));
        await _factory.VerificationCodeAsync(unverified, codeEmails: 2);
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(verified.Email).Count(), Is.EqualTo(1), "only the code of its registration");
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(unknown), Is.Empty);
    }

    // Five codes an hour per account (registration and resends together); further requests answer the same and send
    // nothing, the last code keeps working.
    [Test]
    public async Task Resend_AfterFiveCodesInAnHour_SendsNothingMore_AndTheLastCodeStillWorks()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        for (var i = 0; i < 4; i++)
        {
            Assert.That((await ResendAsync(email)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        }
        var fifth = await _factory.VerificationCodeAsync(email, codeEmails: 5);

        var sixth = await ResendAsync(email);
        await Task.Delay(200);

        Assert.That(sixth.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(email).Count(), Is.EqualTo(5));
        Assert.That((await VerifyAsync(email, fifth)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // ===== Login of an unverified account =====

    [Test]
    public async Task Login_UnverifiedAccount_RightPasswordIs403WithTheOffer_WrongPasswordIs401()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));

        var right = await LoginAsync(email);
        var wrong = await LoginAsync(email, "Spatne-Heslo-123!");

        Assert.That(right.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await ErrorOf(right), Is.EqualTo(NotVerified));
        Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    // ===== Someone else's address =====

    // Nobody has proven the mailbox of an unverified account, so the newest registration replaces the previous one:
    // the password of whoever registered the address first does not survive the owner's verification.
    [Test]
    public async Task Register_UnverifiedEmailAgain_ReplacesThePasswordAndProfile_OfThePreviousRegistration()
    {
        var email = Sessions.UniqueEmail("organizer");
        await RegisterAsync(OrganizerRegistration(email, "Cizí organizace"));
        await _factory.VerificationCodeAsync(email);

        var again = await RegisterAsync(ParentRegistration(email, "Vlastnikovo-Heslo-1!"));
        var code = await _factory.VerificationCodeAsync(email, codeEmails: 2);
        var verified = await VerifyAsync(email, code, password: "Vlastnikovo-Heslo-1!");

        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(verified.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var session = (await verified.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.That(session.Role, Is.EqualTo(UserRole.Parent));
        Assert.That(session.OrganizerId, Is.Null);
        Assert.That((await LoginAsync(email, Sessions.Password)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the first password is gone");
        Assert.That((await LoginAsync(email, "Vlastnikovo-Heslo-1!")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await _factory.WithDbAsync(db => db.Organizers.CountAsync(o => o.User.Email == email)), Is.Zero);
        Assert.That(await _factory.WithDbAsync(db => db.Users.CountAsync(u => u.Email == email)), Is.EqualTo(1));
    }

    // ===== Pre-verification takeover: the code proves the mailbox, the password the registration =====

    private const string VictimPassword = "Heslo-Majitele-1!";
    private const string AttackerPassword = "Heslo-Utocnika-1!";

    private async Task<HttpStatusCode> LoginStatusAsync(string email, string password) => (await LoginAsync(email, password)).StatusCode;

    // The owner registers, someone re-registers the owner's address before the owner enters the code. The owner's code is
    // revoked and the newest code (in the owner's mailbox) belongs to the other registration: with the owner's password
    // it does not verify, and the other one has no code. The owner registers again and verifies with the own password;
    // the other password never signs in.
    [Test]
    public async Task Takeover_AttackerReRegistersAfterTheVictim_CannotGetTheVictimToActivateIt()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email, VictimPassword));
        var victimCode = await _factory.VerificationCodeAsync(email);
        await RegisterAsync(ParentRegistration(email, AttackerPassword));
        var attackerRegistrationCode = await _factory.VerificationCodeAsync(email, codeEmails: 2);

        var victimsOwnCode = await VerifyAsync(email, victimCode, password: VictimPassword);
        var newestCodeWithVictimsPassword = await VerifyAsync(email, attackerRegistrationCode, password: VictimPassword);
        var attackerGuessing = await VerifyAsync(email, OtherCode(attackerRegistrationCode), password: AttackerPassword);

        Assert.Multiple(async () =>
        {
            Assert.That(victimsOwnCode.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the code of a replaced registration");
            Assert.That(await ErrorOf(victimsOwnCode), Is.EqualTo(WrongCode));
            Assert.That(newestCodeWithVictimsPassword.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the code of someone else's registration");
            Assert.That(await ErrorOf(newestCodeWithVictimsPassword), Is.EqualTo(WrongCode), "the same answer as a wrong code, no hint");
            Assert.That(attackerGuessing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "without the code from the mailbox");
            Assert.That(await LoginStatusAsync(email, AttackerPassword), Is.EqualTo(HttpStatusCode.Forbidden), "still unverified");
        });

        await RegisterAsync(ParentRegistration(email, VictimPassword));
        var victimsNewCode = await _factory.VerificationCodeAsync(email, codeEmails: 3);
        var verified = await VerifyAsync(email, victimsNewCode, password: VictimPassword);

        Assert.That(verified.StatusCode, Is.EqualTo(HttpStatusCode.OK), await verified.Content.ReadAsStringAsync());
        Assert.That(await LoginStatusAsync(email, VictimPassword), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await LoginStatusAsync(email, AttackerPassword), Is.EqualTo(HttpStatusCode.Unauthorized), "the attacker's password does not sign in");
    }

    // Someone registers the owner's address first; the owner registers later and verifies: only the owner's password works.
    [Test]
    public async Task Takeover_AttackerRegistersFirst_OnlyTheVictimsPasswordWorksAfterVerification()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(OrganizerRegistration(email, "Cizí organizace", AttackerPassword));
        var attackerRegistrationCode = await _factory.VerificationCodeAsync(email);

        await RegisterAsync(ParentRegistration(email, VictimPassword));
        var victimCode = await _factory.VerificationCodeAsync(email, codeEmails: 2);

        // The first code (in the owner's mailbox) no longer verifies anything, whoever's password comes with it.
        Assert.That((await VerifyAsync(email, attackerRegistrationCode, password: AttackerPassword)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var verified = await VerifyAsync(email, victimCode, password: VictimPassword);

        Assert.That(verified.StatusCode, Is.EqualTo(HttpStatusCode.OK), await verified.Content.ReadAsStringAsync());
        Assert.That((await verified.Content.ReadFromJsonAsync<LoginResponse>())!.Role, Is.EqualTo(UserRole.Parent));
        Assert.That(await LoginStatusAsync(email, VictimPassword), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await LoginStatusAsync(email, AttackerPassword), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await _factory.WithDbAsync(db => db.Organizers.CountAsync(o => o.User.Email == email)), Is.Zero, "the other profile is gone");
    }

    // Five codes in the hour: a further registration sends none, but it still revokes the open code (and binds codes to
    // the new registration), so the code of the previous registration never verifies the newer one.
    [Test]
    public async Task Takeover_ReRegistrationOverTheHourlyLimit_RevokesTheOpenCode()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email, VictimPassword));
        for (var i = 0; i < 4; i++)
        {
            await ResendAsync(email);
        }
        var openCode = await _factory.VerificationCodeAsync(email, codeEmails: 5);

        await RegisterAsync(ParentRegistration(email, AttackerPassword));
        await Task.Delay(200);
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(email).Count(), Is.EqualTo(5), "over the limit: no new code");

        var withNewPassword = await VerifyAsync(email, openCode, password: AttackerPassword);
        var withOldPassword = await VerifyAsync(email, openCode, password: VictimPassword);

        Assert.That(await ErrorOf(withNewPassword), Is.EqualTo(WrongCode), "the old code does not verify the newer registration");
        Assert.That(await ErrorOf(withOldPassword), Is.EqualTo(WrongCode));
        Assert.That(await LoginStatusAsync(email, AttackerPassword), Is.EqualTo(HttpStatusCode.Forbidden), "still unverified");
    }

    // A wrong password with the right code answers like a wrong code and takes an attempt.
    [Test]
    public async Task Verify_RightCodeWithAWrongPassword_IsRefusedLikeAWrongCode_AndCountsAnAttempt()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        var code = await _factory.VerificationCodeAsync(email);

        var wrongPassword = await VerifyAsync(email, code, password: "Spatne-Heslo-1!");
        var wrongCode = await VerifyAsync(email, OtherCode(code));

        Assert.That(wrongPassword.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await wrongPassword.Content.ReadAsStringAsync(), Is.EqualTo(await wrongCode.Content.ReadAsStringAsync()));
        var attempts = await _factory.WithDbAsync(db => db.EmailVerificationCodes.Where(c => c.User.Email == email).Select(c => c.Attempts).SingleAsync());
        Assert.That(attempts, Is.EqualTo(2));
        Assert.That((await VerifyAsync(email, code)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // The reset link comes to the mailbox: it verifies the e-mail, and the owner signs in with the new password.
    [Test]
    public async Task PasswordReset_VerifiesAnUnverifiedAccount()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, email, expectedEmailCount: 1);

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = "Nove-Heslo-123!" });

        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await LoginAsync(email, "Nove-Heslo-123!")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // ===== Retention =====

    [Test]
    public async Task Retention_RemovesCodesADayAfterTheyExpired()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(ParentRegistration(email));
        await _factory.VerificationCodeAsync(email);
        var codeId = await _factory.WithDbAsync(db => db.EmailVerificationCodes.Where(c => c.User.Email == email).Select(c => c.Id).SingleAsync());
        await _factory.WithDbAsync(db => db.EmailVerificationCodes.Where(c => c.Id == codeId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddDays(-2))));

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        Assert.That(await _factory.WithDbAsync(db => db.EmailVerificationCodes.AnyAsync(c => c.Id == codeId)), Is.False);
    }
}
