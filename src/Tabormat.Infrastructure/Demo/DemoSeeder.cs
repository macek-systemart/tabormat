using System.Buffers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MimeKit;
using MimeKit.Utils;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared.Enums;
using Tabormat.Shared.DTOs;

namespace Tabormat.Infrastructure.Demo;

/// <summary>What one seed made (only counts: the log of the demo never says a password or a name).</summary>
public sealed record DemoSeedSummary(int Users, int Events, int Applications, int Invoices, int InboxMessages);

/// <summary>
/// The demo data of an empty database (<see cref="DemoData"/>). The accounts and the organization are written directly (a demo registers nobody),
/// everything else goes through the services of the application as the organizer and the parents would do it in the app (<see cref="DemoSteps"/>), each step
/// in a scope of its own as one request; a service that refuses a step stops the seed with the name of the step. What no service makes in the past (the event that is over, the
/// moments the applications were sent) is moved back at the end. The e-mails the services queue stay in the outbox for the dispatcher.
/// </summary>
internal sealed class DemoSeeder(IServiceScopeFactory scopes, TimeProvider time, ILogger<DemoSeeder> logger)
{
    private readonly ScopePerStepRunner _runner = new(scopes);

    public async Task<DemoSeedSummary> SeedAsync(CancellationToken cancellationToken = default)
    {
        var calendar = DemoCalendar.At(time.GetUtcNow().UtcDateTime);
        // One hash for all: they share the published password, and a hash of the production work factor takes a while.
        var passwordHash = await _runner.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IPasswordHasher>().HashPassword(DemoAccounts.Password)));
        var organization = await _runner.RunAsync(sp => DemoOrganization.CreateAsync(
            sp.GetRequiredService<TabormatDbContext>(),
            new DemoOrganizationDraft(DemoData.OrganizationName, DemoData.ShortName, BrandColor: null, DemoData.OrganizerEmail, MailPrefix: string.Empty, DemoData.Families),
            passwordHash, time.GetUtcNow().UtcDateTime, cancellationToken));
        var steps = new DemoSteps(_runner, organization, calendar);
        var organizer = organization.OrganizerUserId;

        await steps.SetUpOrganizationAsync(cancellationToken);

        var events = new Dictionary<DemoEventKey, DemoMadeEvent>();
        foreach (var definition in DemoData.Events)
        {
            events[definition.Key] = await steps.CreateEventAsync(definition, cancellationToken);
        }

        foreach (var (name, body) in DemoData.ReplySnippets)
        {
            await steps.Step($"rychlá odpověď {name}", sp => sp.GetRequiredService<IReplySnippetService>()
                .CreateAsync(organization.OrganizerId, organizer, false, name, body, null, cancellationToken));
        }

        var insurers = await steps.InsurersAsync(cancellationToken);
        var applications = new Dictionary<string, DemoMadeApplication>();
        foreach (var row in DemoData.Applications)
        {
            applications[row.Key] = await steps.SendAsync(row, events[row.Event], insurers, cancellationToken);
        }

        var invoices = 0;
        foreach (var row in DemoData.Applications)
        {
            invoices += await steps.DecideAsync(row, applications[row.Key], cancellationToken);
        }

        // A parent cancels a place of the full trip, and the organizer offers it to the first who waits.
        foreach (var row in DemoData.Applications.Where(r => r.State == DemoState.Cancelled))
        {
            await steps.Step($"{row.Key}: zrušení", sp => sp.GetRequiredService<IApplicationLifecycleService>()
                .CancelApplicationAsync(applications[row.Key].ApplicationId, organization.ParentOf(row), false, cancellationToken));
        }

        foreach (var row in DemoData.Applications.Where(r => r.State == DemoState.Offered))
        {
            await steps.Step($"{row.Key}: nabídka místa", sp => sp.GetRequiredService<IWaitlistService>()
                .OfferPlaceAsync(applications[row.Key].ApplicationId, organizer, false, cancellationToken));
        }

        foreach (var row in DemoData.Applications.Where(r => r.ChangeRequest))
        {
            await steps.RequestChangeAsync(row, applications[row.Key], insurers, cancellationToken);
        }

        var inbox = await ReceiveMailAsync(organization.OrganizerId, applications["summer-adam"].ApplicationId, cancellationToken);

        await steps.Step("minulá akce: zavření registrace", sp => sp.GetRequiredService<ICampService>().ToggleRegistrationAsync(
            events[DemoEventKey.Past].CampId, organizer, false, new ToggleRegistrationRequest { IsOpen = false }, cancellationToken));
        await MovePastEventBackAsync(events[DemoEventKey.Past].CampId, calendar, cancellationToken);
        await steps.MoveApplicationsBackAsync(DemoData.Applications, applications, cancellationToken);

        var expectedOverdue = DemoData.Applications.Count(r => r.Invoice == DemoInvoice.Overdue);
        var overdue = await _runner.RunAsync(sp => sp.GetRequiredService<IOverdueInvoiceService>().ProcessOverdueInvoicesAsync(cancellationToken));
        if (overdue != expectedOverdue)
        {
            throw new InvalidOperationException($"Demo seed: {overdue} invoices became overdue, {expectedOverdue} expected.");
        }

        var summary = new DemoSeedSummary(
            organization.Parents.Count + 1, events.Count, applications.Count, invoices, inbox);
        logger.LogInformation(
            "Demo data seeded: {Users} accounts, {Events} events, {Applications} applications, {Invoices} invoices, {InboxMessages} messages in the mailbox",
            summary.Users, summary.Events, summary.Applications, summary.Invoices, summary.InboxMessages);
        return summary;
    }

    // Two messages in the organizer's mailbox, stored as a download from it would store them and processed at once: a reply of a parent to the invoice the
    // demo sent (the thread assigns it to the application) and a message of somebody who is no parent.
    private async Task<int> ReceiveMailAsync(Guid organizerId, Guid invoicedApplicationId, CancellationToken cancellationToken)
    {
        var sent = await _runner.RunAsync(sp => sp.GetRequiredService<TabormatDbContext>().ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.ApplicationId == invoicedApplicationId && l.TemplateCode == "invoice_sent" && l.EmailMessageId != null)
            .Select(l => new { l.EmailMessageId, l.Subject })
            .SingleAsync(cancellationToken));
        var parent = DemoData.Family("rodic2");
        var now = time.GetUtcNow();

        var reply = new MimeMessage();
        reply.From.Add(new MailboxAddress($"{parent.FirstName} {parent.LastName}", parent.Email));
        reply.To.Add(new MailboxAddress(DemoData.OrganizationName, DemoData.OrganizerEmail));
        reply.Subject = $"Re: {sent.Subject}";
        reply.MessageId = MimeUtils.GenerateMessageId(DemoAccounts.Domain);
        reply.InReplyTo = $"{sent.EmailMessageId!.Value:N}@{DemoAccounts.Domain}";
        reply.References.Add(reply.InReplyTo);
        reply.Date = now.AddHours(-3);
        reply.Body = new TextPart("plain")
        {
            Text = "Dobrý den,\n\nfakturu jsme dostali, děkujeme. Můžeme ji zaplatit ve dvou splátkách, polovinu teď a zbytek do konce příštího měsíce?\n\n" +
                   $"S pozdravem\n{parent.FirstName} {parent.LastName}",
        };

        var other = new MimeMessage();
        other.From.Add(new MailboxAddress("Srub U Rybníka", "rezervace@srub-u-rybnika.test"));
        other.To.Add(new MailboxAddress(DemoData.OrganizationName, DemoData.OrganizerEmail));
        other.Subject = "Potvrzení rezervace srubu";
        other.MessageId = MimeUtils.GenerateMessageId("srub-u-rybnika.test");
        other.Date = now.AddDays(-1);
        other.Body = new TextPart("plain")
        {
            Text = "Dobrý den,\n\npotvrzujeme rezervaci srubu na víkendovou výpravu. Klíče si prosím vyzvedněte v pátek od 16 hodin u správce. " +
                   "Dřevo na oheň je připravené pod přístřeškem.\n\nS pozdravem\nJiří Malý, Srub U Rybníka",
        };

        await using (var scope = scopes.CreateAsyncScope())
        {
            var writer = scope.ServiceProvider.GetRequiredService<InboundMessageWriter>();
            foreach (var message in new[] { other, reply })
            {
                using var raw = new MemoryStream();
                await message.WriteToAsync(raw, cancellationToken);
                await writer.SaveAsync(
                    new InboundMessageDraft { OrganizerId = organizerId, Source = InboundMessageSource.Imap },
                    new ReadOnlySequence<byte>(raw.ToArray()),
                    inTransaction: null,
                    cancellationToken);
            }
        }

        var processor = await _runner.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IInboundMailProcessor>()));
        for (var round = 0; round < 10 && await processor.ProcessPendingAsync(cancellationToken) > 0; round++)
        {
        }

        var stored = await _runner.RunAsync(sp => sp.GetRequiredService<TabormatDbContext>().InboundEmails.CountAsync(e => e.OrganizerId == organizerId, cancellationToken));
        if (stored != 2)
        {
            throw new InvalidOperationException($"Demo seed: {stored} messages reached the mailbox, 2 expected.");
        }

        return stored;
    }

    // No service makes an event in the past, so the one that is over is made in the future and moved to its days.
    private Task MovePastEventBackAsync(Guid campId, DemoCalendar calendar, CancellationToken cancellationToken) => _runner.RunAsync(sp =>
    {
        var (start, end) = calendar.Times(DemoEventKey.Past, whenMade: false);
        return sp.GetRequiredService<TabormatDbContext>().Camps.Where(c => c.Id == campId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.StartDate, start).SetProperty(c => c.EndDate, end), cancellationToken);
    });
}
