using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>
/// The tab "Informace pro rodiče" of an event (D-123): it loads the text, the editor shows a sample while the text is empty, "Uložit" saves the text (and is off while nothing
/// changed or the text is too long), the page can ask whether there is something unsaved, and a proposal of an AI assistant sits above the editor and, once used, puts the text it
/// set into the editor.
/// </summary>
[TestFixture]
public class CampParentInfoTabTests
{
    private static readonly Guid CampId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeProposalsApiClient _api = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.SetupModule("./js/rich-text.js").Mode = JSRuntimeMode.Loose;
        _api = new FakeProposalsApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IFileDownloadService>(new FakeFileDownloadService());
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<CampParentInfoTab> Render()
    {
        var cut = _ctx.Render<CampParentInfoTab>(p => p.Add(x => x.CampId, CampId));
        cut.WaitForElement("[data-parent-info]");
        return cut;
    }

    private static Task Type(IRenderedComponent<CampParentInfoTab> cut, string html) =>
        cut.InvokeAsync(() => cut.FindComponent<TmRichTextEditor>().Instance.OnEditorInput(html));

    [Test]
    public void TheTab_ShowsTheSavedTextInTheEditor_WithAHeadingAndAHintWhoReadsIt()
    {
        _api.ParentInfo = new CampParentInfoResponse { CampId = CampId, CampName = "Letní tábor", CanEdit = true, Html = "<p>Sraz v 8:00.</p>" };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-parent-info] h2").TextContent, Is.EqualTo("Informace pro rodiče"));
            Assert.That(cut.Find("[data-parent-info]").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("[data-parent-info] h2").Id));
            Assert.That(cut.Find("[data-parent-info]").TextContent, Does.Contain("Pokyny pořadatelů").And.Contain("{{campParentInfo}}"));
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Sraz v 8:00.</p>"));
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("aria-label"), Is.EqualTo("Informace pro rodiče"));
        });
    }

    [Test]
    public async Task Attachments_CanBeAddedAndRemovedWithoutOverwritingOrPublishingTheTextDraft()
    {
        var cut = Render();
        await Type(cut, "<p>Koncept pokynů</p>");
        BrowserFiles.Select(cut, "[data-parent-info-attachments]", new FakeBrowserFile("pokyny.pdf", "application/pdf", 200));
        Assert.That(_api.ParentInfo.Attachments, Is.Empty);
        cut.Find("[data-parent-info-add]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-parent-info-files]").TextContent, Does.Contain("pokyny.pdf")));
        var attachmentId = _api.ParentInfo.Attachments.Single().Id;
        cut.Find("[data-parent-info-remove]").Click();
        cut.Find("[role=dialog] [data-cancel]").Click();
        Assert.That(_api.DeletedAttachments, Is.Empty);
        cut.Find("[data-parent-info-remove]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-parent-info-files]"), Is.Empty));
        Assert.That(_api.DeletedAttachments.Single(), Is.EqualTo((CampId, attachmentId)));
        Assert.That(_api.Saves, Is.Empty);
        Assert.That(cut.Instance.HasUnsavedChanges, Is.True);
        Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Koncept pokynů</p>"));
    }

    [Test]
    public void ARefusedFileClearsThePreviousSelection()
    {
        var cut = Render();
        BrowserFiles.Select(cut, "[data-parent-info-attachments]", new FakeBrowserFile("pokyny.pdf", "application/pdf", 100));
        Assert.That(cut.FindAll("[data-parent-info-add]"), Has.Count.EqualTo(1));
        BrowserFiles.Select(cut, "[data-parent-info-attachments]", new FakeBrowserFile("pokyny.txt", "text/plain", 100));
        Assert.That(cut.FindAll("[data-parent-info-add]"), Is.Empty);
        Assert.That(cut.Find("[data-upload-error]").TextContent, Does.Contain("nepodporovaný typ"));
    }

    [Test]
    public void ReadOnlyAccess_OffersDownloadButNoUploadDeletionOrSave()
    {
        _api.ParentInfo.CanEdit = false;
        _api.ParentInfo.Attachments.Add(new CampParentInfoAttachmentResponse { Id = Guid.NewGuid(), FileName = "sraz.pdf" });
        var cut = Render();
        Assert.That(cut.FindAll("[data-parent-info-download]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("input[type=file], [data-parent-info-remove], [data-parent-info-save]"), Is.Empty);
    }

    [Test]
    public void AnEmptyText_ShowsTheSampleAsAPlaceholder_ThatIsNeverTheValue()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("data-placeholder"), Is.EqualTo(CampParentInfo.Placeholder));
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.Null.Or.Empty, "the sample is not in the text");
        });
    }

    [Test]
    public async Task OnceSomethingIsTyped_ThePlaceholderGoes()
    {
        var cut = Render();

        await Type(cut, "<p>Pláštěnka</p>");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-surface]").HasAttribute("data-placeholder"), Is.False));
    }

    [Test]
    public async Task Save_IsOffUntilTheTextChanges_ThenSavesIt_AndSaysSo()
    {
        var cut = Render();
        Assert.That(cut.Find("[data-parent-info-save]").HasAttribute("disabled"), Is.True, "nothing to save yet");

        await Type(cut, "<p>Sraz v 8:00.</p>");
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-parent-info-unsaved]").TextContent, Is.EqualTo("Změny zatím nejsou uložené.")));
        cut.Find("[data-parent-info-save]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.Saves.Select(s => s.Html), Is.EqualTo(new[] { "<p>Sraz v 8:00.</p>" })));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-parent-info-unsaved]").TextContent, Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Informace pro rodiče jsou uložené."));
            Assert.That(cut.Find("[data-parent-info-save]").HasAttribute("disabled"), Is.True, "saved, so nothing is left to save");
        });
    }

    [Test]
    public async Task HasUnsavedChanges_FollowsTheDraft()
    {
        var cut = Render();
        Assert.That(cut.Instance.HasUnsavedChanges, Is.False);

        await Type(cut, "<p>Nový text.</p>");
        Assert.That(cut.Instance.HasUnsavedChanges, Is.True);

        cut.Find("[data-parent-info-save]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Instance.HasUnsavedChanges, Is.False));
    }

    [Test]
    public async Task ATextOverTheLimit_IsNotSaved_AndTheEditorSaysWhy()
    {
        var cut = Render();

        await Type(cut, "<p>" + new string('a', CampParentInfo.MaxLength) + "</p>");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-error]").TextContent, Does.Contain("nejvýš 50 000 znaků")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-parent-info-save]").HasAttribute("disabled"), Is.True);
            Assert.That(_api.Saves, Is.Empty);
        });
    }

    [Test]
    public async Task ASaveThatFails_SaysSoNextToTheButton_AndKeepsTheDraft()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(400, "Text je příliš dlouhý.");
        var cut = Render();
        await Type(cut, "<p>Nový text.</p>");

        cut.Find("[data-parent-info-save]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-parent-info-error]").TextContent, Does.Contain("Text je příliš dlouhý.")));
        Assert.That(cut.Instance.HasUnsavedChanges, Is.True);
    }

    [Test]
    public void ALoadThatFails_SaysSoInTheCard_AndRetryLoadsIt()
    {
        _api.GetException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = _ctx.Render<CampParentInfoTab>(p => p.Add(x => x.CampId, CampId));
        cut.WaitForElement("[data-parent-info='error']");
        Assert.That(cut.FindAll("[data-rte-surface]"), Is.Empty);

        _api.GetException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForElement("[data-rte-surface]");
        Assert.That(cut.FindAll("[data-parent-info='error']"), Is.Empty);
    }

    [Test]
    public void AProposalOfTheKind_SitsAboveTheEditor_ForThisEventOnly()
    {
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(targetId: CampId));
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(targetId: Guid.NewGuid(), targetName: "Jiná akce"));

        var cut = _ctx.Render<CampParentInfoTab>(p => p.Add(x => x.CampId, CampId));
        cut.WaitForElement("[data-proposal]");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-proposal]"), Has.Count.EqualTo(1));
            Assert.That(_api.Lists.Last(), Is.EqualTo(("camp_parent_info", (Guid?)CampId)));
        });
    }

    [Test]
    public void UsingAProposal_PutsTheTextItSetIntoTheEditor()
    {
        _api.Proposals.Add(FakeProposalsApiClient.Proposal(targetId: CampId, after: "<p>Text od AI.</p>"));
        _api.OnApply = _ => _api.ParentInfo = new CampParentInfoResponse { CampId = CampId, CampName = "Letní tábor", CanEdit = true, Html = "<p>Text od AI.</p>" };
        var cut = _ctx.Render<CampParentInfoTab>(p => p.Add(x => x.CampId, CampId));
        cut.WaitForElement("[data-proposal]");

        cut.Find("[data-proposal-apply]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Text od AI.</p>")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Applied, Has.Count.EqualTo(1));
            Assert.That(cut.Instance.HasUnsavedChanges, Is.False, "the used proposal is the saved text");
            Assert.That(cut.FindAll("[data-proposal]"), Is.Empty);
        });
    }
}
