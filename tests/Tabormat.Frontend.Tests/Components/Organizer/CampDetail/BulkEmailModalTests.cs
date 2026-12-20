using System.Net;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>
/// The form of the bulk e-mail with the variables of the parents (D-125) and with the draft of an AI assistant (D-126): the quick reply goes in with its variables, a name nobody fills in is
/// named, the preview shows what one picked parent would read, the text a page gives the form is a start the person edits, and a draft's id travels with the person's send.
/// </summary>
[TestFixture]
public class BulkEmailModalTests
{
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly Guid FirstApplication = Guid.NewGuid();
    private static readonly Guid SecondApplication = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeReadinessApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private StubHttpMessageHandler _http = null!;
    private int _sent;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeReadinessApiClient();
        _notifications = new FakeNotificationService();
        _http = new StubHttpMessageHandler();
        _http.RespondJson(new BulkEmailResponse { RecipientCount = 2, EmailSendLogId = Guid.NewGuid() }, HttpStatusCode.Accepted);
        _sent = 0;
        _api.Recipients = new BulkEmailRecipientsResponse
        {
            ParentCount = 2,
            Items =
            [
                new BulkEmailRecipientResponse { ApplicationId = FirstApplication, ChildName = "Anička Nováková", GuardianName = "Marie Nováková", HasParentEmail = true },
                new BulkEmailRecipientResponse { ApplicationId = SecondApplication, ChildName = "Honza Svoboda", GuardianName = null, HasParentEmail = false },
            ],
        };
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton(new HttpClient(_http) { BaseAddress = new Uri("http://localhost/") });
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        _ctx.Dispose();
    }

    private IRenderedComponent<BulkEmailModal> Render(Action<ComponentParameterCollectionBuilder<BulkEmailModal>>? customize = null, Guid? organizerId = null)
    {
        var cut = _ctx.Render<BulkEmailModal>(p =>
        {
            p.Add(x => x.CampId, CampId)
                .Add(x => x.OrganizerId, organizerId ?? OrganizerId)
                .Add(x => x.SelectedIds, new[] { FirstApplication, SecondApplication })
                .Add(x => x.OnSent, EventCallback.Factory.Create(this, () => _sent++));
            customize?.Invoke(p);
        });
        return cut;
    }

    private static string BodyOf(IRenderedComponent<BulkEmailModal> cut) => cut.Find("[data-bulk-email-body]").GetAttribute("value") ?? cut.Find("[data-bulk-email-body]").TextContent;

    [TestCase("subject")]
    [TestCase("body")]
    public void Leader_HasNoSnippetsAndCannotPreviewOrSendPaymentInformation(string field)
    {
        var cut = Render(p => p.Add(x => x.TeamMember, true).Add(x => x.InitialSubject, "Sraz").Add(x => x.InitialBody, "Ahoj {{childName}}"));
        Assert.That(cut.FindAll("[data-reply-snippet-picker]"), Is.Empty);
        Assert.That(cut.Find("[data-bulk-email-variables-hint]").TextContent, Does.Contain("childName").And.Not.Contain("missingItems"));

        cut.Find($"[data-bulk-email-{field}]").Input("Chybí {{ missingItems }}");
        Assert.That(cut.FindAll("[data-bulk-email-preview-show]"), Is.Empty);
        Assert.That(cut.Find("[data-bulk-email-submit]").HasAttribute("disabled"), Is.True);

        cut.Find($"[data-bulk-email-{field}]").Input("Sraz {{campName}}");
        cut.Find("[data-bulk-email-submit]").Click();
        Assert.That(_sent, Is.EqualTo(1));
    }

    // ===== The text a page gives the form =====

    [Test]
    public void TheFormStartsWithTheTextOfThePage_AndThePersonEditsItBeforeSending()
    {
        var cut = Render(p => p.Add(x => x.InitialSubject, "Co chybí: {{childName}}").Add(x => x.InitialBody, "Chybí: {{missingItems}}"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-subject]").GetAttribute("value"), Is.EqualTo("Co chybí: {{childName}}"));
            Assert.That(BodyOf(cut), Is.EqualTo("Chybí: {{missingItems}}"));
            Assert.That(cut.FindAll("[data-bulk-email-draft-note]"), Is.Empty, "no draft of an assistant here");
        });

        cut.Find("[data-bulk-email-body]").Input("Chybí: {{missingItems}} Děkujeme.");
        cut.Find("[data-bulk-email-submit]").Click();

        Assert.That(_http.Requests.Single().Fields["Body"], Is.EqualTo("Chybí: {{missingItems}} Děkujeme."));
    }

    [Test]
    public void TheForm_NamesTheVariables_AndWarnsOnlyOfAnUnknownOne()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-bulk-email-variables-hint]").TextContent, Does.Contain("{{childName}}").And.Contain("{{missingItems}}"));
        Assert.That(cut.FindAll("[data-bulk-email-unknown-variables]"), Is.Empty);

        cut.Find("[data-bulk-email-body]").Input("Dobrý den {{guardianName}}, {{chiledName}}");

        var warning = cut.Find("[data-bulk-email-unknown-variables]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(warning, Does.Contain("{{chiledName}}"));
            Assert.That(warning, Does.Not.Contain("guardianName"), "a known variable is not a warning");
        });
    }

    [Test]
    public void AnUnknownVariableInTheSubject_IsNamedToo_AndTheSendIsNotBlocked()
    {
        var cut = Render();
        cut.Find("[data-bulk-email-subject]").Input("Zpráva {{unknown}}");
        cut.Find("[data-bulk-email-body]").Input("Text");

        Assert.That(cut.Find("[data-bulk-email-unknown-variables]").TextContent, Does.Contain("{{unknown}}"));

        cut.Find("[data-bulk-email-submit]").Click();

        Assert.That(_http.Requests, Has.Count.EqualTo(1));
    }

    // ===== Quick replies =====

    [Test]
    public void AQuickReply_GoesInWithItsVariables_BecauseTheServerFillsThemInPerParent()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet(body: "Dobrý den, {{childName}} je přijata.");
        _api.Items.Add(snippet);
        var cut = Render();

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(BodyOf(cut), Is.EqualTo("Dobrý den, {{childName}} je přijata."));
            Assert.That(_api.Renders, Is.Empty, "there is no application to fill it in for: the server does it for every parent when it sends");
            Assert.That(cut.FindAll("[data-reply-snippet-unfilled]"), Is.Empty);
            Assert.That(_http.Requests, Is.Empty);
        });
    }

    [Test]
    public void AQuickReply_IsAddedBelowTheText_AndRefusedWhenTheTextWouldBeTooLong()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet(body: new string('x', 100));
        _api.Items.Add(snippet);
        var cut = Render(p => p.Add(x => x.InitialBody, new string('a', 4950)));

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-error]").TextContent, Does.Contain("víc než 5 000 znaků"));
            Assert.That(BodyOf(cut), Has.Length.EqualTo(4950));
        });
    }

    [Test]
    public void WithoutAnOrganizer_NoPickerIsShown()
    {
        var cut = Render(organizerId: Guid.Empty);

        Assert.That(cut.FindAll("[data-reply-snippet-picker]"), Is.Empty);
    }

    // ===== Preview =====

    [Test]
    public void ThePreview_ListsTheRecipients_AndShowsWhatTheOnePickedWouldRead()
    {
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj {{childName}}").Add(x => x.InitialBody, "Text pro {{childName}}"));

        var options = cut.FindAll("[data-bulk-email-preview-recipient] option").Select(o => o.TextContent).ToList();
        Assert.That(options, Is.EqualTo(new[] { "Anička Nováková – Marie Nováková", "Honza Svoboda (bez e-mailu)" }));
        Assert.That(cut.FindAll("[data-bulk-email-preview-result]"), Is.Empty, "nothing is shown until it is asked for");

        cut.Find("[data-bulk-email-preview-show]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.RecipientCalls.Single(), Is.EquivalentTo(new[] { FirstApplication, SecondApplication }));
            Assert.That(_api.PreviewCalls.Single().ApplicationId, Is.EqualTo(FirstApplication));
            Assert.That(cut.Find("[data-bulk-email-preview-subject]").TextContent, Is.EqualTo("Ahoj Anička"));
            Assert.That(cut.Find("[data-bulk-email-preview-body]").TextContent, Is.EqualTo("Text pro Anička"));
            Assert.That(_http.Requests, Is.Empty, "a preview sends nothing");
        });
    }

    [Test]
    public void ThePreview_OfAnotherRecipient_AsksForThatApplication_AndDropsTheOldResult()
    {
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text"));
        cut.Find("[data-bulk-email-preview-show]").Click();

        cut.Find("[data-bulk-email-preview-recipient]").Change(SecondApplication.ToString());

        Assert.That(cut.FindAll("[data-bulk-email-preview-result]"), Is.Empty);

        cut.Find("[data-bulk-email-preview-show]").Click();

        Assert.That(_api.PreviewCalls.Last().ApplicationId, Is.EqualTo(SecondApplication));
    }

    [Test]
    public void ThePreview_SendsTheSelection_SoSiblingsOfOneParentArePreviewedAsTheOneEmailTheyGet()
    {
        _api.Preview = request => new BulkEmailPreviewResponse { Subject = request.Subject, Body = request.Body, ChildName = "Anička a Honza", ApplicationCount = 2 };
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text"));

        cut.Find("[data-bulk-email-preview-show]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.PreviewCalls.Single().ApplicationIds, Is.EquivalentTo(new[] { FirstApplication, SecondApplication }), "the server groups the selection by the address, as the send does");
            Assert.That(cut.Find("[data-bulk-email-preview-siblings]").TextContent, Does.Contain("2").And.Contain("Anička a Honza").And.Contain("jeden e-mail pro všechny"));
        });
    }

    [Test]
    public void ThePreviewOfOneApplication_SaysNothingAboutSiblings()
    {
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text"));

        cut.Find("[data-bulk-email-preview-show]").Click();

        Assert.That(cut.FindAll("[data-bulk-email-preview-siblings]"), Is.Empty);
    }

    [Test]
    public void AChangedText_MakesThePreviewSayItIsOld_UntilItIsShownAgain()
    {
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text"));
        cut.Find("[data-bulk-email-preview-show]").Click();
        Assert.That(cut.FindAll("[data-bulk-email-preview-stale]"), Is.Empty, "the preview is of the text as it stands");

        cut.Find("[data-bulk-email-body]").Input("Úplně jiný text");

        Assert.That(cut.Find("[data-bulk-email-preview-stale]").TextContent, Does.Contain("od tohoto náhledu změnil"));

        cut.Find("[data-bulk-email-preview-show]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-bulk-email-preview-stale]"), Is.Empty);
            Assert.That(cut.Find("[data-bulk-email-preview-body]").TextContent, Is.EqualTo("Úplně jiný text"));
        });
    }

    [Test]
    public void ThePreview_IsOffWhileTheSubjectOrTheTextIsEmpty()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-bulk-email-preview-show]").HasAttribute("disabled"), Is.True);

        cut.Find("[data-bulk-email-subject]").Input("Předmět");
        cut.Find("[data-bulk-email-body]").Input("Text");

        Assert.That(cut.Find("[data-bulk-email-preview-show]").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void ThePreview_NamesAVariableTheServerDidNotFill()
    {
        _api.Preview = request => new BulkEmailPreviewResponse { Subject = request.Subject, Body = request.Body, UnknownVariables = ["nope"] };
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text {{nope}}"));

        cut.Find("[data-bulk-email-preview-show]").Click();

        Assert.That(cut.Find("[data-bulk-email-preview-unknown]").TextContent, Does.Contain("{{nope}}"));
    }

    [Test]
    public void TypingInTheText_DoesNotAskTheServerForTheRecipientsAgain()
    {
        var cut = Render();

        cut.Find("[data-bulk-email-body]").Input("a");
        cut.Find("[data-bulk-email-body]").Input("ab");
        cut.Find("[data-bulk-email-subject]").Input("c");

        Assert.That(_api.RecipientCalls, Has.Count.EqualTo(1));
    }

    [Test]
    public void IfTheRecipientsCannotBeRead_ThePreviewSaysSo_AndTheFormStillSends()
    {
        _api.RecipientsException = ApiErrorResponses.ServiceError(500, "Chyba serveru.");
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text"));

        Assert.That(cut.Find("[data-bulk-email-preview-error]").TextContent, Is.EqualTo("Chyba serveru."));

        cut.Find("[data-bulk-email-submit]").Click();

        Assert.That(_http.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void AFailedPreview_ShowsTheReason()
    {
        _api.PreviewException = ApiErrorResponses.ServiceError(400, "Přihláška není u této akce.");
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text"));

        cut.Find("[data-bulk-email-preview-show]").Click();

        Assert.That(cut.Find("[data-bulk-email-preview-error]").TextContent, Is.EqualTo("Přihláška není u této akce."));
    }

    [Test]
    public void SelectedApplicationsOfAnotherEvent_AreSaidToBeNone()
    {
        _api.Recipients = new BulkEmailRecipientsResponse();

        var cut = Render();

        Assert.That(cut.Find("[data-bulk-email-preview-none]").TextContent, Does.Contain("není u této akce"));
    }

    // ===== The draft of an AI assistant =====

    [Test]
    public void ADraftOfAnAssistant_IsOnlyAStartingText_ThatSaysWhoWroteIt_AndThatNothingWentOut()
    {
        var cut = Render(p => p
            .Add(x => x.InitialSubject, "Koncept")
            .Add(x => x.InitialBody, "Text od AI")
            .Add(x => x.ProposalId, Guid.NewGuid())
            .Add(x => x.DraftClientName, "Claude"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-draft-note]").TextContent, Does.Contain("Text napsal AI asistent (Claude). Nic se neodeslalo."));
            Assert.That(_http.Requests, Is.Empty, "opening it sends nothing");
        });
    }

    [Test]
    public void TheSendOfAPerson_CarriesTheIdOfTheDraft_SoTheServerClosesIt()
    {
        var proposalId = Guid.NewGuid();
        var cut = Render(p => p.Add(x => x.InitialSubject, "Koncept").Add(x => x.InitialBody, "Text od AI").Add(x => x.ProposalId, proposalId));

        cut.Find("[data-bulk-email-submit]").Click();

        var request = _http.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Fields["ProposalId"], Is.EqualTo(proposalId.ToString()));
            Assert.That(request.Fields["Subject"], Is.EqualTo("Koncept"));
            Assert.That(_sent, Is.EqualTo(1));
        });
    }

    [Test]
    public void WithoutADraft_NoProposalIdIsSent()
    {
        var cut = Render(p => p.Add(x => x.InitialSubject, "Ahoj").Add(x => x.InitialBody, "Text"));

        cut.Find("[data-bulk-email-submit]").Click();

        Assert.That(_http.Requests.Single().Fields.ContainsKey("ProposalId"), Is.False);
    }

    [Test]
    public void AFailedSendOfADraft_ShowsTheReason_KeepsTheForm_AndTellsNobodyItWasSent()
    {
        _http.Respond(HttpStatusCode.Conflict, "{\"error\":\"Koncept už byl odeslán.\"}");
        var cut = Render(p => p.Add(x => x.InitialSubject, "Koncept").Add(x => x.InitialBody, "Text").Add(x => x.ProposalId, Guid.NewGuid()));

        cut.Find("[data-bulk-email-submit]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-error]").TextContent, Does.Contain("Koncept už byl odeslán."));
            Assert.That(_sent, Is.Zero);
            Assert.That(_notifications.SuccessMessages, Is.Empty);
        });
    }

    [Test]
    public void ASendWithoutASubject_AsksForOne_AndSendsNothing()
    {
        var cut = Render(p => p.Add(x => x.InitialBody, "Text"));

        cut.Find("[data-bulk-email-submit]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-error]").TextContent, Does.Contain("Předmět e-mailu je povinný."));
            Assert.That(_http.Requests, Is.Empty);
        });
    }
}
