using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Conversations;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Conversations;

[TestFixture]
public class ApplicationConversationTests
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly DateTime Noon = new(2026, 6, 5, 12, 0, 0, DateTimeKind.Utc);
    private BunitContext _ctx = null!;
    private FakeTimeProvider _clock = null!;
    private ConversationApi _api = null!;
    private Sender _sender = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeFileDownloadService _downloads = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _clock = new FakeTimeProvider();
        _api = new ConversationApi();
        _sender = new Sender();
        _features = new FakeInstanceFeatures();
        _downloads = new FakeFileDownloadService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<IFileDownloadService>(_downloads);
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _ctx.Services.AddSingleton(_ => new HttpClient(_sender, disposeHandler: false) { BaseAddress = new Uri("http://localhost/") });
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.conversation.position", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.conversation.anchor", _ => true).SetVoidResult();
        _ctx.JSInterop.Setup<bool>("Tabormat.conversation.atEnd", _ => true).SetResult(false);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
        _sender.Dispose();
    }

    private IRenderedComponent<ApplicationConversation> Render(bool organizer = true, bool owner = true, int seen = 0, bool visible = true)
    {
        _ctx.JSInterop.Setup<bool>("Tabormat.conversation.visible", _ => true).SetResult(visible);
        _ctx.JSInterop.Setup<int>("Tabormat.conversation.seen", _ => true).SetResult(seen);
        return _ctx.Render<ApplicationConversation>(p => p.Add(c => c.ApplicationId, ApplicationId)
            .Add(c => c.Organizer, organizer).Add(c => c.Owner, owner));
    }

    private static string Text(IRenderedComponent<ApplicationConversation> cut) =>
        cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent;

    private static ConversationMessageResponse Message(int sequence) =>
        new(Guid.NewGuid(), sequence, Noon, false, false, $"Dotaz {sequence}", []);

    private static ApplicationConversationResponse Page(params ConversationMessageResponse[] messages) =>
        new(ConversationStatus.NeedsReply, true, messages[^1].Sequence, 0, messages.Length, false, false, [.. messages], null);

    [Test]
    public void OnlyVisibleSequenceIsRead_ItDoesNotResolveOrExposeTheBodyAsMarkup()
    {
        _api.Page = Page(Message(1) with { Body = "<strong>Text</strong>" }, Message(2));
        var cut = Render(seen: 1);
        Assert.That(cut.FindAll("article strong"), Is.Empty);
        Assert.That(cut.FindAll("article")[0].TextContent, Does.Contain("<strong>Text</strong>").And.Contain("05.06.2026 14:00").And.Contain("Rodič"));
        Assert.That(cut.FindAll("[data-conversation-new]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-conversation-status]").TextContent.Trim(), Is.EqualTo("K odpovědi"));
        Assert.That(_api.Read, Is.EqualTo(new[] { 1 }));
        Assert.That(_api.Resolved, Is.Empty);
    }

    [Test]
    public void FirstUnreadIncludesRepliesFromOtherTeamMembersButNotMyOwn()
    {
        _api.Page = Page(Message(1) with { FromOrganizer = true, IsMine = true }, Message(2) with { FromOrganizer = true })
            with { UnreadCount = 1, Status = ConversationStatus.WaitingForParent };
        var cut = Render(owner: false);
        Assert.That(cut.Find("[data-conversation-new] + article").GetAttribute("data-sequence"), Is.EqualTo("2"));
    }

    [TestCase(ConversationStatus.NeedsReply, "Čeká na pořadatele")]
    [TestCase(ConversationStatus.WaitingForParent, "Čeká na vás")]
    [TestCase(ConversationStatus.Resolved, "Vyřízeno")]
    public void ParentSeesWhoShouldReply(ConversationStatus status, string label)
    {
        _api.Page = Page(Message(1)) with { Status = status };
        var cut = Render(organizer: false, owner: false);
        Assert.That(cut.Find("[data-conversation-status]").TextContent.Trim(), Is.EqualTo(label));
    }

    [Test]
    public async Task HiddenTab_NeitherPollsNorMarksRead()
    {
        var cut = Render(visible: false);
        await cut.InvokeAsync(() => _clock.Advance(TimeSpan.FromSeconds(8)));
        Assert.That(_api.Requests, Has.Count.EqualTo(1));
        Assert.That(_api.Read, Is.Empty);
    }

    [Test]
    public async Task ExclusiveCursors_KeepHistoryOrderedAndPreserveUnsentTextOnPoll()
    {
        _api.Page = Page(Message(3)) with { HasOlder = true, LastReadSequence = 2 };
        var cut = Render();
        cut.Find("textarea").Input("Rozepsáno");
        _api.Page = Page(Message(1), Message(2)) with { LastSequence = 3 };
        cut.Find("[data-conversation-older]").Click();
        Assert.That(_api.Requests.Last().Before, Is.EqualTo(3));
        _api.Page = Page(Message(4));
        await cut.InvokeAsync(() => _clock.Advance(TimeSpan.FromSeconds(4)));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("article"), Has.Count.EqualTo(4)));
        Assert.That(_api.Requests.Last().After, Is.EqualTo(3));
        Assert.That(cut.FindAll("article").Select(a => a.GetAttribute("data-sequence")), Is.EqualTo(new[] { "1", "2", "3", "4" }));
        Assert.That(Text(cut), Is.EqualTo("Rozepsáno"));
        Assert.That(cut.Markup, Does.Contain("Přejít na nové zprávy"));
    }

    [Test]
    public void UnreadBeyondLatestPage_StartsAtReadCursor_NotAtServerHead()
    {
        _api.Page = Page(Message(42)) with { HasOlder = true, UnreadCount = 42 };
        _api.After = Page(Message(1)) with { LastSequence = 42, HasNewer = true };
        var cut = Render(seen: 1);
        Assert.That(_api.Requests.Last().After, Is.Zero);
        Assert.That(_api.Read, Is.EqualTo(new[] { 1 }));
        Assert.That(cut.FindAll("[data-conversation-resolve]"), Is.Empty);
    }

    [Test]
    public void ResolveConflict_RefreshesFromLastMessageWithoutOverwritingTextOrResolvingAgain()
    {
        var cut = Render();
        cut.Find("textarea").Input("Odpověď");
        _api.Conflict = true;
        _api.Page = Page(Message(2));
        cut.Find("[data-conversation-resolve]").Click();
        Assert.That(_api.Resolved, Is.EqualTo(new[] { 1 }));
        Assert.That(_api.Requests.Last().After, Is.EqualTo(1));
        Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("Přibyla nová zpráva"));
        Assert.That(Text(cut), Is.EqualTo("Odpověď"));
        Assert.That(cut.FindAll("article"), Has.Count.EqualTo(2));
    }

    [Test]
    public void ReadOnlyThread_HasOnlyAuthenticatedDownloadWithNestedIds()
    {
        var file = new ConversationAttachmentResponse(Guid.NewGuid(), "program.pdf", "application/pdf", 64);
        var message = Message(1) with { Body = null, Attachments = [file] };
        _api.Page = Page(message) with { CanSend = false };
        var cut = Render();
        Assert.That(cut.FindAll("textarea,[data-conversation-resolve]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("K odpovědi"));
        cut.Find("[data-conversation-download]").Click();
        Assert.That(_downloads.LastUrl, Is.EqualTo($"api/applications/{ApplicationId}/conversation/messages/{message.Id}/attachments/{file.Id}"));
        Assert.That(_downloads.LastFallbackFileName, Is.EqualTo(file.FileName));
    }

    [TestCase(true, false, false)]
    [TestCase(false, false, false)]
    [TestCase(true, true, true)]
    public void DraftIsNotRenderedForLeaderParentOrDemo(bool organizer, bool owner, bool demo)
    {
        if (demo) _features.Demo = new();
        _api.Page = _api.Page with { Draft = new(Guid.NewGuid(), 1, Noon, "Soukromý text") };
        var cut = Render(organizer, owner);
        Assert.That(cut.Markup, Does.Not.Contain("Soukromý text"));
        if (!organizer) Assert.That(cut.FindAll("[data-conversation-resolve]"), Is.Empty);
        Assert.That(_sender.Posts, Is.Empty);
    }

    [Test]
    public void OwnerMustAdoptThenSend_DraftVersionSurvivesEdits_ConflictBlocksRetry()
    {
        var draft = new ConversationDraftResponse(Guid.NewGuid(), 1, Noon, "Soukromý text");
        _api.Page = _api.Page with { Draft = draft };
        var cut = Render();
        Assert.That(Text(cut), Is.Empty);
        cut.Find("[data-conversation-use-draft]").Click();
        Assert.That(Text(cut), Is.EqualTo(draft.Body));
        cut.Find("textarea").Input("Zkontrolováno");
        Assert.That(_sender.Posts, Is.Empty);
        _sender.Status = HttpStatusCode.Conflict;
        _api.Page = Page(Message(2));
        cut.Find("[data-conversation-send]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Návrh už není aktuální")));
        Assert.That(_sender.Posts.Single()["DraftVersion"], Is.EqualTo(draft.Version.ToString()));
        Assert.That(_sender.Posts.Single()["Body"], Is.EqualTo("Zkontrolováno"));
        Assert.That(Text(cut), Is.EqualTo("Zkontrolováno"));
        Assert.That(cut.Find("[data-conversation-send]").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void RetryAfterFailure_ReusesClientMessageIdAndAttachment_EditedMessageGetsNewId()
    {
        _sender.Status = HttpStatusCode.BadGateway;
        var cut = Render(organizer: false, owner: false);
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[] { 1, 2 }, "program.pdf", contentType: "application/pdf"));
        cut.WaitForElement("[data-conversation-file]");
        cut.Find("[data-conversation-send]").Click();
        cut.WaitForElement("[data-conversation-error]");
        cut.Find("[data-conversation-send]").Click();
        cut.WaitForAssertion(() => Assert.That(_sender.Posts, Has.Count.EqualTo(2)));
        Assert.That(_sender.Posts[0]["ClientMessageId"], Is.EqualTo(_sender.Posts[1]["ClientMessageId"]));
        Assert.That(_sender.Posts[1]["attachments"], Is.EqualTo("program.pdf"));
        Assert.That(_sender.Posts[1].ContainsKey("DraftVersion"), Is.False);
        cut.Find("textarea").Input("Program akce");
        _sender.Status = HttpStatusCode.OK;
        _api.Page = Page(Message(2));
        cut.Find("[data-conversation-send]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-conversation-file]"), Is.Empty));
        Assert.That(_sender.Posts[2]["ClientMessageId"], Is.Not.EqualTo(_sender.Posts[1]["ClientMessageId"]));
        Assert.That(Text(cut), Is.Empty);
    }

    [TestCase(false, "x.pdf", 6, 1, "5 souborů")]
    [TestCase(false, "x.pdf", 1, 8388609, "8 MB")]
    [TestCase(true, "x.pdf", 1, 2097153, "2 MB")]
    [TestCase(true, "x.txt", 1, 12, "JPEG")]
    public void InvalidSelection_DoesNotRemoveTextOrSend(bool demo, string name, int count, int size, string error)
    {
        if (demo) _features.Demo = new();
        var cut = Render();
        cut.Find("textarea").Input("Dotaz");
        var files = Enumerable.Range(0, count).Select(i => InputFileContent.CreateFromBinary(new byte[size], i + name)).ToArray();
        cut.FindComponent<InputFile>().UploadFiles(files);
        Assert.That(cut.Find("[data-conversation-error]").TextContent, Does.Contain(error));
        Assert.That(Text(cut), Is.EqualTo("Dotaz"));
        Assert.That(cut.Find("textarea").GetAttribute("maxlength"), Is.EqualTo("10000"));
        Assert.That(_sender.Posts, Is.Empty);
    }

    private sealed class ConversationApi : FakeTabormatApiClientBase
    {
        public ApplicationConversationResponse Page { get; set; } = ApplicationConversationTests.Page(Message(1));
        public ApplicationConversationResponse? After { get; set; }
        public bool Conflict { get; set; }
        public List<(int? Before, int? After)> Requests { get; } = [];
        public List<int> Read { get; } = [];
        public List<int> Resolved { get; } = [];

        public override Task<ApplicationConversationResponse> GetApplicationConversationAsync(Guid applicationId, int? beforeSequence = null,
            int? afterSequence = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            Requests.Add((beforeSequence, afterSequence));
            return Task.FromResult(afterSequence.HasValue && After is not null ? After : Page);
        }

        public override Task MarkConversationReadAsync(Guid applicationId, ConversationPositionRequest body, CancellationToken cancellationToken = default)
        {
            Read.Add(body.Sequence);
            return Task.CompletedTask;
        }

        public override Task ResolveConversationAsync(Guid applicationId, ConversationPositionRequest body, CancellationToken cancellationToken = default)
        {
            Resolved.Add(body.Sequence);
            if (Conflict) throw new ApiException("conflict", 409, null!, null!, null!);
            return Task.CompletedTask;
        }
    }

    private sealed class Sender : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public List<Dictionary<string, string>> Posts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var fields = new Dictionary<string, string>();
            foreach (var part in (MultipartFormDataContent)request.Content!)
            {
                var header = part.Headers.ContentDisposition!;
                fields.Add(header.Name!.Trim('"'), header.FileName?.Trim('"') ?? await part.ReadAsStringAsync(cancellationToken));
            }
            Posts.Add(fields);
            return new HttpResponseMessage(Status) { Content = JsonContent.Create(Message(2)) };
        }
    }
}
