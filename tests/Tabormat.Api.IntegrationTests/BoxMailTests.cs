using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MimeKit;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The mail of the box as it really is: <c>Instance:AllowMultipleOrganizers</c> off, no <c>Smtp__*</c>, the organization and its SMTP server made by the
/// first-run setup, and nothing stubbed on the way from the setup to the wire (the real tester of the connection, the real outbox and dispatcher, the real
/// route and the real MailKit client, which talk to an SMTP server of the test on the loopback). The other mail tests replace the queue, the tester or the route,
/// so none of them proves that a parent who registers on a box gets the code from the address the owner typed in the wizard.
/// </summary>
public class BoxMailTests
{
    private const string OwnerPassword = "Silne-heslo-majitele-1!";
    private const string SmtpPassword = "Heslo-k-serveru-1!";
    private const string SmtpLogin = "tabor@orlici.example";
    private const string FromEmail = "tabor@orlici.example";
    private const string FromName = "Tábor Slunce";

    private ScriptedSmtpServer _smtp = null!;
    private BoxFactory _factory = null!;
    private string _database = null!;

    [SetUp]
    public void SetUp()
    {
        _smtp = new ScriptedSmtpServer { AdvertiseAuth = true };
        _database = $"box_mail_{Guid.NewGuid():N}";
        _factory = new BoxFactory(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = new NpgsqlConnectionStringBuilder(PostgresContainer.ConnectionString) { Database = _database }.ConnectionString,
            // The box: one organization, no SMTP server of the instance (nothing from Smtp__*).
            ["Instance:AllowMultipleOrganizers"] = "false",
            // Loopback and a port outside the standard ones, and a server without a certificate (the test server has none); the rest is production.
            ["MailSecurity:AllowPrivateHosts"] = "true",
        });
    }

    [TearDown]
    public async Task TearDown()
    {
        _factory.Dispose();
        await _smtp.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(PostgresContainer.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    /// <summary>The pipeline of <see cref="TabormatApiFactory"/> with the real outbox instead of the recording queue; the tester, the resolver of hosts and the sender are the real ones.</summary>
    private sealed class BoxFactory(Dictionary<string, string?> config) : TabormatApiFactory(config)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailQueueService>();
                services.AddScoped<IEmailQueueService, OutboxEmailQueueService>();
            });
        }
    }

    private SetupSendCodeRequest Wizard(string ownerEmail) => new()
    {
        SetupToken = TabormatApiFactory.SetupToken,
        OrganizationName = "Orlíci Jihlava z. s.",
        ICO = "12345678",
        Street = "Hlavní 1",
        City = "Jihlava",
        PostalCode = "586 01",
        OwnerEmail = ownerEmail,
        Password = OwnerPassword,
        SmtpHost = IPAddress.Loopback.ToString(),
        SmtpPort = _smtp.Port,
        SmtpSecurity = OwnSmtpSecurity.StartTls,
        SmtpUsername = SmtpLogin,
        SmtpPassword = SmtpPassword,
        FromEmail = FromEmail,
        FromName = FromName,
    };

    private static MimeMessage Parse(string data) => MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(data)));

    private static IEnumerable<string> Envelope(ScriptedSmtpServer server, string verb) =>
        server.Commands.Where(c => c.StartsWith(verb, StringComparison.OrdinalIgnoreCase));

    /// <summary>The wizard as the owner goes through it: the code is sent through the server he typed in, read from the message that arrived there and entered.</summary>
    private async Task<(string OwnerEmail, Guid OrganizerId)> SetUpTheBoxAsync()
    {
        var ownerEmail = Sessions.UniqueEmail("owner");
        var send = await _factory.CreateClient().PostAsJsonAsync("/api/setup/smtp-test", Wizard(ownerEmail));
        Assert.That(send.StatusCode, Is.EqualTo(HttpStatusCode.OK), await send.ErrorAsync());
        Assert.That((await send.Content.ReadFromJsonAsync<SetupSendCodeResponse>())!.Success, Is.True, "the test server took the message");

        var arrived = Parse(_smtp.Messages.Single());
        var code = Regex.Match(arrived.Subject ?? string.Empty, @"[0-9]{6}");
        Assert.That(code.Success, Is.True, "the code is in the message that arrived at the server of the owner");

        var complete = await _factory.CreateClient().PostAsJsonAsync("/api/setup/complete",
            new SetupCompleteRequest { SetupToken = TabormatApiFactory.SetupToken, OwnerEmail = ownerEmail, Code = code.Value });
        Assert.That(complete.StatusCode, Is.EqualTo(HttpStatusCode.OK), await complete.ErrorAsync());
        return (ownerEmail, (await complete.Content.ReadFromJsonAsync<LoginResponse>())!.OrganizerId!.Value);
    }

    [Test]
    public async Task Setup_SendsTheCodeThroughTheServerOfTheWizard_AndLeavesAnOrganizerWithAVerifiedServer()
    {
        var (ownerEmail, _) = await SetUpTheBoxAsync();

        var arrived = Parse(_smtp.Messages.Single());
        using var scope = _factory.Services.CreateScope();
        var routes = scope.ServiceProvider.GetRequiredService<IMailRouteResolver>();
        var systemRoute = await routes.ResolveAsync(null, CancellationToken.None);
        Assert.Multiple(async () =>
        {
            Assert.That(scope.ServiceProvider.GetRequiredService<IOptions<InstanceSettings>>().Value.AllowMultipleOrganizers, Is.False, "the box");
            Assert.That(scope.ServiceProvider.GetRequiredService<IOptions<SmtpSettings>>().Value.IsConfigured, Is.False, "no Smtp__* of the instance");
            Assert.That(routes.InstanceConfigured, Is.False);
            Assert.That(arrived.From.Mailboxes.Single().Address, Is.EqualTo(FromEmail));
            Assert.That(arrived.To.Mailboxes.Single().Address, Is.EqualTo(ownerEmail));
            Assert.That(Envelope(_smtp, "MAIL FROM").Single(), Does.Contain($"<{FromEmail}>"));
            Assert.That(Envelope(_smtp, "RCPT TO").Single(), Does.Contain($"<{ownerEmail}>"));
            Assert.That(systemRoute?.Kind, Is.EqualTo(EmailRoute.OwnSmtp), "a system e-mail of the closed instance goes through the server of its only organizer");
            Assert.That(await _factory.WithDbAsync(db => db.Organizers.CountAsync()), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AParentWhoRegisters_GetsTheVerificationCodeFromTheAddressOfTheOwner_ThroughTheServerOfTheOwner()
    {
        await SetUpTheBoxAsync();
        var parentEmail = Sessions.UniqueEmail("parent");

        var register = await _factory.CreateClient().PostAsJsonAsync("/api/auth/register",
            new RegisterRequest { Email = parentEmail, Password = Sessions.Password, Role = UserRole.Parent });
        Assert.That(register.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await register.ErrorAsync());

        // The outbox sends it, as the background service does every few seconds.
        using (var scope = _factory.Services.CreateScope())
        {
            var handled = await scope.ServiceProvider.GetRequiredService<IEmailOutboxDispatcher>().DispatchPendingAsync(CancellationToken.None);
            Assert.That(handled, Is.EqualTo(1), "the verification e-mail is the only one in the outbox");
        }

        // Messages[0] is the code of the wizard; the second one is the e-mail to the parent.
        var arrived = _smtp.Messages;
        Assert.That(arrived, Has.Count.EqualTo(2));
        var verification = Parse(arrived[1]);
        var code = Regex.Match(verification.HtmlBody ?? verification.TextBody ?? string.Empty, @"code=([0-9]{6})");
        Assert.Multiple(async () =>
        {
            Assert.That(verification.From.Mailboxes.Single().Address, Is.EqualTo(FromEmail), "From is the address the owner typed in the wizard, not a made-up one");
            Assert.That(verification.From.Mailboxes.Single().Name, Is.EqualTo(FromName));
            Assert.That(verification.To.Mailboxes.Single().Address, Is.EqualTo(parentEmail));
            Assert.That(Envelope(_smtp, "MAIL FROM").Last(), Does.Contain($"<{FromEmail}>"), "the envelope sender is the same address");
            Assert.That(Envelope(_smtp, "RCPT TO").Last(), Does.Contain($"<{parentEmail}>"));
            Assert.That(code.Success, Is.True, "the message carries the code of the link");
            Assert.That(await _factory.WithDbAsync(db => db.EmailOutboxMessages.CountAsync()), Is.Zero, "the server took it, so the row is gone");
        });

        // The code that came through the server of the owner is the one the account is verified with.
        var verify = await _factory.CreateClient().PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Email = parentEmail, Code = code.Groups[1].Value, Password = Sessions.Password });
        Assert.That(verify.StatusCode, Is.EqualTo(HttpStatusCode.OK), await verify.ErrorAsync());
    }
}
