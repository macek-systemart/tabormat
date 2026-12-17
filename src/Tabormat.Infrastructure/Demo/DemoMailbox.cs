using System.Buffers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using MimeKit.Utils;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Demo;

/// <summary>
/// The mailbox of the demo: two conversations of several messages. The one with a parent starts with the invoice the demo sent, so its messages belong to the application; the other is with somebody who
/// is no parent. The received messages are stored as a download of the mailbox would store them and processed at once, the answers go through the service of the mailbox: the threads are the ones the
/// application makes itself. Only the moments are set afterwards, no service makes a message in the past.
/// </summary>
internal sealed class DemoMailbox(
    IServiceScopeFactory scopes, IDemoStepRunner runner, DemoSteps steps, DemoOrganization organization, DateTimeOffset now)
{
    /// <summary>The messages received in both conversations (the answers are not messages of the mailbox).</summary>
    private const int Received = 5;

    private static readonly TimeSpan InvoiceAge = TimeSpan.FromDays(6);

    private sealed record Contact(string Name, string Address, string Domain);

    /// <summary>What an answer points to: the message before it and all that came before that one.</summary>
    private sealed record Thread(string Subject, IReadOnlyList<string> MessageIds);

    /// <summary>Returns the number of messages in the mailbox.</summary>
    public async Task<int> FillAsync(Guid invoicedApplicationId, CancellationToken cancellationToken)
    {
        await TalkAboutTheInvoiceAsync(invoicedApplicationId, cancellationToken);
        await TalkAboutTheCabinAsync(cancellationToken);

        var stored = await runner.RunAsync(sp => sp.GetRequiredService<TabormatDbContext>().InboundEmails
            .CountAsync(e => e.OrganizerId == organization.OrganizerId, cancellationToken));
        return stored == Received
            ? stored
            : throw new InvalidOperationException($"Demo seed: {stored} messages reached the mailbox, {Received} expected.");
    }

    private async Task TalkAboutTheInvoiceAsync(Guid applicationId, CancellationToken cancellationToken)
    {
        await MoveInvoiceBackAsync(applicationId, cancellationToken);
        var sent = await runner.RunAsync(sp => sp.GetRequiredService<TabormatDbContext>().ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.ApplicationId == applicationId && l.TemplateCode == "invoice_sent" && l.EmailMessageId != null)
            .Select(l => new { l.EmailMessageId, l.Subject })
            .SingleAsync(cancellationToken));
        var family = DemoData.Family("rodic2");
        var parent = new Contact($"{family.FirstName} {family.LastName}", family.Email, DemoAccounts.Domain);
        var thread = new Thread($"Re: {sent.Subject}", [SentMessageId(sent.EmailMessageId!.Value)]);

        (var question, thread) = await ReceiveAsync(parent, thread, TimeSpan.FromDays(5),
            "Dobrý den,\n\nfakturu jsme dostali, děkujeme. Můžeme ji zaplatit ve dvou splátkách, polovinu teď a zbytek do konce příštího měsíce?\n\n" +
            $"S pozdravem\n{parent.Name}", null, cancellationToken);
        thread = await AnswerAsync(question, thread, TimeSpan.FromDays(5) - TimeSpan.FromHours(3),
            "Dobrý den,\n\nsplátky jsou v pořádku. První polovinu prosím pošlete do splatnosti faktury a druhou do konce příštího měsíce, obě se stejným variabilním symbolem.",
            cancellationToken);

        (question, thread) = await ReceiveAsync(parent, thread, TimeSpan.FromDays(3),
            "Dobrý den,\n\nděkujeme, první polovinu pošleme v pátek. Zaměstnavatel nám na tábor přispívá, v příloze je jeho formulář. Mohli byste nám ho prosím potvrdit?\n\n" +
            $"S pozdravem\n{parent.Name}\n\n" +
            "> splátky jsou v pořádku. První polovinu prosím pošlete do splatnosti faktury\n> a druhou do konce příštího měsíce, obě se stejným variabilním symbolem.",
            ("prispevek-zamestnavatele.pdf", DemoSteps.MinimalPdf("Prispevek zamestnavatele na tabor (fiktivni dokument ukazky)")), cancellationToken);
        thread = await AnswerAsync(question, thread, TimeSpan.FromDays(2),
            "Dobrý den,\n\nformulář potvrdíme a pošleme vám ho do konce týdne. Kdyby zaměstnavatel chtěl ještě něco, stačí odpovědět na tento e-mail.",
            cancellationToken);

        await ReceiveAsync(parent, thread, TimeSpan.FromHours(3),
            "Dobrý den,\n\nmoc děkujeme. Ještě jeden dotaz: může si Adam vzít na tábor kytaru?\n\n" + $"S pozdravem\n{parent.Name}", null, cancellationToken);
    }

    private async Task TalkAboutTheCabinAsync(CancellationToken cancellationToken)
    {
        var cabin = new Contact("Srub U Rybníka", "rezervace@srub-u-rybnika.test", "srub-u-rybnika.test");
        var (confirmation, thread) = await ReceiveAsync(cabin, new Thread("Potvrzení rezervace srubu", []), TimeSpan.FromDays(4),
            "Dobrý den,\n\npotvrzujeme rezervaci srubu na víkendovou výpravu. Klíče si prosím vyzvedněte v pátek od 16 hodin u správce. " +
            "Dřevo na oheň je připravené pod přístřeškem.\n\nS pozdravem\nJiří Malý, Srub U Rybníka", null, cancellationToken);
        thread = await AnswerAsync(confirmation, thread with { Subject = $"Re: {thread.Subject}" }, TimeSpan.FromDays(4) - TimeSpan.FromHours(5),
            "Dobrý den,\n\nděkujeme za potvrzení. Přijedeme až kolem šesté, bude správce ještě na místě? A vejde se k srubu přívěs s vybavením?", cancellationToken);
        await ReceiveAsync(cabin, thread, TimeSpan.FromDays(1),
            "Dobrý den,\n\nsprávce na vás počká do 19 hodin. Přívěs můžete nechat na louce za srubem, jen prosím nezastavte cestu k rybníku.\n\n" +
            "S pozdravem\nJiří Malý, Srub U Rybníka", null, cancellationToken);
    }

    private async Task<(Guid EmailId, Thread Thread)> ReceiveAsync(
        Contact from, Thread thread, TimeSpan age, string text, (string FileName, byte[] Content)? attachment, CancellationToken cancellationToken)
    {
        var at = now - age;
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(from.Name, from.Address));
        message.To.Add(new MailboxAddress(DemoData.OrganizationName, DemoData.OrganizerEmail));
        message.Subject = thread.Subject;
        message.MessageId = MimeUtils.GenerateMessageId(from.Domain);
        if (thread.MessageIds is [.., var last])
        {
            message.InReplyTo = last;
            foreach (var id in thread.MessageIds)
            {
                message.References.Add(id);
            }
        }

        message.Date = at;
        var body = new BodyBuilder { TextBody = text };
        if (attachment is { } file)
        {
            body.Attachments.Add(file.FileName, file.Content);
        }

        message.Body = body.ToMessageBody();

        await using (var scope = scopes.CreateAsyncScope())
        {
            using var raw = new MemoryStream();
            await message.WriteToAsync(raw, cancellationToken);
            await scope.ServiceProvider.GetRequiredService<InboundMessageWriter>().SaveAsync(
                new InboundMessageDraft { OrganizerId = organization.OrganizerId, Source = InboundMessageSource.Imap },
                new ReadOnlySequence<byte>(raw.ToArray()),
                inTransaction: null,
                cancellationToken);
        }

        var processor = await runner.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IInboundMailProcessor>()));
        for (var round = 0; round < 10 && await processor.ProcessPendingAsync(cancellationToken) > 0; round++)
        {
        }

        var emailId = await runner.RunAsync(async sp =>
        {
            var emails = sp.GetRequiredService<TabormatDbContext>().InboundEmails.Where(e => e.OrganizerId == organization.OrganizerId && e.MessageIdHeader == message.MessageId);
            await emails.ExecuteUpdateAsync(s => s.SetProperty(e => e.ReceivedAt, at.UtcDateTime), cancellationToken);
            return await emails.Select(e => e.Id).SingleAsync(cancellationToken);
        });
        return (emailId, thread with { MessageIds = [.. thread.MessageIds, message.MessageId] });
    }

    // The organizer reads the message and answers it, at the moment the conversation has the answer.
    private async Task<Thread> AnswerAsync(Guid emailId, Thread thread, TimeSpan age, string text, CancellationToken cancellationToken)
    {
        var at = (now - age).UtcDateTime;
        await steps.Step("pošta: přečtení", sp => sp.GetRequiredService<IInboxService>()
            .UpdateAsync(organization.OrganizerId, organization.OrganizerUserId, false, emailId, new UpdateInboxMessageRequest { IsRead = true }, cancellationToken));
        var reply = await steps.Step("pošta: odpověď", sp => sp.GetRequiredService<IInboxReplyService>()
            .ReplyAsync(organization.OrganizerId, organization.OrganizerUserId, false, emailId, new InboxReplyRequest { Body = text }, null, cancellationToken));
        await runner.RunAsync(async sp =>
        {
            var db = sp.GetRequiredService<TabormatDbContext>();
            await db.InboundEmails.Where(e => e.Id == emailId).ExecuteUpdateAsync(s => s.SetProperty(e => e.ReadAt, at.AddMinutes(-10)), cancellationToken);
            await db.InboundEmailReplies.Where(r => r.EmailMessageId == reply.MessageId).ExecuteUpdateAsync(s => s.SetProperty(r => r.SentAt, at), cancellationToken);
            return await db.ApplicationEmailLogs.Where(l => l.EmailMessageId == reply.MessageId).ExecuteUpdateAsync(s => s.SetProperty(l => l.SentAt, at), cancellationToken);
        });
        return thread with { MessageIds = [.. thread.MessageIds, SentMessageId(reply.MessageId)] };
    }

    // The invoice and the e-mails about the application before the conversation that goes on from them.
    private Task MoveInvoiceBackAsync(Guid applicationId, CancellationToken cancellationToken) => runner.RunAsync(async sp =>
    {
        var db = sp.GetRequiredService<TabormatDbContext>();
        await db.Invoices.Where(i => i.ApplicationId == applicationId).ExecuteUpdateAsync(
            s => s.SetProperty(i => i.CreatedAt, i => i.CreatedAt - InvoiceAge).SetProperty(i => i.IssuedAt, i => i.IssuedAt - InvoiceAge).SetProperty(i => i.SentAt, i => i.SentAt - InvoiceAge),
            cancellationToken);
        return await db.ApplicationEmailLogs.Where(l => l.ApplicationId == applicationId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.SentAt, l => l.SentAt - InvoiceAge), cancellationToken);
    });

    // The Message-Id a sent e-mail leaves with (the demo sends nothing, it only keeps a copy).
    private static string SentMessageId(Guid id) => $"{id:N}@{DemoAccounts.Domain}";
}
