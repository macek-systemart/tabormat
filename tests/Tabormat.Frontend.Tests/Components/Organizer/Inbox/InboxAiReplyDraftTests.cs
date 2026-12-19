using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>"Koncept od AI asistenta" (D-120): the answer an assistant wrote and did not send; the organizer reads it, edits it, sends it or discards it.</summary>
[TestFixture]
public class InboxAiReplyDraftTests
{
    private BunitContext _ctx = null!;
    private FakeInboxReplyClient _reply = null!;
    private InboxDetailApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private int _sent;
    private int _discarded;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _reply = new FakeInboxReplyClient();
        _api = new InboxDetailApiClient();
        _notifications = new FakeNotificationService();
        _sent = 0;
        _discarded = 0;
        _ctx.Services.AddSingleton<IInboxReplyClient>(_reply);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static InboxReplyDraftResponse Draft(string body = "Dobrý den, děkujeme za zprávu.") => new()
    {
        Body = body, ClientName = "Claude", CreatedAt = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc), UpdatedAt = new DateTime(2026, 12, 5, 9, 30, 0, DateTimeKind.Utc),
    };

    private IRenderedComponent<InboxAiReplyDraft> Render(InboxReplyDraftResponse? draft = null, Action<InboxMessageDetailResponse>? customize = null, Action? onAssign = null) =>
        _ctx.Render<InboxAiReplyDraft>(p =>
        {
            p.Add(x => x.OrganizerId, InboxDetail.OrganizerId)
                .Add(x => x.Message, InboxDetail.Message(customize))
                .Add(x => x.Draft, draft ?? Draft())
                .Add(x => x.OnSent, EventCallback.Factory.Create(this, () => _sent++))
                .Add(x => x.OnDiscarded, EventCallback.Factory.Create(this, () => _discarded++));
            if (onAssign is not null)
            {
                p.Add(x => x.OnAssignRequested, EventCallback.Factory.Create(this, onAssign));
            }
        });

    [Test]
    public void Shows_TheDraftAsAnEditableText_WithWhoWroteIt_AndSaysNothingWasSent()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Koncept od AI asistenta"));
            Assert.That(cut.Find("[data-inbox-ai-draft-client]").TextContent, Is.EqualTo("Claude"));
            Assert.That(cut.Find("[data-inbox-ai-draft-origin]").TextContent, Does.Contain("Nic se neodeslalo").And.Contain("odešlete, nebo zahoďte"));
            Assert.That(cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent, Does.Contain("Dobrý den, děkujeme za zprávu."));
            Assert.That(cut.Find("[data-inbox-ai-draft-target]").TextContent, Does.Contain("matka@rodic.test").And.Contain("podpisem"));
            Assert.That(cut.Find("[data-inbox-ai-draft-target]").TextContent, Does.Contain("bez příloh"), "the attachments of the form below do not go with the draft");
        });
    }

    // UX review M3: the name is the one the application chose for itself; a long one is cut in the sentence like on the consent page, so it does not push the rest away.
    [Test]
    public void ALongNameOfTheApplication_IsCutInTheSentence()
    {
        var draft = Draft();
        draft.ClientName = "Claude " + new string('Á', 90);

        var cut = Render(draft);

        Assert.That(cut.Find("[data-inbox-ai-draft-client]").TextContent, Is.EqualTo(AiConsent.ShortName(draft.ClientName)).And.EndWith("…"));
    }

    // The assistant may have read a hostile message: its text is plain text in a field, never markup of the page.
    [Test]
    public void TheText_IsNeverMarkup()
    {
        const string hostile = "<script>alert(1)</script><img src=x onerror=alert(2)><b>tučně</b>";

        var cut = Render(Draft(hostile));

        Assert.That(cut.FindAll("[data-inbox-ai-draft] script, [data-inbox-ai-draft] img, [data-inbox-ai-draft] b"), Is.Empty);
        Assert.That(cut.Find("textarea").TextContent + cut.Find("textarea").GetAttribute("value"), Does.Contain("alert(1)"));
    }

    // ===== What the organizer has to check first (D-120, third correction round): counted by the server, said above the buttons, never a block =====

    private static InboxReplyDraftResponse DraftWith(params InboxReplyDraftWarning[] warnings)
    {
        var draft = Draft();
        draft.Warnings = [.. warnings];
        return draft;
    }

    [Test]
    public void ADraftWithoutWarnings_ShowsNoBlockOfThem()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-ai-draft-warnings]"), Is.Empty);
    }

    [TestCase(InboxReplyDraftWarning.ForeignLink, "Odkaz nebo e-mailová adresa, které nejsou vaše ani této instalace. Ověřte, kam vedou.")]
    [TestCase(InboxReplyDraftWarning.SignedLink, "Odkaz na dokument v této instalaci, který otevře kdokoli, kdo ho dostane. Odkaz z textu smažte.")]
    [TestCase(InboxReplyDraftWarning.ForeignAccount, "Číslo účtu, které nemáte ve fakturačních údajích. Ověřte, že platba půjde vám.")]
    [TestCase(InboxReplyDraftWarning.BirthNumber, "Číslo, které vypadá jako rodné číslo. Rodné číslo e-mailem neposílejte")]
    [TestCase(InboxReplyDraftWarning.HiddenCharacter, "Neviditelné znaky, které mohou změnit, jak text uvidí příjemce")]
    [TestCase(InboxReplyDraftWarning.SenderNotVerified, "Odesílatele se nepodařilo ověřit, zprávu mohl poslat i někdo jiný")]
    public void EachWarning_IsASentenceAboveTheButtons_WithItsOwnMark(InboxReplyDraftWarning warning, string sentence)
    {
        var cut = Render(DraftWith(warning));

        var shown = cut.FindAll($"[data-inbox-ai-draft-warning='{warning}']");
        Assert.That(shown, Has.Count.EqualTo(1));
        Assert.That(shown[0].TextContent, Does.Contain(sentence));
        Assert.That(cut.Find("[data-inbox-ai-draft-warnings]").TextContent, Does.Contain("Před odesláním zkontrolujte"));
        Assert.That(cut.Markup.IndexOf("data-inbox-ai-draft-warnings", StringComparison.Ordinal), Is.LessThan(cut.Markup.IndexOf("data-inbox-ai-draft-send", StringComparison.Ordinal)),
            "the organizer reads them before the button");
    }

    // UX review B-406: said without "Reply-To" (the organizer does not know the word), the two addresses in bold so he compares them, and what to check.
    [Test]
    public void TheWarningOfAnotherAddress_NamesBothAddresses()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.ReplyAddressDiffers), message => message.ReplyAddress = "kancelar@jiny.test");

        var item = cut.Find("[data-inbox-ai-draft-warning='ReplyAddressDiffers']");
        Assert.Multiple(() =>
        {
            Assert.That(item.TextContent, Does.Contain("Zpráva přišla z adresy matka@rodic.test, ale odesílatel chce odpověď na kancelar@jiny.test."));
            Assert.That(item.TextContent, Does.Contain("Ověřte, že ta adresa opravdu patří jemu."));
            Assert.That(item.QuerySelectorAll("strong").Select(s => s.TextContent), Is.EqualTo(new[] { "matka@rodic.test", "kancelar@jiny.test" }));
        });
    }

    // D-120, fourth correction round: the address the answer goes to is the thing a hostile message steers, so it is in bold and the sentence says what to check.
    [Test]
    public void TheWarningOfAnAddressThatIsNotTheFamilys_NamesTheAddress_AndSaysWhatToCheck()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.RecipientNotGuardian), message =>
        {
            message.ApplicationId = Guid.NewGuid();
            message.ReplyAddress = "kancelar@jiny.test";
        });

        var item = cut.Find("[data-inbox-ai-draft-warning='RecipientNotGuardian']");
        Assert.Multiple(() =>
        {
            Assert.That(item.TextContent, Does.Contain("Adresa kancelar@jiny.test není e-mail rodiče přiřazené přihlášky."));
            Assert.That(item.TextContent, Does.Not.Contain("zástupce"), "an address that is nobody's of the application is not explained as a guardian's (UX review D-121)");
            Assert.That(item.TextContent, Does.Contain("Než pošlete údaje o dítěti, ověřte, komu patří."));
            Assert.That(item.QuerySelectorAll("strong").Select(s => s.TextContent), Is.EqualTo(new[] { "kancelar@jiny.test" }));
            Assert.That(item.QuerySelectorAll("[data-inbox-ai-draft-assign]"), Is.Empty, "the message has its application, there is nothing to assign");
        });
    }

    // UX review D-121: the guardian himself writes often, and since D-121 he has the warning too; the sentence says why and that the step is to ask the parent.
    [TestCase(InboxSenderMatch.SecondaryGuardian)]
    [TestCase(InboxSenderMatch.PrimaryGuardian)]
    public void TheWarningOfAReplyToAGuardiansAddress_SaysThatNobodyVerifiedIt_AndToAskTheParent(InboxSenderMatch match)
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.RecipientNotGuardian), message =>
        {
            message.FromAddress = "Otec@Rodic.test";
            message.ReplyAddress = "otec@rodic.test";
            message.Suggestions = [InboxDetail.Candidate(match: match)];
        });

        var item = cut.Find("[data-inbox-ai-draft-warning='RecipientNotGuardian']");
        Assert.Multiple(() =>
        {
            Assert.That(item.TextContent, Does.Contain("Adresa otec@rodic.test je v přihlášce uvedená jako e-mail zástupce, který nikdo neověřil."));
            Assert.That(item.TextContent, Does.Contain("Než pošlete údaje o dítěti, ověřte si u rodiče, že zástupci opravdu patří."));
            Assert.That(item.QuerySelectorAll("strong").Select(s => s.TextContent), Is.EqualTo(new[] { "otec@rodic.test" }));
        });
    }

    // The server knows the guardian's address of the sender (From) only; a reply that goes elsewhere (Reply-To) and a guardian's match of another application keep the plain sentence.
    [Test]
    public void TheWarningOfAReplyToAnotherAddressThanTheGuardians_OrOfAnotherApplicationsGuardian_KeepsThePlainSentence()
    {
        var toReplyTo = Render(DraftWith(InboxReplyDraftWarning.ReplyAddressDiffers, InboxReplyDraftWarning.RecipientNotGuardian), message =>
        {
            message.FromAddress = "otec@rodic.test";
            message.ReplyAddress = "kancelar@jiny.test";
            message.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.SecondaryGuardian)];
        });
        var ofAnother = Render(DraftWith(InboxReplyDraftWarning.RecipientNotGuardian), message =>
        {
            message.FromAddress = "otec@rodic.test";
            message.ReplyAddress = "otec@rodic.test";
            message.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.None), InboxDetail.Candidate(InboxDetail.OtherApplicationId, match: InboxSenderMatch.SecondaryGuardian)];
        });

        Assert.Multiple(() =>
        {
            Assert.That(toReplyTo.Find("[data-inbox-ai-draft-warning='RecipientNotGuardian']").TextContent, Does.Contain("Adresa kancelar@jiny.test není e-mail rodiče přiřazené přihlášky."));
            Assert.That(ofAnother.Find("[data-inbox-ai-draft-warning='RecipientNotGuardian']").TextContent, Does.Contain("Adresa otec@rodic.test není e-mail rodiče přiřazené přihlášky."));
        });
    }

    [Test]
    public void TheWarningOfAMessageWithoutAnApplication_SaysThereIsNoFamilyToCompareWith_AndWhatToDo()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.RecipientNotGuardian), message =>
        {
            message.ApplicationId = null;
            message.ReplyAddress = "matka@rodic.test";
        });

        var item = cut.Find("[data-inbox-ai-draft-warning='RecipientNotGuardian']");
        Assert.Multiple(() =>
        {
            Assert.That(item.TextContent, Does.Contain("Zpráva není přiřazená k přihlášce, takže adresu matka@rodic.test není s čím porovnat."));
            Assert.That(item.TextContent, Does.Contain("Přiřaďte ji k přihlášce, nebo si adresu ověřte jinak."));
            Assert.That(item.QuerySelectorAll("strong").Select(s => s.TextContent), Is.EqualTo(new[] { "matka@rodic.test" }));
            Assert.That(item.QuerySelectorAll("[data-inbox-ai-draft-assign]"), Is.Empty, "without a page that can assign, the step is said, not offered");
        });
    }

    // UX review B-417: a message that is not assigned has the warning always (also from the parent himself), so the step that ends it is in the sentence.
    [Test]
    public void TheWarningOfAMessageWithoutAnApplication_OffersTheAssignmentInTheSentence_AndAsksThePageForIt()
    {
        var asked = 0;
        var cut = Render(DraftWith(InboxReplyDraftWarning.RecipientNotGuardian), message => message.ApplicationId = null, onAssign: () => asked++);

        var item = cut.Find("[data-inbox-ai-draft-warning='RecipientNotGuardian']");
        var button = item.QuerySelector("button[data-inbox-ai-draft-assign]");
        Assert.That(button, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(button!.TextContent, Is.EqualTo("Přiřaďte ji k přihlášce"));
            Assert.That(button.GetAttribute("type"), Is.EqualTo("button"));
            Assert.That(item.TextContent, Does.Contain("Přiřaďte ji k přihlášce, nebo si adresu ověřte jinak."), "the sentence reads the same with the button in it");
        });

        cut.Find("[data-inbox-ai-draft-assign]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(_reply.Sent, Is.Empty, "assigning sends nothing");
        });
    }

    [Test]
    public void TheWarningOfAnAssignedMessage_OffersNoAssignment_EvenWhenThePageCouldAssign()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.RecipientNotGuardian), message => message.ReplyAddress = "kancelar@jiny.test", onAssign: () => { });

        Assert.That(cut.FindAll("[data-inbox-ai-draft-assign]"), Is.Empty);
    }

    [Test]
    public void TheWarningAboutTheRecipient_IsNotATextWarning_SoTheNoteAboutAnEditIsNotSaidWithIt()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.RecipientNotGuardian));

        Assert.That(cut.FindAll("[data-inbox-ai-draft-warnings-note]"), Is.Empty);
    }

    // UX review B-406: one block with a heading and a list, not a box per warning; a standing note, so no role=alert announcing it on every visit.
    [Test]
    public void SeveralWarnings_AreOneListUnderOneHeading_WithoutAnAlertRole()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.ForeignLink, InboxReplyDraftWarning.ForeignAccount, InboxReplyDraftWarning.SenderNotVerified));

        var block = cut.Find("[data-inbox-ai-draft-warnings]");
        Assert.Multiple(() =>
        {
            Assert.That(block.QuerySelector("h3")!.TextContent, Is.EqualTo("Před odesláním zkontrolujte"));
            Assert.That(block.QuerySelectorAll("ul > li[data-inbox-ai-draft-warning]"), Has.Length.EqualTo(3));
            Assert.That(block.QuerySelectorAll("[role]"), Is.Empty);
            Assert.That(block.HasAttribute("role"), Is.False);
        });
    }

    // UX review B-406: Tab goes from the text straight to the buttons, so the send button points at the heading of the warnings; without warnings it points nowhere.
    [Test]
    public void TheSendButton_IsDescribedByTheHeadingOfTheWarnings_OnlyWhenThereAreSome()
    {
        var withWarnings = Render(DraftWith(InboxReplyDraftWarning.SenderNotVerified));
        var describedBy = withWarnings.Find("[data-inbox-ai-draft-send]").GetAttribute("aria-describedby");
        Assert.That(describedBy, Is.Not.Null.And.Not.Empty);
        Assert.That(withWarnings.Find($"#{describedBy}").TextContent, Is.EqualTo("Před odesláním zkontrolujte"));

        var without = Render();
        Assert.That(without.Find("[data-inbox-ai-draft-send]").HasAttribute("aria-describedby"), Is.False);
    }

    // UX review B-406: the warnings about the text are counted on the text as the assistant wrote it, so the note that an edit does not take them away is said only with them.
    [Test]
    public void TheNoteThatAnEditKeepsTheWarnings_IsSaidOnlyWithAWarningAboutTheText()
    {
        var aboutTheMessage = Render(DraftWith(InboxReplyDraftWarning.ReplyAddressDiffers, InboxReplyDraftWarning.SenderNotVerified), m => m.ReplyAddress = "kancelar@jiny.test");
        Assert.That(aboutTheMessage.FindAll("[data-inbox-ai-draft-warnings-note]"), Is.Empty);

        var aboutTheText = Render(DraftWith(InboxReplyDraftWarning.ForeignAccount, InboxReplyDraftWarning.SenderNotVerified));
        Assert.That(aboutTheText.Find("[data-inbox-ai-draft-warnings-note]").TextContent, Does.Contain("platí pro verzi od asistenta, po vaší úpravě nezmizí"));
    }

    [Test]
    public void SeveralWarnings_AreShownInTheOrderTheServerSentThem()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.ForeignLink, InboxReplyDraftWarning.ForeignAccount, InboxReplyDraftWarning.SenderNotVerified));

        var marks = cut.FindAll("[data-inbox-ai-draft-warning]").Select(e => e.GetAttribute("data-inbox-ai-draft-warning")).ToArray();
        Assert.That(marks, Is.EqualTo(new[] { "ForeignLink", "ForeignAccount", "SenderNotVerified" }));
    }

    [Test]
    public void AWarning_NeverBlocksTheSending_TheDecisionIsTheClickOfAPerson()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.ForeignLink, InboxReplyDraftWarning.SenderNotVerified));

        cut.Find("[data-inbox-ai-draft-send]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-ai-draft-send]").HasAttribute("disabled"), Is.False);
            Assert.That(_reply.Sent, Has.Count.EqualTo(1));
            Assert.That(_sent, Is.EqualTo(1));
        });
    }

    [Test]
    public void OnAMessageThatCannotBeAnswered_OnlyTheDiscardIsLeft_AndNoWarningIsShown()
    {
        var cut = Render(DraftWith(InboxReplyDraftWarning.ForeignLink), message => message.CanReply = false);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-ai-draft-warnings]"), Is.Empty, "nothing can be sent, so there is nothing to check before sending");
            Assert.That(cut.FindAll("[data-inbox-ai-draft-send]"), Is.Empty);
        });
    }

    [Test]
    public void Send_SendsTheTextAsEdited_WithoutAttachments_ThroughTheOrdinaryReply_AndTellsThePage()
    {
        var cut = Render();
        cut.Find("textarea").Input("Dobrý den, upravený koncept.");

        cut.Find("[data-inbox-ai-draft-send]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_reply.Sent, Has.Count.EqualTo(1));
            Assert.That(_reply.Sent[0].Body, Is.EqualTo("Dobrý den, upravený koncept."));
            Assert.That(_reply.Sent[0].EmailId, Is.EqualTo(InboxDetail.EmailId));
            Assert.That(_reply.Sent[0].Attachments, Is.Empty);
            Assert.That(_sent, Is.EqualTo(1), "the page reads the e-mail again, the draft is gone");
            Assert.That(_discarded, Is.Zero);
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("matka@rodic.test"));
        });
    }

    // D-125/D-126: a quick reply is put into the text of the draft before sending, filled in for the application of the message; it is the person's send that sends it, nothing before.
    [Test]
    public void AQuickReply_IsPutIntoTheDraftBelowItsText_FilledInForTheApplication_AndSendsNothing()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet();
        _api.Items.Add(snippet);
        var cut = Render();

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(_api.Renders.Single(), Is.EqualTo((snippet.Id, (Guid?)InboxDetail.ApplicationId)));
            Assert.That(cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent, Is.EqualTo("Dobrý den, děkujeme za zprávu.\n\nDobrý den, posudek dítěte Anička jsme přijali."));
            Assert.That(_reply.Sent, Is.Empty, "the quick reply does not send the draft");
            Assert.That(_sent, Is.Zero);
        });
    }

    [Test]
    public void AQuickReply_IsNotFilledInForTheApplication_WhenTheServerWarnsAboutTheAddressOfTheAnswer()
    {
        var snippet = FakeReplySnippetsApiClient.Snippet();
        _api.Items.Add(snippet);
        var draft = Draft();
        draft.Warnings.Add(InboxReplyDraftWarning.RecipientNotGuardian);
        var cut = Render(draft);

        cut.Find("[data-reply-snippet-select]").Change(snippet.Id.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(_api.Renders, Is.Empty, "the answer may go to an address that is nobody's of the family: no name of a child is put in");
            Assert.That(cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent, Does.Contain(snippet.Body));
            Assert.That(cut.Find("[data-reply-snippet-unfilled]").TextContent, Does.Contain("{{childName}}"));
            Assert.That(_reply.Sent, Is.Empty);
        });
    }

    [Test]
    public void Send_WithAnEmptyText_AsksForOne_AndSendsNothing()
    {
        var cut = Render();
        cut.Find("textarea").Input("   ");

        cut.Find("[data-inbox-ai-draft-send]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_reply.Sent, Is.Empty);
            Assert.That(_sent, Is.Zero);
            Assert.That(cut.Markup, Does.Contain("Napište text odpovědi."));
        });
    }

    [Test]
    public void Send_WhenTheServerRefuses_ShowsTheReason_KeepsTheText_AndTheDraftStays()
    {
        _reply.Outcome = new InboxReplyOutcome(null, "Za poslední hodinu jste odeslali příliš mnoho odpovědí.");
        var cut = Render();
        cut.Find("textarea").Input("Můj upravený text");

        cut.Find("[data-inbox-ai-draft-send]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-ai-draft-error]").TextContent, Does.Contain("příliš mnoho odpovědí"));
            Assert.That(_sent, Is.Zero);
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent, Does.Contain("Můj upravený text"));
        });
    }

    // Zahodit asks first (UX review M3): the text cannot be brought back, like a deleted e-mail of the mailbox.
    private static void ConfirmDiscard(IRenderedComponent<InboxAiReplyDraft> cut)
    {
        cut.Find("[data-inbox-ai-draft-discard]").Click();
        cut.Find("[data-confirm]").Click();
    }

    [Test]
    public void Discard_AsksFirst_AndNothingHappensUntilConfirmed()
    {
        var cut = Render();

        cut.Find("[data-inbox-ai-draft-discard]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=dialog]").TextContent, Does.Contain("Zahodit koncept?").And.Contain("nepůjde vrátit"));
            Assert.That(_api.DraftDiscards, Is.Empty);
            Assert.That(_discarded, Is.Zero);
        });
    }

    [Test]
    public void Discard_Cancelled_KeepsTheDraftAndTheEditedText()
    {
        var cut = Render();
        cut.Find("textarea").Input("Můj upravený text");

        cut.Find("[data-inbox-ai-draft-discard]").Click();
        cut.Find("[data-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
            Assert.That(_api.DraftDiscards, Is.Empty);
            Assert.That(_discarded, Is.Zero);
            Assert.That(cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent, Does.Contain("Můj upravený text"));
        });
    }

    [Test]
    public void Discard_AsksTheServer_AndTellsThePage_WithoutSendingAnything()
    {
        var cut = Render();

        ConfirmDiscard(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.DraftDiscards, Is.EqualTo(new[] { InboxDetail.EmailId }));
            Assert.That(_discarded, Is.EqualTo(1));
            Assert.That(_reply.Sent, Is.Empty);
            Assert.That(_sent, Is.Zero);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Koncept byl zahozen."));
        });
    }

    [Test]
    public void Discard_OfADraftThatIsAlreadyGone_IsDone()
    {
        _api.DraftDiscardError = InboxDetail.NotFound();
        var cut = Render();

        ConfirmDiscard(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_discarded, Is.EqualTo(1), "the aim is reached");
            Assert.That(_notifications.ErrorMessages, Is.Empty);
        });
    }

    // UX review M3: the failure is said in the box next to its buttons, as a failed send is, and the focus goes back to Zahodit, which was off meanwhile.
    [Test]
    public void Discard_WhenItFails_SaysSoInTheBox_TheDraftStays_AndTheFocusIsBackOnZahodit()
    {
        _api.DraftDiscardError = InboxDetail.Plain(500, "Chyba serveru.");
        var cut = Render();

        ConfirmDiscard(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_discarded, Is.Zero);
            Assert.That(cut.Find("[data-inbox-ai-draft-error]").TextContent, Is.Not.Empty);
            Assert.That(_notifications.ErrorMessages, Is.Empty, "one message, in the box");
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1));
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.EqualTo(1), "the only focus the box moves is back to Zahodit");
        });
    }

    [Test]
    public void Discard_WhenItFails_OnAMessageThatCannotBeAnswered_StillSaysSo()
    {
        _api.DraftDiscardError = InboxDetail.Plain(500, "Chyba serveru.");
        var cut = Render(customize: m => { m.CanReply = false; m.IsAutomatic = true; });

        ConfirmDiscard(cut);

        Assert.That(cut.FindAll("[data-inbox-ai-draft-error]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void AMessageThatCannotBeAnswered_OffersOnlyToDiscardTheDraft()
    {
        var cut = Render(customize: m => { m.CanReply = false; m.IsAutomatic = true; });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-ai-draft-send]"), Is.Empty);
            Assert.That(cut.FindAll("textarea"), Is.Empty);
            Assert.That(cut.Find("[data-inbox-ai-draft-disabled]").TextContent, Does.Contain("automatickou"));
            Assert.That(cut.FindAll("[data-inbox-ai-draft-discard]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-inbox-ai-draft-origin]").TextContent, Does.Contain("Nic se neodeslalo").And.Not.Contain("odešlete"),
                "the box does not ask to send what cannot be sent");
        });
    }
}
