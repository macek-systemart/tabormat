using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Přihlášený uživatel nad <see cref="TabormatApiFactory"/>: HttpClient s Bearer tokenem a jeho identita. <paramref name="Password"/> je heslo, kterým se
/// přihlásil: potvrzení připojení AI aplikace ho u přihlášení starého víc než 15 minut chce znovu (D-119).
/// </summary>
public sealed record ApiSession(HttpClient Client, string Email, Guid UserId, string Role, Guid? OrganizerId, string? Password = null);

public static class Sessions
{
    public const string Password = "It-Heslo-123!";

    public static string UniqueEmail(string role) => $"it-{role}-{Guid.NewGuid():N}@tabormat.test";

    public static async Task<ApiSession> RegisterOrganizerAsync(this TabormatApiFactory factory)
    {
        var email = UniqueEmail("organizer");
        var request = new RegisterRequest
        {
            Email = email,
            Password = Password,
            Role = UserRole.Organizer,
            OrganizationName = "IT Tábory z.s.",
            BillingName = "IT Tábory z.s.",
            Street = "Testovací 1",
            City = "Praha",
            PostalCode = "110 00",
        };
        await RegisterAsync(factory, request);
        return await factory.VerifyEmailAsync(email);
    }

    public static async Task<ApiSession> RegisterParentAsync(this TabormatApiFactory factory)
    {
        var email = UniqueEmail("parent");
        await RegisterAsync(factory, new RegisterRequest
        {
            Email = email,
            Password = Password,
            Role = UserRole.Parent,
        });
        return await factory.VerifyEmailAsync(email);
    }

    /// <summary>
    /// The code of the newest verification e-mail to <paramref name="email"/> (D-059), read from the e-mail's link
    /// (<c>…/auth/verify-email#email=…&amp;code=123456</c>); waits until <paramref name="codeEmails"/> such e-mails arrived.
    /// The e-mail is in the recording queue, or (factories with the real outbox) in the outbox table: there the helper takes
    /// the registration e-mails out of the outbox, as a delivery would, so a test's outbox rows stay those of its own flow.
    /// </summary>
    public static async Task<string> VerificationCodeAsync(this TabormatApiFactory factory, string email, int codeEmails = 1)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var codeMails = factory.EmailQueue.RegistrationEmailsTo(email).Where(m => m.TemplateCode == "email-verification").ToList();
            if (codeMails.Count < codeEmails)
            {
                codeMails = await TakeOutboxCodeEmailsAsync(factory, email, codeEmails);
            }
            if (codeMails.Count >= codeEmails)
            {
                var match = Regex.Match(codeMails[^1].Body, @"code=([0-9]{6})");
                Assert.That(match.Success, Is.True, $"verification e-mail to {email} carries a code link");
                return match.Groups[1].Value;
            }
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"{codeMails.Count} verification e-mail(s) to {email}, expected {codeEmails}.");
            }
            await Task.Delay(25);
        }
    }

    private static async Task<List<EmailMessage>> TakeOutboxCodeEmailsAsync(TabormatApiFactory factory, string email, int codeEmails)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var registrationRows = (await db.EmailOutboxMessages.ToListAsync())
            .Select(row => (Row: row, Message: JsonSerializer.Deserialize<EmailMessage>(row.Payload)!))
            .Where(r => string.Equals(r.Message.To, email, StringComparison.OrdinalIgnoreCase)
                        && RecordingEmailQueue.RegistrationTemplates.Contains(r.Message.TemplateCode))
            .OrderBy(r => r.Row.CreatedAt)
            .ToList();
        var codeMails = registrationRows.Where(r => r.Message.TemplateCode == "email-verification").Select(r => r.Message).ToList();
        if (codeMails.Count >= codeEmails)
        {
            db.EmailOutboxMessages.RemoveRange(registrationRows.Select(r => r.Row));
            await db.SaveChangesAsync();
        }
        return codeMails;
    }

    /// <summary>
    /// Verifies the registered e-mail with the code from its e-mail and the password of the registration (no test bypass,
    /// D-059) and signs in.
    /// </summary>
    public static async Task<ApiSession> VerifyEmailAsync(this TabormatApiFactory factory, string email, string password = Password)
    {
        var code = await factory.VerificationCodeAsync(email);
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Email = email, Code = code, Password = password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"verify {email}: {await response.Content.ReadAsStringAsync()}");
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return new ApiSession(client, email, login.UserId, login.Role.ToString(), login.OrganizerId, password);
    }

    public static async Task<ApiSession> LoginAdminAsync(this TabormatApiFactory factory)
    {
        await factory.EnsureAdminAsync();
        return await factory.LoginAsync(TabormatApiFactory.AdminEmail, TabormatApiFactory.AdminPassword);
    }

    public static async Task<ApiSession> LoginAsync(this TabormatApiFactory factory, string email, string password)
    {
        var anonymous = factory.CreateClient();
        var response = await anonymous.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"login {email}: {await response.Content.ReadAsStringAsync()}");
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return new ApiSession(client, email, login.UserId, login.Role.ToString(), login.OrganizerId, password);
    }

    private static async Task RegisterAsync(TabormatApiFactory factory, RegisterRequest request)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), $"register {request.Email}: {await response.Content.ReadAsStringAsync()}");
    }
}
