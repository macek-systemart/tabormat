using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The mail of the public demo: the sender keeps a copy instead of sending, the routes lead nowhere but to it, and what the sender answered becomes
/// the delivery state „Ukázka – neodesláno“.
/// </summary>
[TestFixture]
public class DemoEmailSenderTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 8, 30, 0, TimeSpan.Zero);

    private TabormatDbContext _db = null!;

    [SetUp]
    public void SetUp() =>
        _db = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [TearDown]
    public void TearDown() => _db.Dispose();

    private DemoEmailSender Create() => new(_db, new FakeTimeProvider(Now), NullLogger<DemoEmailSender>.Instance);

    private static EmailMessage Message(string to = "Jana@Tabormat.test", string? toName = "Jana Nováková", string subject = "Přihláška schválena",
        string body = "<p>Dobrý den,</p><p>přihláška je <strong>schválena</strong>.</p>", params EmailAttachment[] attachments) => new()
    {
        MessageId = Guid.NewGuid(),
        TemplateCode = "application-approved",
        To = to,
        ToName = toName ?? string.Empty,
        Subject = subject,
        Body = body,
        OrganizerId = Guid.NewGuid(),
        Attachments = [.. attachments],
    };

    // A system e-mail to the organizer has no organizer of its route; the copy still says whose it is, or the sample organizer of the demo would read it.
    [Test]
    public async Task ANoticeToAnOrganizer_IsKeptAsHis()
    {
        var message = Message();
        message.OrganizerId = null;
        message.NoticeToOrganizerId = Guid.NewGuid();

        await Create().SendAsync(message);

        Assert.That((await _db.DemoEmails.AsNoTracking().SingleAsync()).OrganizerId, Is.EqualTo(message.NoticeToOrganizerId));
    }

    [Test]
    public async Task Send_KeepsACopy_AndAnswersTheDemoRoute()
    {
        var message = Message(attachments: [new EmailAttachment { FileName = "faktura.pdf", Base64Content = "JVBERi0=", ContentType = "application/pdf" }]);

        var result = await Create().SendAsync(message);
        var tracked = _db.ChangeTracker.Entries<DemoEmail>().Count();

        var copy = await _db.DemoEmails.AsNoTracking().SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(result.Route, Is.EqualTo(EmailRoute.Demo));
            Assert.That(copy.MessageId, Is.EqualTo(message.MessageId));
            Assert.That(copy.OrganizerId, Is.EqualTo(message.OrganizerId));
            Assert.That(copy.Recipients, Is.EqualTo("Jana Nováková <Jana@Tabormat.test>"));
            Assert.That(copy.RecipientsNormalized, Is.EqualTo(";jana@tabormat.test;"), "the address is found whole and without regard to case");
            Assert.That(copy.Subject, Is.EqualTo("Přihláška schválena"));
            Assert.That(copy.HtmlBody, Is.EqualTo(message.Body), "the HTML is kept as it was; it is sanitized when it is read");
            Assert.That(copy.TextBody, Does.Contain("schválena").And.Not.Contain("<"));
            Assert.That(copy.AttachmentNames, Is.EqualTo("faktura.pdf"), "the names only, never the content");
            Assert.That(copy.CreatedAt, Is.EqualTo(Now.UtcDateTime));
            Assert.That(tracked, Is.Zero, "the copy is not left tracked in the context the dispatcher shares");
        });
    }

    [Test]
    public void TheCopy_WithoutAName_HasTheAddressAlone()
    {
        var copy = DemoEmailSender.ToCopy(Message(toName: null), Now.UtcDateTime);

        Assert.Multiple(() =>
        {
            Assert.That(copy.Recipients, Is.EqualTo("Jana@Tabormat.test"));
            Assert.That(copy.AttachmentNames, Is.Null);
        });
    }

    // A copy never fails for its length: an e-mail that cannot be kept would be tried again and again.
    [Test]
    public void TheCopy_CutsEveryTextToItsColumn_AndKeepsTheNamesOfTheAttachmentsOnOneLineEach()
    {
        var longName = new string('a', 300) + ".pdf";
        var message = Message(
            toName: new string('N', 3000),
            subject: new string('S', 900) + "\r\nBcc: x@example.com",
            attachments:
            [
                .. Enumerable.Range(0, 20).Select(i => new EmailAttachment { FileName = $"{i}-{longName}", Base64Content = "", ContentType = "application/pdf" }),
                new EmailAttachment { FileName = "dva\r\nřádky.pdf", Base64Content = "", ContentType = "application/pdf" },
            ]);

        var copy = DemoEmailSender.ToCopy(message, Now.UtcDateTime);

        Assert.Multiple(() =>
        {
            Assert.That(copy.Recipients, Has.Length.EqualTo(DemoEmail.RecipientsMaxLength));
            Assert.That(copy.Subject, Has.Length.EqualTo(DemoEmail.SubjectMaxLength));
            Assert.That(copy.Subject, Does.Not.Contain("\n").And.Not.Contain("\r"));
            Assert.That(copy.AttachmentNames, Has.Length.LessThanOrEqualTo(DemoEmail.AttachmentNamesMaxLength));
            Assert.That(copy.AttachmentNames!.Split(DemoEmail.AttachmentNameSeparator)[0], Is.EqualTo($"0-{longName}"));
        });

        var shortList = DemoEmailSender.ToCopy(Message(attachments: [new EmailAttachment { FileName = "dva\r\nřádky.pdf", Base64Content = "", ContentType = "application/pdf" }]), Now.UtcDateTime);
        Assert.That(shortList.AttachmentNames, Is.EqualTo("dva  řádky.pdf"), "a line break in a name would split it into two names");
    }

    [Test]
    public async Task TheRoutes_OfTheDemo_LeadOnlyToTheCopy()
    {
        var routes = new DemoMailRouteResolver();
        var organizer = Guid.NewGuid();

        var route = await routes.ResolveAsync(organizer, CancellationToken.None);
        var system = await routes.ResolveAsync(null, CancellationToken.None);
        var ownServers = await routes.OrganizersWithOwnSmtpAsync(CancellationToken.None);
        var systemOrganizer = await routes.SystemMailOrganizerAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(routes.InstanceConfigured, Is.True, "nothing waits for the mail to be set up on the demo");
            Assert.That(route, Is.EqualTo(new MailRoute(EmailRoute.Demo, null, organizer)));
            Assert.That(system?.Kind, Is.EqualTo(EmailRoute.Demo));
            Assert.That(ownServers, Is.Empty);
            Assert.That(systemOrganizer, Is.Null);
        });
    }

    [TestCase(EmailRoute.Instance, EmailEventStatus.Sent)]
    [TestCase(EmailRoute.OwnSmtp, EmailEventStatus.SentViaOwnSmtp)]
    [TestCase(EmailRoute.Demo, EmailEventStatus.CapturedInDemo)]
    public void WhatTheSenderAnswered_BecomesTheEventOfTheMessage(EmailRoute route, EmailEventStatus status)
    {
        Assert.That(EmailOutboxDispatcher.DeliveredStatusOf(route), Is.EqualTo(status));
    }
}
