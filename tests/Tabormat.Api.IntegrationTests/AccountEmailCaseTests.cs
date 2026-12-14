using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// A1 (D-044): e-mail účtu rozlišoval velká a malá písmena. Registrace „Jana@X“ a pak „jana@x“ založila druhý účet,
// přihlášení jiným zápisem selhalo a reset hesla nepřišel. E-mail je teď klíč účtu bez ohledu na velikost písmen
// a okrajové mezery: uložený je oříznutý malými písmeny a všechny cesty (registrace, přihlášení, reset) ho porovnávají stejně.
public class AccountEmailCaseTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string MixedCaseEmail() => $"Jana.It-{Guid.NewGuid():N}@Tabormat.TEST";

    private async Task<HttpResponseMessage> RegisterAsync(string email, string password = Sessions.Password) =>
        await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Password = password,
            Role = UserRole.Parent,
        });

    private async Task<HttpResponseMessage> LoginAsync(string email, string password = Sessions.Password) =>
        await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password });

    /// <summary>Registration and its e-mail verification (D-059): the account then signs in.</summary>
    private async Task RegisterVerifiedAsync(string email)
    {
        Assert.That((await RegisterAsync(email)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        await _factory.VerifyEmailAsync(email.ToLowerInvariant());
    }

    [Test]
    public async Task Register_StoresTheEmailTrimmedAndLowerCase()
    {
        var email = MixedCaseEmail();

        var response = await RegisterAsync($"  {email}  ");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        Assert.That(await db.Users.CountAsync(u => u.Email == email.ToLowerInvariant()), Is.EqualTo(1));
        Assert.That(await db.Users.CountAsync(u => u.Email == email || u.Email == $"  {email}  "), Is.Zero);
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(email.ToLowerInvariant()).Single().To, Is.EqualTo(email.ToLowerInvariant()),
            "the code goes to the stored address");
    }

    [TestCase("exact")]
    [TestCase("lower")]
    [TestCase("upper")]
    [TestCase("padded")]
    public async Task Login_AnySpellingOfTheRegisteredEmail_Succeeds(string spelling)
    {
        var email = MixedCaseEmail();
        await RegisterVerifiedAsync(email);
        var typed = spelling switch
        {
            "lower" => email.ToLowerInvariant(),
            "upper" => email.ToUpperInvariant(),
            "padded" => $" {email.ToLowerInvariant()} ",
            _ => email,
        };

        var response = await LoginAsync(typed);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await response.Content.ReadFromJsonAsync<LoginResponse>())!.Email, Is.EqualTo(email.ToLowerInvariant()));
    }

    // D-059: another spelling of a registered e-mail is the same account. The answer is the one of every registration (no
    // 409 any more, B-010), the owner gets the notice and no second account appears.
    [Test]
    public async Task Register_AnotherSpellingOfARegisteredEmail_CreatesNoSecondAccount()
    {
        var email = MixedCaseEmail();
        await RegisterVerifiedAsync(email);

        var duplicate = await RegisterAsync(email.ToUpperInvariant(), "Druhe-Heslo-456!");

        Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(_factory.EmailQueue.RegistrationEmailsTo(email.ToLowerInvariant()).Last().TemplateCode,
            Is.EqualTo("registration-existing-account"));
        Assert.That((await LoginAsync(email, "Druhe-Heslo-456!")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized),
            "no second account was created and the password did not change");
        Assert.That((await LoginAsync(email)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        Assert.That(await db.Users.CountAsync(u => u.Email.ToLower() == email.ToLowerInvariant()), Is.EqualTo(1));
    }

    [Test]
    public async Task ForgotPassword_AnotherSpellingOfTheEmail_SendsTheResetLink()
    {
        var email = MixedCaseEmail();
        await RegisterVerifiedAsync(email);

        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest { Email = email.ToLowerInvariant() });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var message = await _factory.EmailQueue.WaitForEmailAsync(email.ToLowerInvariant());
        Assert.That(message.TemplateCode, Is.EqualTo("password-reset"));
    }
}
