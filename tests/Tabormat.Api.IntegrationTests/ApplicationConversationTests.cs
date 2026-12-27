using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

public class ApplicationConversationTests
{
    private TabormatApiFactory _factory = null!;
    private static readonly byte[] Pdf = "%PDF-1.4 example"u8.ToArray();

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string Thread(Guid id) => $"/api/applications/{id}/conversation";
    private static string Queue(ApiSession user) => $"/api/organizers/{user.OrganizerId}/conversations";
    private static string Download(Guid id, ConversationMessageResponse message) =>
        $"{Thread(id)}/messages/{message.Id}/attachments/{message.Attachments.Single().Id}";

    private static async Task<HttpResponseMessage> Post(ApiSession user, Guid id, string? body, Guid? key = null, byte[]? file = null, Guid? draft = null)
    {
        using var form = new MultipartFormDataContent { { new StringContent((key ?? Guid.NewGuid()).ToString()), "ClientMessageId" } };
        if (body is not null) form.Add(new StringContent(body), "Body");
        if (draft is not null) form.Add(new StringContent(draft.Value.ToString()), "DraftVersion");
        if (file is not null) form.Add(new ByteArrayContent(file), "attachments", "podklad.pdf");
        return await user.Client.PostAsync($"{Thread(id)}/messages", form);
    }

    private static async Task<ConversationMessageResponse> Send(ApiSession user, Guid id, string? body, Guid? key = null, byte[]? file = null, Guid? draft = null)
    {
        using var response = await Post(user, id, body, key, file, draft);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ConversationMessageResponse>())!;
    }

    private static async Task<ApplicationConversationResponse> Get(ApiSession user, Guid id, string filter = "") =>
        (await user.Client.GetFromJsonAsync<ApplicationConversationResponse>(Thread(id) + filter))!;

    private static Task<HttpResponseMessage> Read(ApiSession user, Guid id, int sequence) =>
        user.Client.PostAsJsonAsync($"{Thread(id)}/read", new ConversationPositionRequest { Sequence = sequence });

    private static Task<HttpResponseMessage> Resolve(ApiSession user, Guid id, int sequence) =>
        user.Client.PostAsJsonAsync($"{Thread(id)}/resolve", new ConversationPositionRequest { Sequence = sequence });

    private async Task<(ConversationDraftResponse? Response, string? Error, int StatusCode)> Draft(ApiSession user, Guid id, int sequence, string body)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IApplicationConversationService>().SaveDraftAsync(id, user.UserId, false, sequence, body);
    }

    [Test]
    public async Task PrivateFilesBothWays_QueueAndParentIndicators_SeparateReadAndResolution_NoMailHistory()
    {
        var (owner, parent, camp, id) = await _factory.SeedInvoiceScenarioAsync();
        Assert.That((await Get(parent, id)).Status, Is.Null);
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationConversations.AnyAsync(t => t.ApplicationId == id)), Is.False);
        var first = await Send(parent, id, null, file: Pdf);
        using var download = await owner.Client.GetAsync(Download(id, first));
        Assert.That(await download.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf));
        Assert.That(download.Content.Headers.ContentType!.MediaType, Is.EqualTo("application/pdf"));
        Assert.That(download.Content.Headers.ContentDisposition!.DispositionType, Is.EqualTo("attachment"));
        Assert.That(download.Headers.CacheControl!.NoStore, Is.True);
        Assert.That(download.Headers.GetValues("X-Content-Type-Options"), Does.Contain("nosniff"));
        await Send(parent, id, "Soukromá otázka");
        var query = Queue(owner) + $"?campId={camp}&status=NeedsReply&unreadOnly=true";
        var pending = (await owner.Client.GetFromJsonAsync<ConversationQueueResponse>(query))!;
        Assert.That(pending.Items.Single().UnreadCount, Is.EqualTo(2));
        Assert.That(pending.NeedsReply, Is.EqualTo(1));
        Assert.That(pending.UnreadThreads, Is.EqualTo(1));
        Assert.That((await Get(owner, id)).UnreadCount, Is.EqualTo(2));
        Assert.That((await Read(owner, id, 3)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Resolve(owner, id, 1)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await Resolve(owner, id, 2)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var resolved = await Get(owner, id);
        Assert.That(resolved.Status, Is.EqualTo(ConversationStatus.Resolved));
        Assert.That(resolved.UnreadCount, Is.EqualTo(2));
        Assert.That((await owner.Client.GetFromJsonAsync<ConversationQueueResponse>(query))!.Total, Is.Zero);
        await Send(parent, id, "Ještě jedna otázka");
        Assert.That((await Read(owner, id, 3)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var reopened = await Get(owner, id);
        Assert.That(reopened.UnreadCount, Is.Zero);
        Assert.That(reopened.Status, Is.EqualTo(ConversationStatus.NeedsReply));
        var answer = await Send(owner, id, "Soukromá odpověď", file: Pdf);
        Assert.That(await parent.Client.GetByteArrayAsync(Download(id, answer)), Is.EqualTo(Pdf));
        Assert.That((await Get(parent, id)).Status, Is.EqualTo(ConversationStatus.WaitingForParent));
        var indicators = await parent.Client.GetFromJsonAsync<List<ParentConversationUnreadResponse>>("/api/applications/conversations/unread");
        Assert.That(indicators!.Single(), Is.EqualTo(new ParentConversationUnreadResponse(id, 1)));
        var wrongMessage = Download(id, answer).Replace(answer.Id.ToString(), first.Id.ToString());
        Assert.That((await parent.Client.GetAsync(wrongMessage)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var notifications = _factory.EmailQueue.Emails.Where(m => m.TemplateCode == ApplicationConversationService.NotificationCode &&
            (m.To == owner.Email || m.To == parent.Email)).ToList();
        Assert.That(notifications.Select(m => m.To), Is.EquivalentTo(new[] { owner.Email, parent.Email }));
        foreach (var mail in notifications)
        {
            Assert.That(mail.Attachments, Is.Empty);
            Assert.That(mail.Body, Does.Contain($"{id}?tab=messages").And.Not.Contain("Soukromá").And.Not.Contain("podklad").And.Not.Contain("Eliška"));
            Assert.That(mail.Body, Does.Contain(mail.To == owner.Email ? "/organizer/" : "/parent/"));
        }
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(e => e.ApplicationId == id)), Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationFiles.AnyAsync(f => f.ApplicationId == id)), Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationDocuments.AnyAsync(f => f.ApplicationId == id)), Is.False);
    }

    [Test]
    public async Task ConcurrentFirstPosts_RetriesAndReaders_KeepOneSequenceAndMonotoneReadPositions()
    {
        var (owner, parent, _, id) = await _factory.SeedInvoiceScenarioAsync();
        var key = Guid.NewGuid();
        var same = await Task.WhenAll(Send(owner, id, "První", key, Pdf), Send(owner, id, "První", key, Pdf));
        Assert.That(same[0].Id, Is.EqualTo(same[1].Id));
        Assert.That(same[0].Attachments.Single().Id, Is.EqualTo(same[1].Attachments.Single().Id));
        Assert.That((await Post(owner, id, "Změněná", key, Pdf)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(Directory.GetFiles(Path.Combine(_factory.UploadsPath, "conversation-files", id.ToString())), Has.Length.EqualTo(1));
        var replies = await Task.WhenAll(Send(parent, id, "Druhá"), Send(owner, id, "Třetí"));
        Assert.That(replies.Select(m => m.Sequence), Is.EquivalentTo(new[] { 2, 3 }));
        var reads = await Task.WhenAll(Read(parent, id, 3), Read(parent, id, 1), Read(owner, id, 2));
        Assert.That(reads.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.NoContent));
        var initial = await Get(parent, id, "?afterSequence=0&pageSize=2");
        Assert.That(initial.LastReadSequence, Is.EqualTo(3));
        Assert.That(initial.HasNewer, Is.True);
        Assert.That(initial.Messages.Select(m => m.Sequence), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(initial.Status, Is.EqualTo(replies.Single(m => m.Sequence == 3).FromOrganizer ? ConversationStatus.WaitingForParent : ConversationStatus.NeedsReply));
        var latest = await Get(owner, id, "?pageSize=2");
        Assert.That(latest.LastReadSequence, Is.EqualTo(2));
        Assert.That(latest.HasOlder, Is.True);
        Assert.That(latest.Messages.Select(m => m.Sequence), Is.EqualTo(new[] { 2, 3 }));
        Assert.That((await Get(parent, id, "?beforeSequence=2")).Messages.Single().Sequence, Is.EqualTo(1));
        Assert.That((await Get(parent, id, "?afterSequence=3")).Messages, Is.Empty);
        var resolve = Resolve(owner, id, 3);
        await Send(parent, id, "Čtvrtá");
        Assert.That((await resolve).StatusCode, Is.AnyOf(HttpStatusCode.NoContent, HttpStatusCode.Conflict));
        Assert.That((await Get(owner, id)).Status, Is.EqualTo(ConversationStatus.NeedsReply));
    }

    [Test]
    public async Task OwnerDraft_IsNeverShared_RequiresCurrentVersionAndHead_LeaderAccessEndsOnRemoval()
    {
        var scenario = await AuthzScenario.BuildAsync(_factory);
        await scenario.AddTeamAsync();
        var owner = scenario.OrganizerA;
        var parent = scenario.ParentA;
        var leader = scenario.SessionOf(Actor.Leader);
        var id = Guid.Parse(scenario.Shared("application"));
        var first = (await Draft(owner, id, 1, "Soukromý návrh")).Response!;
        Assert.That((await Get(parent, id)).Draft, Is.Null);
        Assert.That((await Get(leader, id)).Draft, Is.Null);
        Assert.That((await Get(owner, id)).Draft!.Body, Is.EqualTo(first.Body));
        Assert.That((await Read(leader, id, 1)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await Get(owner, id)).UnreadCount, Is.EqualTo(1));
        Assert.That((await Draft(leader, id, 1, "Nesmí")).StatusCode, Is.EqualTo(403));
        Assert.That((await Post(parent, id, "Nesmí", draft: first.Version)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await Post(leader, id, "Nesmí", draft: first.Version)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        var second = (await Draft(owner, id, 1, "Jiný návrh")).Response!;
        Assert.That((await Post(owner, id, "Zastaralý", draft: first.Version)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        await Send(leader, id, "Odpověď vedoucího");
        Assert.That((await Draft(owner, id, 1, "Nesmí")).StatusCode, Is.EqualTo(409));
        Assert.That((await Post(owner, id, "Zastaralý", draft: second.Version)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await owner.Client.DeleteAsync($"/api/team/members/{leader.UserId}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await leader.Client.GetAsync(Thread(id))).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        await Send(parent, id, "Jiný dotaz");
        var current = (await Draft(owner, id, 3, "Soukromý návrh")).Response!;
        var key = Guid.NewGuid();
        await Send(owner, id, "Upraveno", key, draft: current.Version);
        await Send(owner, id, "Upraveno", key, draft: current.Version);
        var visible = await Get(parent, id);
        Assert.That(visible.Messages, Has.Count.EqualTo(4));
        Assert.That(visible.Messages[^1].Body, Is.EqualTo("Upraveno"));
        Assert.That((await Get(owner, id)).Draft, Is.Null);
    }

    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task OnlyValidMessagesAreSaved_BothSidesRetainReadOnlyHistoryWhenClosed(ApplicationStatus status)
    {
        var (owner, parent, _, id) = await _factory.SeedInvoiceScenarioAsync();
        Assert.That((await Post(parent, id, " ")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Post(owner, id, new string('x', ConversationLimits.BodyLength + 1))).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Post(parent, id, null, file: "<html>"u8.ToArray())).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var first = await Send(parent, id, null, file: Pdf);
        Assert.That(first.Sequence, Is.EqualTo(1));
        await _factory.WithDbAsync(db => db.Applications.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status)));
        var pending = (await owner.Client.GetFromJsonAsync<ConversationQueueResponse>(Queue(owner) + "?status=NeedsReply"))!;
        Assert.That(pending.NeedsReply, Is.Zero);
        Assert.That(pending.Total, Is.Zero);
        Assert.That(pending.Items, Is.Empty);
        var history = (await owner.Client.GetFromJsonAsync<ConversationQueueResponse>(Queue(owner)))!;
        Assert.That(history.Items.Single().CanSend, Is.False);
        foreach (var user in new[] { parent, owner })
        {
            Assert.That((await Get(user, id)).CanSend, Is.False);
            Assert.That(await user.Client.GetByteArrayAsync(Download(id, first)), Is.EqualTo(Pdf));
            Assert.That((await Post(user, id, "Nesmí")).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        }
        Assert.That((await Resolve(owner, id, 1)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AfterCampEnd_ConversationContinues_OnlyExtendedErasureRemovesApplicationHistoryAndFiles(bool extended)
    {
        var (owner, parent, camp, id) = await _factory.SeedInvoiceScenarioAsync();
        var yesterday = DateTime.UtcNow.Date.AddDays(-1);
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == camp).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.StartDate, yesterday.AddDays(-7)).SetProperty(c => c.EndDate, yesterday)));
        var first = await Send(parent, id, "Po akci", file: Pdf);
        await Read(owner, id, 1);
        Assert.That((await Draft(owner, id, 1, "Koncept")).StatusCode, Is.EqualTo(200));
        var stored = await _factory.WithDbAsync(db => db.ConversationAttachments.Where(f => f.MessageId == first.Id).Select(f => f.StoragePath).SingleAsync());
        var response = await owner.Client.PostAsJsonAsync($"/api/organizers/{owner.OrganizerId}/parent-erasure",
            new EraseParentAccountRequest { ParentEmail = parent.Email, EraseApplicationData = extended });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        Assert.That((await Get(owner, id)).CanSend, Is.False);
        Assert.That((await Post(owner, id, "Nesmí")).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(File.Exists(Path.Combine(_factory.UploadsPath, stored)), Is.EqualTo(!extended));
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationConversations.AnyAsync(t => t.ApplicationId == id)), Is.EqualTo(!extended));
        Assert.That(await _factory.WithDbAsync(db => db.ConversationMessages.AnyAsync(m => m.ApplicationId == id)), Is.EqualTo(!extended));
        Assert.That(await _factory.WithDbAsync(db => db.ConversationAttachments.AnyAsync(f => f.MessageId == first.Id)), Is.EqualTo(!extended));
        Assert.That(await _factory.WithDbAsync(db => db.ConversationReaders.AnyAsync(r => r.ApplicationId == id)), Is.EqualTo(!extended));
        Assert.That(await _factory.WithDbAsync(db => db.ConversationDrafts.AnyAsync(d => d.ApplicationId == id)), Is.EqualTo(!extended));
    }
}
