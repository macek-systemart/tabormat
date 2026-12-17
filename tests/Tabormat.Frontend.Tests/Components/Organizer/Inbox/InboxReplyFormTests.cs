using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>The reply to an e-mail of the mailbox: the address shown before and after, the text, the attachments (D-101, D-098).</summary>
[TestFixture]
public class InboxReplyFormTests
{
    private BunitContext _ctx = null!;
    private FakeInboxReplyClient _client = null!;
    private FakeReplySnippetsApiClient _snippets = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _sent = 0;
        _client = new FakeInboxReplyClient();
        _ctx.Services.AddSingleton<IInboxReplyClient>(_client);
        _snippets = new FakeReplySnippetsApiClient();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_snippets);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private int _sent;

    private IRenderedComponent<InboxReplyForm> Render(Action<InboxMessageDetailResponse>? customize = null) =>
        _ctx.Render<InboxReplyForm>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.Message, InboxDetail.Message(customize))
            .Add(x => x.OnSent, EventCallback.Factory.Create(this, () => _sent++)));

    private static void Write(IRenderedComponent<InboxReplyForm> cut, string text) => cut.Find("textarea").Input(text);

    private static void Send(IRenderedComponent<InboxReplyForm> cut) => cut.Find("[data-inbox-reply-send]").Click();

    private static void Pick(IRenderedComponent<InboxReplyForm> cut, params IBrowserFile[] files) =>
        cut.InvokeAsync(() => cut.FindComponent<InputFile>().Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs(files))).GetAwaiter().GetResult();

    private static FakeBrowserFile Pdf(string name, long size = 1024) => new(name, "application/pdf", size, new byte[size]);

    // ===== Quick replies (D-125): put into the text, never sent =====

    private static string TextOf(IRenderedComponent<InboxReplyForm> cut) => cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent;

    [Test]
    public void WithoutQuickReplies_TheFormPointsToTheSettings()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-reply-snippet-none] a").GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
    }

    [Test]
    public void AQuickReply_IsFilledInForTheApplicationOfTheMessage_AndPutIntoTheText_NotSent()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet();
        _snippets.Items.Add(snippet);
        var cut = Render();

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(_snippets.Renders.Single(), Is.EqualTo((snippet.Id, (Guid?)InboxDetail.ApplicationId)), "the server fills the variables in from the application of the message");
            Assert.That(TextOf(cut), Is.EqualTo("Dobrý den, posudek dítěte Anička jsme přijali."));
            Assert.That(_client.Sent, Is.Empty, "nothing goes to the parent until the person sends it");
            Assert.That(cut.FindAll("[data-reply-snippet-unfilled]"), Is.Empty);
        });
    }

    [Test]
    public void AQuickReply_IsNotFilledInForAnApplication_WhenTheAnswerGoesToAnotherAddressThanTheSender()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet();
        _snippets.Items.Add(snippet);
        var cut = Render(m => m.ReplyAddress = "jina@adresa.test");

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(_snippets.Renders, Is.Empty, "the name of the child is not put into a text that goes to an address the message only asked for");
            Assert.That(TextOf(cut), Is.EqualTo(snippet.Body), "the text goes in as it is, with its variable");
            Assert.That(cut.Find("[data-reply-snippet-unfilled]").TextContent, Does.Contain("{{childName}}"));
        });
    }

    [Test]
    public void AQuickReply_IsNotFilledInForAnApplication_WhenTheSenderIsNoContactOfIt()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet();
        _snippets.Items.Add(snippet);
        var cut = Render(m => m.Suggestions = [InboxDetail.Candidate(match: Tabormat.Shared.Enums.InboxSenderMatch.None)]);

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(_snippets.Renders, Is.Empty);
            Assert.That(TextOf(cut), Is.EqualTo(snippet.Body));
            Assert.That(cut.Find("[data-reply-snippet-unfilled]").TextContent, Does.Contain("{{childName}}"));
        });
    }

    [Test]
    public void AQuickReply_IsAddedBelowWhatIsAlreadyWritten()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet(body: "Platbu jsme přijali.");
        _snippets.Items.Add(snippet);
        var cut = Render();
        Write(cut, "Dobrý den,");

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.That(TextOf(cut), Is.EqualTo("Dobrý den,\n\nPlatbu jsme přijali."));
    }

    [Test]
    public void AVariableTheServerCouldNotFill_IsNamed_SoItIsNotSentAsWritten()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet(body: "Dobrý den, {{guardianName}}.");
        _snippets.Items.Add(snippet);
        _snippets.Rendered = s => s.Body;
        var cut = Render();

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(TextOf(cut), Is.EqualTo("Dobrý den, {{guardianName}}."));
            Assert.That(cut.Find("[data-reply-snippet-unfilled]").TextContent, Does.Contain("{{guardianName}}"));
        });
    }

    [Test]
    public void AFailedFill_ShowsTheReason_AndChangesNoText()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet();
        _snippets.Items.Add(snippet);
        _snippets.RenderException = InboxDetail.NotFound();
        var cut = Render();
        Write(cut, "Rozepsáno.");

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reply-snippet-error]").TextContent, Is.Not.Empty);
            Assert.That(TextOf(cut), Is.EqualTo("Rozepsáno."));
        });
    }

    [Test]
    public void AQuickReplyOfAnAssistantWithWarnings_ShowsThemWhereItIsInserted_AndAPersonsDoesNot()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet("Platba", "Doplatek na účet 987654321/0100.", ai: "Claude");
        snippet.Warnings = [new McpProposalWarning { Code = "foreign_account", Message = "Text uvádí číslo bankovního účtu, které není vaše.", Field = "body" }];
        var mine = FakeReplySnippetsApiClient.Snippet("Moje", "Dobrý den.");
        _snippets.Items.Add(snippet);
        _snippets.Items.Add(mine);
        var cut = Render();

        cut.Find("[data-reply-snippet-select]").Change(mine.Id.ToString());
        Assert.That(cut.FindAll("[data-reply-snippet-warning]"), Is.Empty, "a text a person wrote carries no warning");

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reply-snippet-warning]").TextContent, Does.Contain("číslo bankovního účtu"), "the text of an assistant is read in the field, so what a draft would be warned of is shown beside it");
            // UX review W7: the warnings say which inserted text they are about.
            Assert.That(cut.Find("[data-reply-snippet-warnings]").TextContent, Does.Contain("Zkontrolujte vloženou odpověď „Platba“ od AI asistenta"));
            Assert.That(TextOf(cut), Does.Contain("987654321/0100"));
            Assert.That(_client.Sent, Is.Empty);
        });

        cut.Find("[data-reply-snippet-select]").Change(mine.Id.ToString());
        Assert.That(cut.FindAll("[data-reply-snippet-warning]"), Is.Empty, "the note belongs to the last insertion");
    }

    [Test]
    public void AQuickReplyThatAnAssistantWrote_SaysSoInTheList()
    {
        _snippets.Items.Add(FakeReplySnippetsApiClient.Snippet(name: "Co chybí", ai: "Claude"));
        var cut = Render();

        Assert.That(cut.Find("[data-reply-snippet-select] option:nth-child(2)").TextContent, Is.EqualTo("Co chybí (vytvořil AI asistent)"));
    }

    [Test]
    public void IfTheListCannotBeLoaded_TheFormStillWorks()
    {
        _snippets.ListException = InboxDetail.Plain(500, "Chyba serveru.");
        var cut = Render();
        Write(cut, "Děkujeme.");

        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reply-snippet-load-error]").TextContent, Is.Not.Empty);
            Assert.That(_client.Sent, Has.Count.EqualTo(1));
        });
    }

    // ===== Before sending =====

    [Test]
    public void OnItsOwn_IsACardWithAnH2()
    {
        var cut = Render();

        var section = cut.Find("[data-inbox-reply]");
        Assert.That(section.ClassList, Does.Contain("bg-bg-card"));
        Assert.That(section.QuerySelector("h2")!.TextContent, Is.EqualTo("Odpovědět"));
    }

    // In the conversation of an application (B-292) the form stands inside its card, under the headings of the conversation: no card in a card, and an h4.
    [Test]
    public void Embedded_HasNoCardOfItsOwn_AndAnH4ThatCanTakeTheFocus()
    {
        var cut = _ctx.Render<InboxReplyForm>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.Message, InboxDetail.Message())
            .Add(x => x.Embedded, true));

        var section = cut.Find("[data-inbox-reply]");
        Assert.Multiple(() =>
        {
            Assert.That(section.ClassList, Does.Not.Contain("bg-bg-card").And.Not.Contain("shadow-sm"));
            Assert.That(section.QuerySelector("h4")!.TextContent, Is.EqualTo("Odpovědět"));
            Assert.That(section.QuerySelector("h4")!.GetAttribute("tabindex"), Is.EqualTo("-1"));
            Assert.That(section.QuerySelector("h2"), Is.Null);
            Assert.That(section.GetAttribute("aria-labelledby"), Is.EqualTo(section.QuerySelector("h4")!.Id));
        });
    }

    [Test]
    public void ShowsTheAddressTheReplyWillGoTo_BeforeSending()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("matka@rodic.test"));
            Assert.That(cut.FindAll("[data-inbox-reply-differs]"), Is.Empty, "the same address as the sender's: nothing to warn about");
        });
    }

    [Test]
    public void WhenTheSenderWantsRepliesElsewhere_SaysSoAndNamesTheAddressTheySentFrom()
    {
        var cut = Render(m => m.ReplyAddress = "sekretariat@rodic.test");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("sekretariat@rodic.test"));
            Assert.That(cut.Find("[data-inbox-reply-differs]").TextContent, Does.Contain("matka@rodic.test"));
        });
    }

    [Test]
    public void AddressesThatDifferOnlyInCase_AreTheSameAddress()
    {
        var cut = Render(m => m.ReplyAddress = "MATKA@Rodic.test");

        Assert.That(cut.FindAll("[data-inbox-reply-differs]"), Is.Empty);
    }

    [Test]
    public void AnAutomaticMessage_CannotBeAnswered()
    {
        var cut = Render(m =>
        {
            m.IsAutomatic = true;
            m.CanReply = false;
        });

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-disabled]").TextContent, Does.Contain("Na automatickou zprávu nejde odpovědět."));
            Assert.That(cut.FindAll("textarea"), Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-reply-send]"), Is.Empty);
        });
    }

    [Test]
    public void AMessageWithoutAnAddress_CannotBeAnswered()
    {
        var cut = Render(m =>
        {
            m.CanReply = false;
            m.ReplyAddress = null;
        });

        Assert.That(cut.Find("[data-inbox-reply-disabled]").TextContent, Does.Contain("nemá adresu"));
    }

    [Test]
    public void TheText_IsLimitedToWhatTheServerTakes()
    {
        var cut = Render();

        Assert.That(cut.Find("textarea").GetAttribute("maxlength"), Is.EqualTo("10000"));
    }

    // ===== Sending =====

    [Test]
    public void SendingNothing_AsksForTheText_AndCallsNothing()
    {
        var cut = Render();

        Write(cut, "   ");
        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("textarea").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.Markup, Does.Contain("Napište text odpovědi."));
            Assert.That(_client.Sent, Is.Empty);
        });
    }

    [Test]
    public void Send_PassesTheTextOfTheMessageOfThatOrganizer()
    {
        var cut = Render();
        Write(cut, "Děkujeme, potvrzení máme.");

        Send(cut);

        var sent = _client.Sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(sent.OrganizerId, Is.EqualTo(InboxDetail.OrganizerId));
            Assert.That(sent.EmailId, Is.EqualTo(InboxDetail.EmailId));
            Assert.That(sent.Body, Is.EqualTo("Děkujeme, potvrzení máme."));
            Assert.That(sent.Attachments, Is.Empty);
        });
    }

    // The address the server states is the one that counts: it is what the reply really went to.
    [Test]
    public void AfterSending_SaysWhereTheReplyWent_AndStartsAnEmptyOne()
    {
        _client.Outcome = new InboxReplyOutcome(
            new InboxReplyResponse { MessageId = Guid.NewGuid(), Recipient = "sekretariat@rodic.test", LoggedToApplication = true }, null);
        var cut = Render();
        Write(cut, "Děkujeme.");

        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-sent]").TextContent, Does.Contain("Odpověď byla odeslána na adresu sekretariat@rodic.test."));
            Assert.That(cut.Find("textarea").TextContent, Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-reply-error]"), Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-reply-not-logged]"), Is.Empty);
        });
    }

    [Test]
    public void AfterSending_ToAnAddressOutsideTheApplication_SaysTheReplyIsNotInItsHistory()
    {
        _client.Outcome = new InboxReplyOutcome(
            new InboxReplyResponse { MessageId = Guid.NewGuid(), Recipient = "sekretariat@rodic.test", LoggedToApplication = false }, null);
        var cut = Render();
        Write(cut, "Děkujeme.");

        Send(cut);

        Assert.That(cut.Find("[data-inbox-reply-not-logged]").TextContent, Does.Contain("nezapsala do historie e-mailů přihlášky"));
    }

    // A message of no application has no history to write to: that is not a problem of this reply.
    [Test]
    public void AfterSending_ForAMessageOfNoApplication_SaysNothingAboutTheHistory()
    {
        _client.Outcome = new InboxReplyOutcome(
            new InboxReplyResponse { MessageId = Guid.NewGuid(), Recipient = "matka@rodic.test", LoggedToApplication = false }, null);
        var cut = Render(m =>
        {
            m.ApplicationId = null;
            m.ApplicationChildName = null;
        });
        Write(cut, "Děkujeme.");

        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-reply-sent]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-reply-not-logged]"), Is.Empty);
        });
    }

    // B-282 (D-103): the page reads the e-mail again once the server took the answer, so the answer shows under it.
    [Test]
    public void AfterSending_TellsThePage_ButNotAfterAFailure()
    {
        _client.Outcome = new InboxReplyOutcome(null, "Na automatickou zprávu nelze odpovědět.");
        var cut = Render();
        Write(cut, "Děkujeme.");
        Send(cut);
        Assert.That(_sent, Is.EqualTo(0), "nothing was sent");

        _client.Outcome = new InboxReplyOutcome(
            new InboxReplyResponse { MessageId = Guid.NewGuid(), Recipient = "matka@rodic.test", LoggedToApplication = true }, null);
        Send(cut);

        Assert.That(_sent, Is.EqualTo(1));
    }

    [Test]
    public void Send_ThatFails_ShowsTheReason_AndKeepsTheText()
    {
        _client.Outcome = new InboxReplyOutcome(null, "Na automatickou zprávu nelze odpovědět.");
        var cut = Render();
        Write(cut, "Děkujeme.");

        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-error]").TextContent, Does.Contain("Na automatickou zprávu nelze odpovědět."));
            Assert.That(cut.Find("textarea").TextContent, Is.EqualTo("Děkujeme."), "what he wrote is not lost");
            Assert.That(cut.FindAll("[data-inbox-reply-sent]"), Is.Empty);
        });
    }

    [Test]
    public void ASecondSend_ClearsTheOldResult()
    {
        _client.Outcome = new InboxReplyOutcome(null, "Odpověď se nepodařilo odeslat.");
        var cut = Render();
        Write(cut, "Děkujeme.");
        Send(cut);
        Assert.That(cut.FindAll("[data-inbox-reply-error]"), Has.Count.EqualTo(1));

        _client.Outcome = new InboxReplyOutcome(
            new InboxReplyResponse { MessageId = Guid.NewGuid(), Recipient = "matka@rodic.test", LoggedToApplication = true }, null);
        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-reply-error]"), Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-reply-sent]"), Has.Count.EqualTo(1));
            Assert.That(_client.Sent, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void WhileSending_TheButtonIsOff()
    {
        _client.Pending = new TaskCompletionSource<InboxReplyOutcome>();
        var cut = Render();
        Write(cut, "Děkujeme.");

        Send(cut);

        Assert.That(cut.Find("[data-inbox-reply-send]").HasAttribute("disabled"), Is.True);

        _client.Pending.SetResult(_client.Outcome);
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-inbox-reply-send]").HasAttribute("disabled"), Is.False));
    }

    // ===== Attachments =====

    [Test]
    public void AddedFiles_AreListedWithTheirSize_AndSentWithTheirContent()
    {
        var cut = Render();
        Write(cut, "V příloze.");

        Pick(cut, Pdf("rozvrh.pdf", 2048), Pdf("mapa.pdf", 1024));
        var listed = cut.FindAll("[data-inbox-reply-file]").Select(f => f.TextContent).ToList();
        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(listed, Has.Count.EqualTo(2));
            Assert.That(listed[0], Does.Contain("rozvrh.pdf").And.Contain("2,0 KB"));
            var sent = _client.Sent.Single().Attachments;
            Assert.That(sent.Select(a => (a.FileName, a.ContentType, a.Data.Length)),
                Is.EqualTo(new[] { ("rozvrh.pdf", "application/pdf", 2048), ("mapa.pdf", "application/pdf", 1024) }));
            Assert.That(cut.FindAll("[data-inbox-reply-file]"), Is.Empty, "a sent reply starts without attachments");
        });
    }

    [Test]
    public void AFile_CanBeTakenBack()
    {
        var cut = Render();
        Write(cut, "V příloze.");
        Pick(cut, Pdf("rozvrh.pdf"), Pdf("mapa.pdf"));

        cut.FindAll("[data-inbox-reply-file-remove]")[0].Click();
        Send(cut);

        Assert.That(_client.Sent.Single().Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "mapa.pdf" }));
    }

    [Test]
    public void TheRemoveButton_NamesItsFile()
    {
        var cut = Render();
        Pick(cut, Pdf("rozvrh.pdf"));

        Assert.That(cut.Find("[data-inbox-reply-file-remove]").GetAttribute("aria-label"), Is.EqualTo("Odebrat přílohu rozvrh.pdf"));
    }

    [Test]
    public void MoreFilesThanTheServerTakes_AreRefused_WithoutAddingAny()
    {
        var cut = Render();
        var files = Enumerable.Range(1, InboxReplyClient.MaxAttachmentCount + 1).Select(i => (IBrowserFile)Pdf($"soubor{i}.pdf")).ToArray();

        Pick(cut, files);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-attachment-error]").TextContent, Is.EqualTo("Odpověď může mít nejvýše 10 příloh."));
            Assert.That(cut.FindAll("[data-inbox-reply-file]"), Is.Empty);
        });
    }

    [Test]
    public void FilesThatTogetherAreTooLarge_AreRefused()
    {
        var cut = Render();
        Pick(cut, new FakeBrowserFile("velky.pdf", "application/pdf", 5 * 1024 * 1024));

        Pick(cut, new FakeBrowserFile("dalsi.pdf", "application/pdf", 4 * 1024 * 1024));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-attachment-error]").TextContent, Does.Contain("nesmí mít víc než 8,0 MB"));
            Assert.That(cut.FindAll("[data-inbox-reply-file]"), Has.Count.EqualTo(1), "the first one stays");
        });
    }

    [Test]
    public void AFileThatCannotBeRead_SaysSo()
    {
        var cut = Render();

        Pick(cut, new FakeBrowserFile("rozvrh.pdf", "application/pdf", 10) { Detached = true });

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-attachment-error]").TextContent, Does.Contain("Soubor se nepodařilo načíst."));
            Assert.That(cut.FindAll("[data-inbox-reply-file]"), Is.Empty);
        });
    }

    [Test]
    public void Send_ThatFails_KeepsTheAttachmentsToo()
    {
        _client.Outcome = new InboxReplyOutcome(null, InboxReplyClient.TooLarge);
        var cut = Render();
        Write(cut, "V příloze.");
        Pick(cut, Pdf("rozvrh.pdf"));

        Send(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-error]").TextContent, Does.Contain("Přílohy jsou příliš velké."));
            Assert.That(cut.FindAll("[data-inbox-reply-file]"), Has.Count.EqualTo(1));
        });
    }
}
