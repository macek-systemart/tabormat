using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.MailSettings;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.MailSettings;

/// <summary>
/// The card "Rychlé odpovědi" of the mail settings (D-125): the list with the order, "navrhované" replies the organizer adds with "Přidat", the editor that names a variable nobody fills in,
/// the delete that asks first, the mark of a reply an AI assistant wrote, and the states of a failed load and a full list.
/// </summary>
[TestFixture]
public class ReplySnippetsCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeReplySnippetsApiClient _api = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeReplySnippetsApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ReplySnippetsCard> Render()
    {
        var cut = _ctx.Render<ReplySnippetsCard>(p => p.Add(x => x.OrganizerId, OrganizerId));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-reply-snippets-skeleton]"), Is.Empty));
        return cut;
    }

    private static SuggestedReplySnippetResponse Suggestion(string key = "missing", string name = "Co chybí", string body = "Chybí: {{missingItems}}") => new() { Key = key, Name = name, Body = body };

    // ===== The list =====

    [Test]
    public void TheCard_HasAnH2_AndNamesTheVariables()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reply-snippets-card] h2").TextContent, Is.EqualTo("Rychlé odpovědi"));
            foreach (var name in ReplyVariables.Names)
            {
                Assert.That(cut.Find("[data-reply-snippets-card]").TextContent, Does.Contain("{{" + name + "}}"), name);
            }
        });
    }

    [Test]
    public void WithoutReplies_SaysSo_AndOffersTheSuggestedOnes()
    {
        _api.Suggested.Add(Suggestion());

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reply-snippets-empty]").TextContent, Does.Contain("Zatím nemáte žádnou rychlou odpověď"));
            Assert.That(cut.Find("[data-reply-snippet-suggestion='missing'] h4").TextContent, Is.EqualTo("Co chybí"));
            Assert.That(cut.Find("[data-reply-snippets-suggested] h3").TextContent, Is.EqualTo("Navrhované"));
        });
    }

    [Test]
    public void TheRepliesAreListedInTheirOrder_WithTheirText()
    {
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("První", "Text prvního."));
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("Druhá", "Text druhé."));

        var cut = Render();

        var names = cut.FindAll("[data-reply-snippet-name]").Select(e => e.TextContent).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(names, Is.EqualTo(new[] { "První", "Druhá" }));
            Assert.That(cut.FindAll("[data-reply-snippet-body]").Select(e => e.TextContent), Is.EqualTo(new[] { "Text prvního.", "Text druhé." }));
            Assert.That(cut.FindAll("[data-reply-snippets-empty]"), Is.Empty);
        });
    }

    [Test]
    public void AReplyThatAnAssistantWrote_SaysSo_AndAPersonsDoesNot()
    {
        var mine = FakeReplySnippetsApiClient.Snippet("Moje");
        var theirs = FakeReplySnippetsApiClient.Snippet("Od AI", ai: "Claude");
        _api.Items.Add(mine);
        _api.Items.Add(theirs);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll($"[data-reply-snippet='{mine.Id}'] [data-reply-snippet-ai]"), Is.Empty);
            Assert.That(cut.Find($"[data-reply-snippet='{theirs.Id}'] [data-reply-snippet-ai]").TextContent, Does.Contain("vytvořil AI asistent").And.Contain("Claude"));
        });
    }

    [Test]
    public void AReplyOfAnAssistantWithWarnings_ShowsThemInTheList_AsADraftWould()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet("Platba", "Doplatek na účet 987654321/0100.", ai: "Claude");
        snippet.Warnings = [new McpProposalWarning { Code = "foreign_account", Message = "Text uvádí číslo bankovního účtu, které není vaše.", Field = "body" }];
        var calm = FakeReplySnippetsApiClient.Snippet("Klidná", "Dobrý den.", ai: "Claude");
        _api.Items.Add(snippet);
        _api.Items.Add(calm);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find($"[data-reply-snippet='{snippet.Id}'] [data-reply-snippet-warning]").TextContent, Does.Contain("číslo bankovního účtu"));
            Assert.That(cut.FindAll($"[data-reply-snippet='{calm.Id}'] [data-reply-snippet-warning]"), Is.Empty);
        });
    }

    [Test]
    public void AReplyWithAnUnknownVariable_SaysWhichOne()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet(body: "Dobrý den, {{childNmae}}.");
        snippet.UnknownVariables = ["childNmae"];
        _api.Items.Add(snippet);

        var cut = Render();

        Assert.That(cut.Find("[data-reply-snippet-unknown]").TextContent, Does.Contain("{{childNmae}}"));
    }

    // ===== Order =====

    [Test]
    public void TheFirstCannotGoUp_TheLastCannotGoDown()
    {
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("První"));
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("Druhá"));

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-reply-snippet-up]")[0].HasAttribute("disabled"), Is.True);
            Assert.That(cut.FindAll("[data-reply-snippet-up]")[1].HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll("[data-reply-snippet-down]")[0].HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll("[data-reply-snippet-down]")[1].HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void MovingAReplyDown_SendsTheNewOrder_AndShowsIt()
    {
        var first = FakeReplySnippetsApiClient.Snippet("První");
        var second = FakeReplySnippetsApiClient.Snippet("Druhá");
        _api.Items.Add(first);
        _api.Items.Add(second);
        var cut = Render();

        cut.FindAll("[data-reply-snippet-down]")[0].Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Reorders.Single(), Is.EqualTo(new[] { second.Id, first.Id }));
            Assert.That(cut.FindAll("[data-reply-snippet-name]").Select(e => e.TextContent), Is.EqualTo(new[] { "Druhá", "První" }));
        });
    }

    // ===== Suggested =====

    [Test]
    public void AddingASuggestedReply_MakesItTheOrganizersOwn_AndTakesItOutOfTheSuggestions()
    {
        var suggestion = Suggestion();
        _api.Suggested.Add(suggestion);
        var cut = Render();
        // the server stops suggesting what the organizer has
        _api.Suggested.Clear();

        cut.Find("[data-reply-snippet-suggestion='missing'] [data-reply-snippet-suggestion-add]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Created.Single().Name, Is.EqualTo("Co chybí"));
            Assert.That(_api.Created.Single().Body, Is.EqualTo("Chybí: {{missingItems}}"));
            Assert.That(cut.FindAll("[data-reply-snippet-name]").Select(e => e.TextContent), Is.EqualTo(new[] { "Co chybí" }));
            Assert.That(cut.FindAll("[data-reply-snippets-suggested]"), Is.Empty);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Rychlá odpověď je přidaná."));
        });
    }

    [Test]
    public void AFullList_OffersNothingMore_AndSaysWhy()
    {
        _api.MaxCount = 1;
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet());
        _api.Suggested.Add(Suggestion());

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reply-snippet-add]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-reply-snippet-suggestion-add]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-reply-snippets-full]").TextContent, Does.Contain("víc jich být nemůže"));
        });
    }

    // ===== The editor =====

    [Test]
    public void ANewReply_NeedsANameAndATextBeforeItIsSent()
    {
        var cut = Render();
        cut.Find("[data-reply-snippet-add]").Click();

        cut.Find("[data-reply-snippet-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Zadejte název.").And.Contain("Napište text odpovědi."));
            Assert.That(_api.Created, Is.Empty);
        });
    }

    [Test]
    public void ANewReply_IsSaved_AndTheListShowsIt()
    {
        var cut = Render();
        cut.Find("[data-reply-snippet-add]").Click();
        cut.Find("[data-reply-snippet-form] input[type=text]").Input("  Platba přijata ");
        cut.Find("[data-reply-snippet-form] textarea").Input("Platbu jsme přijali.");

        cut.Find("[data-reply-snippet-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Created.Single().Name, Is.EqualTo("Platba přijata"), "the name is trimmed");
            Assert.That(_api.Created.Single().Body, Is.EqualTo("Platbu jsme přijali."));
            Assert.That(cut.FindAll("[data-reply-snippet-form]"), Is.Empty, "the editor closes");
            Assert.That(cut.Find("[data-reply-snippet-name]").TextContent, Is.EqualTo("Platba přijata"));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Rychlá odpověď je přidaná."));
        });
    }

    [Test]
    public void AVariableButton_AddsTheVariableToTheText()
    {
        var cut = Render();
        cut.Find("[data-reply-snippet-add]").Click();
        cut.Find("[data-reply-snippet-form] textarea").Input("Dobrý den,");

        cut.Find("[data-reply-snippet-variable='childName']").Click();

        Assert.That(cut.Find("[data-reply-snippet-form] textarea").GetAttribute("value") ?? cut.Find("[data-reply-snippet-form] textarea").TextContent, Is.EqualTo("Dobrý den, {{childName}}"));
    }

    [Test]
    public void TheEditor_NamesAVariableNobodyFillsIn_AndStillSaves()
    {
        var cut = Render();
        cut.Find("[data-reply-snippet-add]").Click();
        cut.Find("[data-reply-snippet-form] input[type=text]").Input("Chyba");
        cut.Find("[data-reply-snippet-form] textarea").Input("Dobrý den {{chiledName}}");

        Assert.That(cut.Find("[data-reply-snippet-form-unknown]").TextContent, Does.Contain("{{chiledName}}"));

        cut.Find("[data-reply-snippet-save]").Click();

        Assert.That(_api.Created, Has.Count.EqualTo(1), "a warning is not a block: the text goes as written");
    }

    [Test]
    public void EditingAReply_StartsFromItsText_AndSavesTheChange()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet("Stará", "Starý text.", ai: "Claude");
        _api.Items.Add(snippet);
        var cut = Render();

        cut.Find("[data-reply-snippet-edit]").Click();
        Assert.That(cut.Find("[data-reply-snippet-form] h3").TextContent, Is.EqualTo("Úprava rychlé odpovědi"));
        cut.Find("[data-reply-snippet-form] textarea").Input("Nový text.");
        cut.Find("[data-reply-snippet-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Updated.Single().Id, Is.EqualTo(snippet.Id));
            Assert.That(_api.Updated.Single().Request.Body, Is.EqualTo("Nový text."));
            Assert.That(cut.FindAll("[data-reply-snippet-ai]"), Is.Empty, "a person saved it, so it is no longer the assistant's");
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Rychlá odpověď je uložená."));
        });
    }

    [Test]
    public void ACancelledEdit_ChangesNothing()
    {
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet());
        var cut = Render();
        cut.Find("[data-reply-snippet-edit]").Click();

        cut.Find("[data-reply-snippet-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-reply-snippet-form]"), Is.Empty);
            Assert.That(_api.Updated, Is.Empty);
        });
    }

    [Test]
    public void AFailedSave_ShowsTheReason_AndKeepsTheEditorWithTheText()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(400, "Rychlých odpovědí může být nejvýše 30.");
        var cut = Render();
        cut.Find("[data-reply-snippet-add]").Click();
        cut.Find("[data-reply-snippet-form] input[type=text]").Input("Název");
        cut.Find("[data-reply-snippet-form] textarea").Input("Text");

        cut.Find("[data-reply-snippet-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reply-snippets-error]").TextContent, Is.EqualTo("Rychlých odpovědí může být nejvýše 30."));
            Assert.That(cut.FindAll("[data-reply-snippet-form]"), Has.Count.EqualTo(1));
        });
    }

    // ===== Delete =====

    [Test]
    public void Delete_AsksFirst_AndOnlyThenDeletes()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet("Zbytečná");
        _api.Items.Add(snippet);
        var cut = Render();

        cut.Find("[data-reply-snippet-delete]").Click();

        Assert.That(_api.Deleted, Is.Empty, "nothing is deleted before the answer");
        Assert.That(cut.Markup, Does.Contain("Smazat rychlou odpověď?"));

        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Deleted.Single(), Is.EqualTo(snippet.Id));
            Assert.That(cut.FindAll("[data-reply-snippet]"), Is.Empty);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Rychlá odpověď je smazaná."));
        });
    }

    [Test]
    public void Delete_CancelledInTheDialog_DeletesNothing()
    {
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet());
        var cut = Render();
        cut.Find("[data-reply-snippet-delete]").Click();

        cut.Find("[data-cancel]").Click();

        Assert.That(_api.Deleted, Is.Empty);
    }

    // ===== A failed load =====

    [Test]
    public void AFailedLoad_ShowsTheError_AndRetryLoadsAgain()
    {
        _api.ListException = ApiErrorResponses.ServiceError(500, "Chyba serveru.");
        var cut = Render();

        Assert.That(cut.Find("[data-reply-snippets-card='error'] h2").TextContent, Is.EqualTo("Rychlé odpovědi"));

        _api.ListException = null;
        _api.Items.Add(FakeReplySnippetsApiClient.Snippet("Načtená"));
        cut.Find("[data-retry-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.ListCalls, Is.EqualTo(2));
            Assert.That(cut.Find("[data-reply-snippet-name]").TextContent, Is.EqualTo("Načtená"));
        });
    }
}
