using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Demo;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// The mail of the public demo on the real pipeline: the outbox hands every e-mail to the sender of the demo, which keeps a copy and opens no
// connection, nothing waits for the mail to be set up, and „Odeslaná pošta (ukázka)“ shows each caller what it may read. The demo has a database of its own;
// its callers cannot be made there (a demo registers nobody), so an ordinary host on the same database signs them up and the parents send their applications
// first. The demo host has the real outbox (the hosts of the tests record the queue instead) and an SMTP client that fails the test if anything asks for it.
public class DemoMailTests
{
    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _ordinary = null!;
    private TabormatApiFactory _demo = null!;
    private ApiSession _ordinaryOrganizer = null!;
    private ApiSession _organizer = null!;
    private ApiSession _parentA = null!;
    private ApiSession _parentB = null!;
    private Guid _applicationA;
    private Guid _applicationB;
    private Guid _applicationC;
    private int _handled;
    private static int _smtpClients;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("demo_mail");
        _ordinary = new TabormatApiFactory(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value });
        _ordinaryOrganizer = await _ordinary.RegisterReadyOrganizerAsync();
        var campId = await _ordinaryOrganizer.CreateOpenCampAsync(c => c.Capacity = 100);
        var parentA = await _ordinary.RegisterParentAsync();
        var parentB = await _ordinary.RegisterParentAsync();
        _applicationA = await parentA.SubmitNewApplicationAsync(campId);
        _applicationB = await parentB.SubmitNewApplicationAsync(campId, "Anna");
        _applicationC = await (await _ordinary.RegisterParentAsync()).SubmitNewApplicationAsync(campId, "Cyril");

        // No SMTP server of the instance: an ordinary instance would park the e-mails as waiting for the mail to be set up.
        _demo = DemoHost();
        _organizer = await _demo.LoginAsync(_ordinaryOrganizer.Email, Sessions.Password);
        _parentA = await _demo.LoginAsync(parentA.Email, Sessions.Password);
        _parentB = await _demo.LoginAsync(parentB.Email, Sessions.Password);

        await CampFlow.EnsureAsync(await _organizer.SetStatusResponseAsync(_applicationA, ApplicationStatus.Approved), HttpStatusCode.OK, "approve A");
        await CampFlow.EnsureAsync(await _organizer.SetStatusResponseAsync(_applicationB, ApplicationStatus.Approved), HttpStatusCode.OK, "approve B");

        // The outbox sends it, as the background service does every few seconds.
        using var scope = _demo.Services.CreateScope();
        _handled = await scope.ServiceProvider.GetRequiredService<IEmailOutboxDispatcher>().DispatchPendingAsync(CancellationToken.None);
    }

    /// <summary>A demo on the database of the class with the real outbox and an SMTP client that counts and fails every request for it.</summary>
    private TabormatApiFactory DemoHost(Dictionary<string, string?>? more = null)
    {
        var config = new Dictionary<string, string?>
        {
            [_database.Setting.Key] = _database.Setting.Value,
            ["Demo:Enabled"] = "true",
            ["Instance:AllowMultipleOrganizers"] = "false",
        };
        foreach (var (key, value) in more ?? [])
        {
            config[key] = value;
        }

        return new TabormatApiFactory(config, configureServices: services =>
        {
            services.RemoveAll<IEmailQueueService>();
            services.AddScoped<IEmailQueueService, OutboxEmailQueueService>();
            services.RemoveAll<ISmtpClientWrapper>();
            services.AddTransient<ISmtpClientWrapper>(_ =>
            {
                Interlocked.Increment(ref _smtpClients);
                throw new InvalidOperationException("The demo opened an SMTP connection.");
            });
        });
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _demo.Dispose();
        _ordinary.Dispose();
        await _database.DisposeAsync();
    }

    private Task<ApplicationEmailLog> LogOfAsync(Guid applicationId) =>
        _demo.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking().Where(l => l.ApplicationId == applicationId && l.EmailMessageId != null)
            .OrderByDescending(l => l.SentAt).FirstAsync());

    private Task<DemoEmail> CopyOfAsync(Guid messageId) =>
        _demo.WithDbAsync(db => db.DemoEmails.AsNoTracking().SingleAsync(e => e.MessageId == messageId));

    private static async Task<PaginatedResponse<DemoEmailListItemResponse>> ListAsync(ApiSession session, int pageSize = DemoEmailService.MaxPageSize)
    {
        var response = await session.Client.GetAsync($"/api/demo/emails?page=1&pageSize={pageSize}");
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "list of the demo mail");
        return (await response.Content.ReadFromJsonAsync<PaginatedResponse<DemoEmailListItemResponse>>())!;
    }

    [Test]
    public async Task ApprovingAnApplication_KeepsTheEmail_InsteadOfSendingIt()
    {
        var log = await LogOfAsync(_applicationA);
        var copy = await CopyOfAsync(log.EmailMessageId!.Value);
        var left = await _demo.WithDbAsync(db => db.EmailOutboxMessages.CountAsync(m => m.MessageId == log.EmailMessageId));
        var waiting = await _demo.WithDbAsync(db => db.EmailOutboxMessages.CountAsync(m => m.AwaitsMailSetup));

        Assert.Multiple(() =>
        {
            Assert.That(_handled, Is.GreaterThanOrEqualTo(2), "both approvals were taken from the outbox");
            Assert.That(log.DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.Demo), "the history says the e-mail was kept by the demo, not sent");
            Assert.That(copy.RecipientsNormalized, Is.EqualTo($";{_parentA.Email.ToLowerInvariant()};"));
            Assert.That(copy.Subject, Is.EqualTo(log.Subject));
            Assert.That(copy.HtmlBody, Is.Not.Empty);
            Assert.That(copy.OrganizerId, Is.EqualTo(_organizer.OrganizerId));
            Assert.That(left, Is.Zero, "the row of the outbox is gone like after a sending");
            Assert.That(waiting, Is.Zero, "nothing waits for the mail to be set up on the demo");
            Assert.That(_smtpClients, Is.Zero, "the demo never asks for an SMTP client");
        });
    }

    // Even with the SMTP server of the instance set (Smtp__*), a demo sends nothing through it: the e-mail is kept and no client is asked for.
    [Test]
    public async Task WithTheSmtpServerOfTheInstanceSet_TheDemoStillSendsNothing()
    {
        using var demo = DemoHost(new Dictionary<string, string?>
        {
            ["Smtp:Enabled"] = "true",
            ["Smtp:Host"] = "smtp.instance.example",
            ["Smtp:Port"] = "1025",
            ["Smtp:UseSsl"] = "false",
            ["Smtp:FromEmail"] = "noreply@instance.example",
        });
        var organizer = await demo.LoginAsync(_ordinaryOrganizer.Email, Sessions.Password);
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(_applicationC, ApplicationStatus.Approved), HttpStatusCode.OK, "approve C");

        using (var scope = demo.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IEmailOutboxDispatcher>().DispatchPendingAsync(CancellationToken.None);
        }

        var log = await LogOfAsync(_applicationC);
        var copies = await _demo.WithDbAsync(db => db.DemoEmails.CountAsync(e => e.MessageId == log.EmailMessageId));
        var left = await _demo.WithDbAsync(db => db.EmailOutboxMessages.CountAsync(m => m.MessageId == log.EmailMessageId));
        Assert.Multiple(() =>
        {
            Assert.That(log.DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.Demo));
            Assert.That(copies, Is.EqualTo(1));
            Assert.That(left, Is.Zero);
            Assert.That(_smtpClients, Is.Zero, "the SMTP server of the instance is never used by a demo");
        });
    }

    // The banner „Pošta není nastavená“ and the count of waiting e-mails are for an instance without a way out; the demo has one, its page of the sent mail.
    [Test]
    public async Task TheMailSettingsOfTheDemo_SayTheMailIsSetUp_WithoutAnyServer()
    {
        var response = await _organizer.Client.GetAsync($"/api/organizers/{_organizer.OrganizerId}/mail-settings");
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "mail settings");
        var settings = (await response.Content.ReadFromJsonAsync<MailSettingsResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(settings.MailNotConfigured, Is.False);
            Assert.That(settings.WaitingEmailCount, Is.Zero);
        });
    }

    [Test]
    public async Task TheOrganizer_ReadsTheEmailsOfHisOrganization_ToEveryParent()
    {
        var messageA = (await LogOfAsync(_applicationA)).EmailMessageId!.Value;
        var messageB = (await LogOfAsync(_applicationB)).EmailMessageId!.Value;
        var copyA = await CopyOfAsync(messageA);
        var copyB = await CopyOfAsync(messageB);

        var page = await ListAsync(_organizer);
        var detail = await _organizer.Client.GetFromJsonAsync<DemoEmailDetailResponse>($"/api/demo/emails/{copyB.Id}");

        Assert.Multiple(() =>
        {
            Assert.That(page.Items.Select(e => e.Id), Is.SupersetOf(new[] { copyA.Id, copyB.Id }));
            Assert.That(detail!.Subject, Is.EqualTo(copyB.Subject));
            Assert.That(detail.Html, Is.Not.Empty);
            Assert.That(detail.Recipients, Does.Contain(_parentB.Email));
        });
    }

    [Test]
    public async Task AParent_ReadsOnlyTheEmailsToHisAddress_AndTheOtherIsA404()
    {
        var copyA = await CopyOfAsync((await LogOfAsync(_applicationA)).EmailMessageId!.Value);
        var copyB = await CopyOfAsync((await LogOfAsync(_applicationB)).EmailMessageId!.Value);

        var pageA = await ListAsync(_parentA);
        var pageB = await ListAsync(_parentB);
        var own = await _parentA.Client.GetAsync($"/api/demo/emails/{copyA.Id}");
        var other = await _parentB.Client.GetAsync($"/api/demo/emails/{copyA.Id}");

        Assert.Multiple(async () =>
        {
            Assert.That(pageA.Items.Select(e => e.Id), Does.Contain(copyA.Id).And.Not.Contain(copyB.Id));
            Assert.That(pageA.Items, Has.All.Matches<DemoEmailListItemResponse>(e => e != null && e.Recipients.Contains(_parentA.Email, StringComparison.OrdinalIgnoreCase)));
            Assert.That(pageB.Items.Select(e => e.Id), Does.Contain(copyB.Id).And.Not.Contain(copyA.Id));
            Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "an e-mail of another address is a 404 like one that does not exist");
            Assert.That(await other.ErrorAsync(), Is.EqualTo(DemoEmailService.NotFoundError));
        });
    }

    // The HTML is kept as it was made and sanitized when it is read; a copy put in directly stands for any e-mail a template could produce.
    [Test]
    public async Task TheDetail_GivesTheHtmlSanitized()
    {
        var risky = new DemoEmail
        {
            Id = Guid.NewGuid(),
            MessageId = Guid.NewGuid(),
            Recipients = _parentA.Email,
            RecipientsNormalized = $";{_parentA.Email.ToLowerInvariant()};",
            Subject = "e2e-skript",
            HtmlBody = "<p onclick=\"steal()\">Ahoj</p><script>alert(1)</script><img src=\"https://tracker.example/x.gif\" onerror=\"steal()\">",
            CreatedAt = DateTime.UtcNow,
        };
        await _demo.WithDbAsync(async db =>
        {
            db.DemoEmails.Add(risky);
            await db.SaveChangesAsync();
        });

        var detail = await _parentA.Client.GetFromJsonAsync<DemoEmailDetailResponse>($"/api/demo/emails/{risky.Id}");

        Assert.Multiple(() =>
        {
            Assert.That(detail!.Html, Does.Contain("Ahoj"));
            Assert.That(detail.Html, Does.Not.Contain("<script").And.Not.Contain("onclick").And.Not.Contain("onerror"));
        });
    }

    [Test]
    public async Task OutsideADemo_EveryCallIsA404_AfterTheSignIn()
    {
        var copyA = await CopyOfAsync((await LogOfAsync(_applicationA)).EmailMessageId!.Value);

        var list = await _ordinaryOrganizer.Client.GetAsync("/api/demo/emails");
        var detail = await _ordinaryOrganizer.Client.GetAsync($"/api/demo/emails/{copyA.Id}");
        var anonymous = await _ordinary.CreateClient().GetAsync("/api/demo/emails");

        Assert.Multiple(async () =>
        {
            Assert.That(list.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await list.ErrorAsync(), Is.EqualTo(DemoEmailService.NotADemoError));
            Assert.That(detail.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the copies in the database are not read outside a demo");
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }
}
