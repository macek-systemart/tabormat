using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Ai;

/// <summary>
/// The proposals of AI assistants (D-123): every proposal says what it changes, field by field and against the present state, shows an HTML text the way the recipient reads it (a
/// sandboxed frame with no script), puts the findings of the guard in front of the buttons, and "Použít" and "Zahodit" act on this proposal only; a target that changed says so and the
/// button then asks for a confirmation of its own.
/// </summary>
[TestFixture]
public class McpProposalsTests
{
    private BunitContext _ctx = null!;
    private FakeProposalsApiClient _api = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeProposalsApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<McpProposals> Render(
        string? kind = null, Guid? targetId = null, bool compact = false, bool hideWhenEmpty = false, string[]? kinds = null, Action<McpProposalResponse>? onOpenDraft = null,
        bool includeAutoApplied = false)
    {
        var cut = _ctx.Render<McpProposals>(p =>
        {
            p.Add(x => x.Kind, kind).Add(x => x.Kinds, kinds).Add(x => x.TargetId, targetId).Add(x => x.Compact, compact).Add(x => x.HideWhenEmpty, hideWhenEmpty)
                .Add(x => x.IncludeAutoApplied, includeAutoApplied);
            if (onOpenDraft is not null)
            {
                p.Add(x => x.OnOpenDraft, Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, onOpenDraft));
            }
        });
        cut.WaitForState(() => cut.FindAll("[data-proposals-skeleton]").Count == 0);
        return cut;
    }

    /// <summary>A proposal the automatic use of proposals (phase 6) used: applied, marked so, decided at the given time.</summary>
    private static McpProposalResponse AutoApplied(string title = "Informace pro rodiče", bool automatically = true)
    {
        var proposal = FakeProposalsApiClient.Proposal(title: title);
        proposal.Status = McpProposalStatus.Applied;
        proposal.AppliedAutomatically = automatically;
        proposal.DecidedAt = new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc);
        return proposal;
    }

    // Phase 6: what the automatic use made without a click is listed on the page of the AI assistant with its label and a link, and no action.
    [Test]
    public void AProposalUsedAutomatically_IsListedWithItsLabel_AndNoAction()
    {
        _api.Proposals.Add(AutoApplied());
        _api.Proposals.Add(AutoApplied(title: "Změna akce", automatically: false));

        var cut = Render(hideWhenEmpty: true, includeAutoApplied: true);

        var item = cut.Find("[data-proposal-auto]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-proposal-auto]"), Has.Count.EqualTo(1), "one the organizer used himself is not listed");
            Assert.That(item.TextContent, Does.Contain("Informace pro rodiče").And.Contain("Letní tábor"));
            Assert.That(item.QuerySelector("[data-proposal-auto-label]")!.TextContent.Trim(), Is.EqualTo("Použito automaticky"));
            Assert.That(item.QuerySelector("[data-proposal-auto-open]")!.GetAttribute("href"), Is.EqualTo("/organizer/camps/x/edit"));
            Assert.That(item.QuerySelectorAll("button"), Is.Empty, "nothing is left to decide");
            Assert.That(cut.Find("[data-proposals-intro]").TextContent, Does.Contain("použily automaticky"));
            Assert.That(cut.FindAll("[data-proposals-empty]"), Is.Empty);
        });
    }

    [Test]
    public void ProposalsUsedAutomatically_AreNotListed_WhereThePageDoesNotAskForThem()
    {
        _api.Proposals.Add(AutoApplied());

        var cut = Render(hideWhenEmpty: true);

        Assert.That(cut.FindAll("[data-proposals]"), Is.Empty);
    }

    [Test]
    public void AProposal_ShowsWhatItChangesAgainstThePresentState_AndWhoMadeIt()
    {
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(before: "<p>Starý text.</p>", after: "<p>Nový text.</p>"));

        var cut = Render();

        var change = cut.Find("[data-proposal-change]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-proposal-title]").TextContent, Is.EqualTo("Informace pro rodiče – Letní tábor"));
            Assert.That(cut.Find("[data-proposals] > div p").TextContent, Does.Contain("Nic se nezměnilo a nezmění, dokud návrh sami nepoužijete"));
            Assert.That(change.GetAttribute("data-proposal-field"), Is.EqualTo("html"));
            Assert.That(change.TextContent, Does.Contain("Teď").And.Contain("Návrh AI"));
            Assert.That(change.QuerySelector("[data-proposal-value='before']")!.GetAttribute("srcdoc"), Does.Contain("Starý text."));
            Assert.That(change.QuerySelector("[data-proposal-value='after']")!.GetAttribute("srcdoc"), Does.Contain("Nový text."));
            Assert.That(cut.Find("[data-proposal]").TextContent, Does.Contain("Claude"));
        });
    }

    // ===== The draft of a bulk e-mail (D-126): the one kind that is not "used" with a click =====

    private (Guid CampId, Guid First, Guid Second, McpProposalResponse Draft) BulkDraft(string subject = "Co chybí: {{childName}}", string body = "Dobrý den, chybí: {{missingItems}}")
    {
        var campId = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var draft = FakeProposalsApiClient.BulkDraft(campId, [first, second], subject, body);
        _api.Proposals.Add(draft);
        _api.Recipients = new BulkEmailRecipientsResponse
        {
            ParentCount = 2,
            Items = [new BulkEmailRecipientResponse { ApplicationId = first, ChildName = "Anička Nováková", GuardianName = "Marie Nováková", HasParentEmail = true }],
        };
        return (campId, first, second, draft);
    }

    [Test]
    public void ADraftOfABulkEmail_ShowsWhoItIsFor_TheTextAsWritten_AndThatNothingWasSent()
    {
        var (_, _, _, draft) = BulkDraft();

        var cut = Render();

        var card = cut.Find($"[data-proposal-id='{draft.Id}']");
        Assert.Multiple(() =>
        {
            Assert.That(card.QuerySelector("[data-proposal-title]")!.TextContent, Does.StartWith("Koncept hromadného e-mailu"));
            Assert.That(System.Text.RegularExpressions.Regex.Replace(card.QuerySelector("[data-proposal-recipients]")!.TextContent, "\\s+", " ").Trim(),
                Is.EqualTo("Pro 2 přihlášky, e-mailů k odeslání: 2 (jeden na adresu rodiče). Nic se neodeslalo."));
            Assert.That(card.QuerySelector("[data-proposal-field='subject'] [data-proposal-value='after']")!.TextContent, Is.EqualTo("Co chybí: {{childName}}"), "the text with its variables, as the assistant wrote it");
            Assert.That(card.QuerySelector("[data-proposal-field='body'] [data-proposal-value='after']")!.TextContent, Does.Contain("{{missingItems}}"));
            Assert.That(card.QuerySelector("[data-bulk-email-preview-panel]"), Is.Not.Null, "what one parent would read");
        });
    }

    [Test]
    public void AStripOfDraftsOnly_SaysThatTheEmailGoesWhenThePersonSendsIt_NotThatAChangeWaitsToBeUsed()
    {
        BulkDraft();

        var drafts = Render(kinds: [McpProposals.BulkEmailKind], compact: true, onOpenDraft: _ => { });
        var intro = drafts.Find("[data-proposals-intro]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(intro, Does.Contain("připravil koncept e-mailu").And.Contain("až ho sami upravíte a odešlete"));
            Assert.That(intro, Does.Not.Contain("nepoužijete"), "a draft has no \"Použít\"");
        });

        var all = Render();
        Assert.That(all.Find("[data-proposals-intro]").TextContent, Does.Contain("dokud návrh sami nepoužijete"), "the list of all kinds keeps the general line");
    }

    [Test]
    public void ADraftOfABulkEmail_CannotBeUsedWithAClick_ItOpensTheFormInstead()
    {
        var (_, _, _, draft) = BulkDraft();
        McpProposalResponse? opened = null;
        var cut = Render(onOpenDraft: d => opened = d);

        Assert.That(cut.FindAll("[data-proposal-apply]"), Is.Empty, "there is no \"Použít\": the e-mail goes only from the form, by a person");

        cut.Find("[data-proposal-open-draft]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-proposal-open-draft]").TextContent, Does.Contain("Upravit a odeslat"));
            Assert.That(opened?.Id, Is.EqualTo(draft.Id));
            Assert.That(_api.Applied, Is.Empty, "opening the form applies nothing");
            Assert.That(_api.Discarded, Is.Empty);
        });
    }

    [Test]
    public void ADraftOfABulkEmail_OnAPageThatCannotOpenTheForm_LeadsToTheEvent_AndHasNoButtonThatDoesNothing()
    {
        var (_, _, _, draft) = BulkDraft();

        var cut = Render();

        var link = cut.Find("[data-proposal-open-draft-link]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-proposal-open-draft]"), Is.Empty, "no handler, no button");
            Assert.That(cut.FindAll("[data-proposal-apply]"), Is.Empty);
            Assert.That(link.GetAttribute("href"), Is.EqualTo(draft.Link));
            Assert.That(link.TextContent, Does.Contain("Otevřít akci a odeslat"));
            Assert.That(cut.FindAll("[data-proposal-open]"), Is.Empty, "the same way is not offered twice");
        });
    }

    [Test]
    public void ADraftOfABulkEmail_CanBeDiscarded()
    {
        var (_, _, _, draft) = BulkDraft();
        var cut = Render();

        cut.Find("[data-proposal-discard]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Discarded, Is.EqualTo(new[] { draft.Id }));
            Assert.That(cut.FindAll("[data-proposal]"), Is.Empty);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Návrh je zahozený."));
        });
    }

    [Test]
    public void ADraftOfABulkEmail_PutsTheWarningsOfTheGuardInFrontOfTheButtons()
    {
        var (_, _, _, draft) = BulkDraft();
        draft.Warnings.Add(new McpProposalWarning { Code = "foreign_link", Message = "Odkaz, který není váš ani Tabormatu." });
        draft.Warnings.Add(new McpProposalWarning { Code = "unknown_variable", Message = "Proměnná {{chiledName}} se nedoplní." });

        var cut = Render(onOpenDraft: _ => { });

        var codes = cut.FindAll("[data-proposal-warning]").Select(w => w.GetAttribute("data-proposal-warning")).ToList();
        Assert.That(codes, Is.EqualTo(new[] { "foreign_link", "unknown_variable" }));
        Assert.That(cut.Markup.IndexOf("data-proposal-warnings", StringComparison.Ordinal), Is.LessThan(cut.Markup.IndexOf("data-proposal-open-draft", StringComparison.Ordinal)));
    }

    [Test]
    public void ADraftWithoutACount_DoesNotMakeOneUp()
    {
        var (campId, first, second, _) = BulkDraft();
        _api.Proposals.Clear();
        _api.Proposals.Add(FakeProposalsApiClient.BulkDraft(campId, [first, second], recipientCount: null));

        var cut = Render();

        Assert.That(System.Text.RegularExpressions.Regex.Replace(cut.Find("[data-proposal-recipients]").TextContent, "\\s+", " ").Trim(), Is.EqualTo("Pro 2 přihlášky. Nic se neodeslalo."));
    }

    [Test]
    public void TheCardOfASentDraft_GoesAway()
    {
        var (_, _, _, draft) = BulkDraft();
        var cut = Render();

        cut.InvokeAsync(() => cut.Instance.RemoveSent(draft.Id));

        Assert.That(cut.FindAll("[data-proposal]"), Is.Empty);
    }

    [Test]
    public void AStripOfSeveralKinds_ShowsOnlyTheProposalsOfThoseKinds()
    {
        var campId = Guid.NewGuid();
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(kind: "custom_field_update", title: "Změna vlastní otázky", targetId: campId));
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(kind: "custom_field_create", title: "Nová vlastní otázka", targetId: campId));
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(kind: "camp_update", title: "Změna akce", targetId: campId));

        var cut = Render(targetId: campId, compact: true, kinds: ["custom_field_create", "custom_field_update"]);

        Assert.That(cut.FindAll("[data-proposal]").Select(e => e.GetAttribute("data-proposal-kind")), Is.EquivalentTo(new[] { "custom_field_update", "custom_field_create" }),
            "the proposal of another kind of the same event belongs to another tab");
    }

    [Test]
    public void AnHtmlText_IsShownInAFrameThatRunsNothing_AndAPlainValueAsText()
    {
        var proposal = FakeProposalsApiClient.Proposal(after: "<p>Text.</p><script>alert(1)</script>");
        proposal.Changes.Add(new McpProposalChange { Field = "price", Label = "Cena", Before = "1 200 Kč", After = "9 999 Kč", IsHtml = false });
        _api.Proposals.Add(proposal);

        var cut = Render();

        var frame = cut.Find("iframe[data-proposal-value='after']");
        Assert.Multiple(() =>
        {
            Assert.That(frame.GetAttribute("sandbox"), Is.EqualTo(string.Empty), "no scripts, no popups, no same origin");
            Assert.That(frame.GetAttribute("tabindex"), Is.EqualTo("-1"));
            Assert.That(cut.Find("[data-proposal-field='price'] p[data-proposal-value='after']").TextContent, Is.EqualTo("9 999 Kč"));
            Assert.That(cut.Find("[data-proposal-field='price'] p[data-proposal-value='before']").TextContent, Is.EqualTo("1 200 Kč"));
        });
    }

    [Test]
    public void AnEmptyValue_SaysSo_InsteadOfAnEmptyBox()
    {
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(before: null, after: "<p>Nový text.</p>"));

        var cut = Render();

        Assert.That(cut.Find("[data-proposal-value='before']").TextContent, Is.EqualTo("Prázdné"));
    }

    [Test]
    public void TheFindingsOfTheGuard_StandBeforeTheButtons_AndHideNothing()
    {
        var proposal = FakeProposalsApiClient.Proposal();
        proposal.Warnings.Add(new McpProposalWarning { Code = "foreign_link", Message = "Odkaz vede mimo váš web.", Field = "html" });
        proposal.Warnings.Add(new McpProposalWarning { Code = "hidden_character", Message = "Text obsahuje skrytý znak.", Field = "html" });
        _api.Proposals.Add(proposal);

        var cut = Render();

        var warnings = cut.Find("[data-proposal-warnings]");
        Assert.Multiple(() =>
        {
            Assert.That(warnings.GetAttribute("role"), Is.EqualTo("note"));
            Assert.That(warnings.QuerySelectorAll("[data-proposal-warning]").Select(w => w.GetAttribute("data-proposal-warning")), Is.EqualTo(new[] { "foreign_link", "hidden_character" }));
            Assert.That(cut.Find("[data-proposal-apply]"), Is.Not.Null, "a finding is a reason to read, not to hide the proposal");
        });
    }

    [Test]
    public void Apply_UsesThisProposal_Reports_AndTakesItAway()
    {
        var first = FakeProposalsApiClient.Proposal(title: "Informace pro rodiče");
        var second = FakeProposalsApiClient.Proposal(title: "Podpis e-mailů", targetName: null);
        _api.Proposals.AddRange([first, second]);
        ApplyMcpProposalResponse? seen = null;
        var cut = _ctx.Render<McpProposals>(p => p.Add(x => x.OnApplied, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<ApplyMcpProposalResponse>(this, r => seen = r)));
        cut.WaitForElement("[data-proposal]");

        cut.FindAll("[data-proposal-apply]")[0].Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-proposal]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Applied, Is.EqualTo(new[] { (first.Id, false) }), "a proposal that did not change is used without a confirmation");
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Návrh je použitý."));
            Assert.That(seen?.Id, Is.EqualTo(first.Id), "the page learns which proposal was used");
            Assert.That(cut.Find("[data-proposal-title]").TextContent, Is.EqualTo("Podpis e-mailů"));
        });
    }

    [Test]
    public void AChangedTarget_SaysSo_AndTheButtonAsksForAConfirmationOfItsOwn()
    {
        var proposal = FakeProposalsApiClient.Proposal(changed: true);
        _api.Proposals.Add(proposal);
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-proposal-changed]").TextContent, Does.Contain("změnilo"));
            Assert.That(cut.Find("[data-proposal-apply]").TextContent.Trim(), Is.EqualTo("Použít přesto"));
        });

        cut.Find("[data-proposal-apply]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.Applied, Is.EqualTo(new[] { (proposal.Id, true) })));
    }

    [Test]
    public void AnApplyThatFails_SaysWhy_AndShowsThePresentStateOfTheProposal()
    {
        var proposal = FakeProposalsApiClient.Proposal();
        _api.Proposals.Add(proposal);
        _api.ApplyException = ApiErrorResponses.ServiceError(409, "Od návrhu se to změnilo.");
        var cut = Render();
        // Meanwhile the target changed: the proposal the server holds now says so.
        proposal.ChangedSinceProposal = true;

        cut.Find("[data-proposal-apply]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-proposal-error]").TextContent, Does.Contain("Od návrhu se to změnilo.")));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-proposal-apply]").TextContent.Trim(), Is.EqualTo("Použít přesto")));
        Assert.That(_api.Applied, Is.Empty);
    }

    [Test]
    public void AProposalDecidedElsewhere_DisappearsWhenAnApplyFails()
    {
        var proposal = FakeProposalsApiClient.Proposal();
        _api.Proposals.Add(proposal);
        _api.ApplyException = ApiErrorResponses.ServiceError(409, "Návrh už je rozhodnutý.");
        var cut = Render();
        proposal.Status = Tabormat.Shared.Enums.McpProposalStatus.Discarded;

        cut.Find("[data-proposal-apply]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-proposal]"), Is.Empty));
    }

    [Test]
    public void Discard_ThrowsAwayThisProposal_AndReports()
    {
        var first = FakeProposalsApiClient.Proposal();
        var second = FakeProposalsApiClient.Proposal(title: "Podpis e-mailů");
        _api.Proposals.AddRange([first, second]);
        var cut = Render();

        cut.FindAll("[data-proposal-discard]")[0].Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-proposal]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Discarded, Is.EqualTo(new[] { first.Id }));
            Assert.That(_api.Applied, Is.Empty, "discarding changes nothing");
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Návrh je zahozený."));
        });
    }

    [Test]
    public void TheListIsFilteredByKindAndTarget()
    {
        var target = Guid.NewGuid();
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(targetId: target));
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(targetId: Guid.NewGuid()));
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(kind: "camp_update", title: "Akce", targetId: target));

        var cut = Render(kind: "camp_parent_info", targetId: target);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-proposal]"), Has.Count.EqualTo(1));
            Assert.That(_api.Lists.Single(), Is.EqualTo(("camp_parent_info", (Guid?)target)));
        });
    }

    [Test]
    public void OnThePageOfASetting_TheStripDisappearsWhenNothingWaits()
    {
        var cut = Render(compact: true);

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    [Test]
    public void OnThePageOfTheAssistant_AnEmptyListIsHiddenForAUserWhoConnectedNothing_AndShownOtherwise()
    {
        Assert.That(Render(hideWhenEmpty: true).Markup.Trim(), Is.Empty);

        var cut = Render();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-proposals]").GetAttribute("data-proposals-count"), Is.EqualTo("0"));
            Assert.That(cut.Find("[data-proposals-empty]").TextContent, Does.Contain("Žádný návrh nečeká"));
        });
    }

    [Test]
    public void AListThatFailsToLoad_SaysSo_AndRetryLoadsIt()
    {
        _api.ListException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = Render();
        cut.WaitForElement("[data-proposals='error']");

        _api.ListException = null;
        _api.Proposals.Add(FakeProposalsApiClient.Proposal());
        cut.Find("[data-retry-button]").Click();

        cut.WaitForElement("[data-proposal]");
    }

    [Test]
    public void ThePageOfTheSetting_IsLinked_OnlyWhereTheStripIsNotAlreadyOnIt()
    {
        _api.Proposals.Add(FakeProposalsApiClient.Proposal());

        Assert.Multiple(() =>
        {
            Assert.That(Render().FindAll("[data-proposal-open]"), Has.Count.EqualTo(1));
            Assert.That(Render(compact: true).FindAll("[data-proposal-open]"), Is.Empty);
        });
    }
}
