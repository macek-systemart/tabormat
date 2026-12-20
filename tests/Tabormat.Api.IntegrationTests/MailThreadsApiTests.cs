using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The mail by conversations end to end over PostgreSQL: an e-mail the application sent, the answer of the parent through the processing of the mailbox, the answer of the organizer through the API
/// and so on; then the lists, their filters and pages, and what deleting a message and erasing the parent leave. What a thread counts is in <c>MailThreadServiceTests</c>, who may read it in the
/// matrix (<c>AuthzMatrix</c>).
/// </summary>
public class MailThreadsApiTests
{
    private const string OwnMailbox = "tabor@poradatel.example.test";

    private const string Answer = "Dobrý den, kytaru ať si přibalí.";

    private readonly ScriptedSenderVerifier _verifier = new();

    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;
    private Guid _campId;

    private string ThreadsUrl => $"/api/organizers/{_organizer.OrganizerId}/inbox/threads";

    [OneTimeSetUp]
    public async Task StartHost()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(
            InboundMailTestDelivery.Config(_root), configureServices: services => services.Replace(ServiceDescriptor.Singleton<ISenderVerifier>(_verifier)));
        await _factory.WithDbAsync(db => db.InboundMessages
            .Where(m => m.Status == InboundMessageStatus.Received || m.Status == InboundMessageStatus.Processing)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Status, InboundMessageStatus.Failed).SetProperty(m => m.LastError, "TestLeftover")));
    }

    [OneTimeTearDown]
    public void StopHost()
    {
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // A mailbox of its own for every test: the lists are read whole.
    [SetUp]
    public async Task SetUp()
    {
        _organizer = await _factory.RegisterReadyOrganizerAsync();
        _campId = await _organizer.CreateOpenCampAsync();
    }

    // ---------- helpers ----------

    private async Task<T> GetAsync<T>(string url)
    {
        using var response = await _organizer.Client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{url}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private Task<PaginatedResponse<MailThreadSummaryResponse>> ListAsync(string query = "") => GetAsync<PaginatedResponse<MailThreadSummaryResponse>>($"{ThreadsUrl}?{query}");

    private Task<MailThreadResponse> ReadAsync(Guid threadId, string query = "") => GetAsync<MailThreadResponse>($"{ThreadsUrl}/{threadId}?{query}");

    /// <summary>A message that comes to the mailbox, through the queue and the processor.</summary>
    private async Task<InboundEmail> ReceiveAsync(string from, string subject, string text, Guid? answers = null, string? messageId = null, params string[] references)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse($"Jana Nováková <{from}>"));
        message.To.Add(MailboxAddress.Parse(OwnMailbox));
        message.Subject = subject;
        message.MessageId = messageId ?? $"{Guid.NewGuid():N}@mail.example.test";
        if (answers is { } id)
        {
            message.InReplyTo = $"{id:N}@smtp.tabormat.test";
        }

        foreach (var reference in references)
        {
            message.References.Add(reference);
        }

        message.Body = new TextPart("plain") { Text = text };
        message.Prepare(EncodingConstraint.SevenBit);
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        var stored = await _factory.StoreInboundAsync(_organizer.OrganizerId!.Value, Encoding.UTF8.GetString(stream.ToArray()));
        await _factory.DrainInboundAsync();
        return await _factory.WithDbAsync(db => db.InboundEmails.AsNoTracking().SingleAsync(e => e.InboundMessageId == stored.Id));
    }

    private async Task<Guid> AnswerAsync(Guid emailId, string body)
    {
        using var form = new MultipartFormDataContent { { new StringContent(body), "Body" } };
        using var response = await _organizer.Client.PostAsync($"/api/organizers/{_organizer.OrganizerId}/inbox/{emailId}/reply", form);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<InboxReplyResponse>())!.MessageId;
    }

    /// <summary>The confirmation of an application, the question of the parent, the answer of the organizer and the thanks of the parent.</summary>
    private async Task<(ApiSession Parent, Guid ApplicationId, Guid ThreadId, InboundEmail Question, InboundEmail Thanks)> TalkAsync()
    {
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(_campId, "Matyáš");
        var confirmation = await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking().Where(l => l.ApplicationId == applicationId).OrderBy(l => l.SentAt).FirstAsync());
        var question = await ReceiveAsync(parent.Email, "Re: Přihláška", "Může si vzít kytaru?", answers: confirmation.EmailMessageId);
        var answer = await AnswerAsync(question.Id, Answer);
        var thanks = await ReceiveAsync(parent.Email, "Re: Přihláška", "Děkujeme!", answers: answer);
        return (parent, applicationId, confirmation.ThreadKey, question, thanks);
    }

    // ---------- tests ----------

    [Test]
    public async Task SharedContact_DoesNotLinkTwoFamilies_AndRepliesAreKnownOnlyInTheirOwnThread()
    {
        var contact = Sessions.UniqueEmail("contact");
        var ids = new List<Guid>();
        foreach (var name in new[] { "Jana", "Ema" })
        {
            var parent = await _factory.RegisterParentAsync();
            ids.Add(await parent.SubmitNewApplicationAsync(_campId, name));
            await _factory.WithDbAsync(async db =>
            {
                db.ParentProfiles.Add(new ParentProfile { UserId = parent.UserId, ContactEmail = contact });
                return await db.SaveChangesAsync();
            });
        }
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Výprava"), "Subject" }, { new StringContent("Odjezd v devět."), "Body" }
        };
        foreach (var id in ids) form.Add(new StringContent(id.ToString()), "ApplicationIds");
        using var response = await _organizer.Client.PostAsync($"/api/camps/{_campId}/participants/bulk-email", form);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var deliveries = await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking()
            .Where(l => ids.Contains(l.ApplicationId) && l.MailTarget == ParentMailTarget.Contact).ToListAsync());
        Assert.That(deliveries.Select(l => l.ThreadKey).Distinct().Count(), Is.EqualTo(2));
        Assert.That(deliveries.Select(l => l.ContactFingerprint).Distinct().Count(), Is.EqualTo(2));
        foreach (var log in deliveries)
        {
            Assert.That((await ReadAsync(log.ThreadKey)).Thread.CounterpartyAddress, Is.EqualTo("Kontaktní e-mail rodiče"));
            var reply = await ReceiveAsync(contact, "Re: Výprava", "Děkujeme.", answers: log.EmailMessageId);
            Assert.That(reply.ThreadKey, Is.EqualTo(log.ThreadKey));
        }
        foreach (var log in deliveries)
        {
            var thread = await ReadAsync(log.ThreadKey);
            Assert.That(thread.Related, Is.Empty);
            Assert.That(thread.Messages.Items.Single(m => m.Direction == MailDirection.Received).IsNewAddress, Is.False);
        }
    }

    [Test]
    public async Task AConversationAboutAnApplication_IsOneThread_InTheMailboxAndAtTheApplication()
    {
        var (parent, applicationId, threadId, question, thanks) = await TalkAsync();

        var inMailbox = await ReadAsync(threadId);
        var atApplication = await GetAsync<MailThreadResponse>($"/api/applications/{applicationId}/mail-threads/{threadId}");
        var ofApplication = await GetAsync<PaginatedResponse<MailThreadSummaryResponse>>($"/api/applications/{applicationId}/mail-threads");
        var history = await GetAsync<List<ApplicationEmailLogResponse>>($"/api/applications/{applicationId}/emails");

        foreach (var thread in new[] { inMailbox, atApplication })
        {
            var messages = thread.Messages.Items;
            Assert.Multiple(() =>
            {
                Assert.That(messages.Select(m => m.Direction), Is.EqualTo(new[] { MailDirection.Received, MailDirection.Sent, MailDirection.Received, MailDirection.Sent }));
                Assert.That(messages[0].Id, Is.EqualTo(thanks.Id));
                Assert.That(messages[1].TextBody, Is.EqualTo(Answer));
                Assert.That(messages[1].AnswersMessageId, Is.EqualTo(question.Id));
                Assert.That(messages[2].TextBody!.Trim(), Is.EqualTo("Může si vzít kytaru?"));
                Assert.That(messages[3].TextBody, Does.Contain("Matyáš"), "the text the parent got is kept");
                Assert.That(messages[3].To, Is.EqualTo(parent.Email));
                Assert.That(messages.Select(m => m.ApplicationId), Is.All.EqualTo(applicationId));
                Assert.That(thread.Thread.UnreadCount, Is.EqualTo(2));
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(ofApplication.Items.Single(t => t.Id == threadId).MessageCount, Is.EqualTo(4));
            Assert.That(ofApplication.TotalCount, Is.EqualTo(ofApplication.Items.Count));
            Assert.That(history.Single(l => l.TemplateCode == InboxReplyService.TemplateCode), Has.Property("ThreadId").EqualTo(threadId).And.Property("BodyText").StartsWith(Answer));
            Assert.That(thanks.ApplicationId, Is.EqualTo(applicationId), "an answer to the answer finds the application");
        });
    }

    [Test]
    public async Task TheMailbox_IsListedByThreads_WithTheFiltersAndThePagesOfTheList()
    {
        var (parent, applicationId, talk, _, thanks) = await TalkAsync();
        var offer = await ReceiveAsync("srub@example.test", "Nabídka srubu na ŘÍJEN", "Nabízíme srub.");
        await AnswerAsync(offer.Id, "Děkujeme, ozveme se.");
        var question = await ReceiveAsync("petr@example.test", "Dotaz", "Máte místo?");

        async Task<Guid[]> Ids(string query) => [.. (await ListAsync(query)).Items.Select(t => t.Id)];

        var first = await ListAsync("pageSize=2");
        var second = await ListAsync("pageSize=2&page=2");
        Assert.Multiple(() =>
        {
            Assert.That(first.TotalCount, Is.EqualTo(3));
            Assert.That(first.Items.Select(t => t.Id), Is.EqualTo(new[] { question.ThreadKey, offer.ThreadKey }), "by the last message, received or sent");
            Assert.That(first.Items[1].MessageCount, Is.EqualTo(2));
            Assert.That(first.Items[1].LastMessageDirection, Is.EqualTo(MailDirection.Sent));
            Assert.That(second.Items.Single(), Has.Property("Id").EqualTo(talk).And.Property("MessageCount").EqualTo(4).And.Property("CounterpartyAddress").EqualTo(parent.Email));
        });
        Assert.Multiple(async () =>
        {
            Assert.That(await Ids("search=rijen"), Is.EqualTo(new[] { offer.ThreadKey }), "without regard to case and diacritics");
            Assert.That(await Ids("unassigned=true"), Is.EqualTo(new[] { question.ThreadKey, offer.ThreadKey }));
            Assert.That(await Ids($"applicationId={applicationId}"), Is.EqualTo(new[] { talk }));
            Assert.That(await Ids($"campId={_campId}"), Is.EqualTo(new[] { talk }));
            Assert.That(await Ids("archived=true"), Is.Empty);
        });

        // The identifiers of the thread are what the actions of the mailbox take.
        var ids = (await ListAsync()).Items.Single(t => t.Id == talk).ReceivedMessageIds;
        Assert.That(ids, Has.Count.EqualTo(2).And.Contain(thanks.Id));
        using var archive = await _organizer.Client.PostAsJsonAsync(
            $"/api/organizers/{_organizer.OrganizerId}/inbox/bulk", new InboxBulkRequest { Ids = ids, Action = InboxBulkAction.Archive });
        Assert.That(archive.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.Multiple(async () =>
        {
            Assert.That(await Ids(""), Is.EqualTo(new[] { question.ThreadKey, offer.ThreadKey }));
            Assert.That((await ListAsync("archived=true")).Items.Single(), Has.Property("Id").EqualTo(talk).And.Property("IsArchived").True);
        });
    }

    [Test]
    public async Task AMessageThatNamesTwoConversations_DoesNotConnectThem()
    {
        var one = await ReceiveAsync("petr@example.test", "Doprava", "Jede autobus?");
        var two = await ReceiveAsync("eva@example.test", "Platba", "Přišla platba?");

        var stranger = await ReceiveAsync("cizi@example.test", "Re: Doprava", "Čtu obě.", references: [one.MessageIdHeader!, two.MessageIdHeader!]);

        Assert.Multiple(async () =>
        {
            Assert.That((await ReadAsync(one.ThreadKey)).Messages.Items.Select(m => m.Id), Is.EqualTo(new[] { one.Id }));
            Assert.That((await ReadAsync(two.ThreadKey)).Messages.Items.Select(m => m.Id), Is.EqualTo(new[] { stranger.Id, two.Id }));
        });
    }

    [Test]
    public async Task AThreadStartedAgainByAClientWithoutHeaders_IsShownAsRelated()
    {
        var first = await ReceiveAsync("petr@example.test", "Sleva pro sourozence", "Máte slevu?");
        await ReceiveAsync("eva@example.test", "Sleva pro sourozence", "Máme slevu?");
        var again = await ReceiveAsync("Petr@example.test", "RE: Sleva pro  sourozence", "Ještě k té slevě.");

        Assert.Multiple(async () =>
        {
            Assert.That(again.ThreadKey, Is.Not.EqualTo(first.ThreadKey));
            Assert.That((await ReadAsync(first.ThreadKey)).Related.Select(t => t.Id), Is.EqualTo(new[] { again.ThreadKey }));
        });
    }

    [Test]
    public async Task DeletingTheQuestion_TakesTheTextOfTheAnswerFromTheApplication_TheRestOfTheThreadStays()
    {
        var (_, applicationId, threadId, question, thanks) = await TalkAsync();

        using var deleted = await _organizer.Client.DeleteAsync($"/api/organizers/{_organizer.OrganizerId}/inbox/{question.Id}");
        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var messages = (await GetAsync<MailThreadResponse>($"/api/applications/{applicationId}/mail-threads/{threadId}")).Messages.Items;
        Assert.Multiple(async () =>
        {
            Assert.That(messages, Has.Count.EqualTo(3));
            Assert.That(messages[0].Id, Is.EqualTo(thanks.Id));
            Assert.That(messages[1], Has.Property("Direction").EqualTo(MailDirection.Sent).And.Property("IsTextStored").False.And.Property("TextBody").Null);
            Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l => l.ApplicationId == applicationId && l.BodyText!.Contains(Answer))), Is.False);
        });
    }

    [Test]
    public async Task ErasingTheParentWithTheApplicationData_LeavesNoSentTextAtTheApplication()
    {
        var (parent, applicationId, _, _, _) = await TalkAsync();
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == _campId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.StartDate, DateTime.UtcNow.AddDays(-20)).SetProperty(c => c.EndDate, DateTime.UtcNow.AddDays(-10))));

        using var erased = await _organizer.Client.PostAsJsonAsync(
            $"/api/organizers/{_organizer.OrganizerId}/parent-erasure", new EraseParentAccountRequest { ParentEmail = parent.Email, EraseApplicationData = true });
        Assert.That(erased.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await erased.Content.ReadAsStringAsync());

        var sent = (await GetAsync<PaginatedResponse<MailThreadSummaryResponse>>($"/api/applications/{applicationId}/mail-threads")).Items;
        Assert.Multiple(async () =>
        {
            Assert.That(await GetAsync<List<ApplicationEmailLogResponse>>($"/api/applications/{applicationId}/emails"), Is.Empty);
            Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l => l.ApplicationId == applicationId)), Is.False);
            Assert.That(sent.Sum(t => t.MessageCount), Is.EqualTo(3), "the mailbox keeps its own messages and the answer to them, as before");
        });
    }
}
