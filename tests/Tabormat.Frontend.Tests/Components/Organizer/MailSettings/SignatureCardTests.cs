using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Components.Organizer.MailSettings;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.MailSettings;

/// <summary>
/// The card of the e-mail signature on the mail settings (D-107, D-110): it loads the signature, the editor and the switch of the
/// event block make a draft, the preview follows the draft (the newest answer wins), "Uložit" saves it, "Obnovit výchozí" asks
/// before it replaces an edit, and the logo is an address of the API that the button puts into the editor.
/// </summary>
[TestFixture]
public class SignatureCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private BunitJSModuleInterop _module = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _module = _ctx.JSInterop.SetupModule("./js/rich-text.js");
        _module.Mode = JSRuntimeMode.Loose;
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<SignatureCard> Render(int previewDelayMs = 0)
    {
        var cut = _ctx.Render<SignatureCard>(p => p
            .Add(x => x.OrganizerId, OrganizerId)
            .Add(x => x.PreviewDelayMs, previewDelayMs));
        // The first preview is asked for once the signature is loaded; the tests below start from a card that shows it.
        cut.WaitForElement("[data-signature-preview]");
        return cut;
    }

    private static IElement Switch(IRenderedComponent<SignatureCard> cut) => cut.Find("[data-mail-signature-card] input[role='switch']");

    private static IElement SaveButton(IRenderedComponent<SignatureCard> cut) => cut.Find("[data-signature-save]");

    private static string Preview(IRenderedComponent<SignatureCard> cut) => cut.Find("[data-signature-preview]").GetAttribute("srcdoc")!;

    private Task Type(IRenderedComponent<SignatureCard> cut, string html) =>
        cut.InvokeAsync(() => cut.FindComponent<TmRichTextEditor>().Instance.OnEditorInput(html));

    private IReadOnlyList<object?> LastArguments(string identifier) => _module.Invocations[identifier].Last().Arguments;

    private static string SavedByTheOrganizer => "<p>Orlíci z. s.</p>";

    [Test]
    public void TheCard_ShowsTheSavedSignatureAndTheSwitch()
    {
        _apiClient.Signature = new EmailSignatureResponse { Html = SavedByTheOrganizer, IsDefault = false, IncludeEventBlock = false };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Podpis e-mailů"));
            Assert.That(cut.Find("section").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("h2").Id));
            Assert.That(cut.Find("[data-toggle-label]").TextContent, Is.EqualTo("Přidat blok akce"));
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"));
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("aria-label"), Is.EqualTo("Podpis e-mailů"));
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo(SavedByTheOrganizer));
            Assert.That(cut.FindAll("[data-signature-skeleton]"), Is.Empty);
        });
        cut.WaitForAssertion(() => Assert.That(LastArguments("setHtml")[1], Is.EqualTo(SavedByTheOrganizer)));
    }

    [Test]
    public void TheEventBlock_IsOnWhenTheServerSaysSo()
    {
        var cut = Render();

        Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("true"));
    }

    [Test]
    public void WhileLoading_ASkeletonStandsInTheCard()
    {
        var gate = new TaskCompletionSource<EmailSignatureResponse>();
        _apiClient.GetGate = gate;

        var cut = _ctx.Render<SignatureCard>(p => p.Add(x => x.OrganizerId, OrganizerId).Add(x => x.PreviewDelayMs, 0));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-signature-skeleton]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-mail-signature-card]"), Is.Empty);
        });

        gate.SetResult(_apiClient.Signature);
        cut.WaitForElement("[data-mail-signature-card]");
        Assert.That(cut.FindAll("[data-signature-skeleton]"), Is.Empty);
    }

    [Test]
    public void ALoadThatFails_SaysSoInTheCard_AndRetryLoadsIt()
    {
        _apiClient.GetException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = _ctx.Render<SignatureCard>(p => p.Add(x => x.OrganizerId, OrganizerId).Add(x => x.PreviewDelayMs, 0));
        cut.WaitForElement("[data-mail-signature-card='error']");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Podpis e-mailů"));
            Assert.That(cut.FindAll("[data-rte-surface]"), Is.Empty);
        });

        _apiClient.GetException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForElement("[data-rte-surface]");
        Assert.That(cut.FindAll("[data-mail-signature-card='error']"), Is.Empty);
    }

    // --- the preview ---

    [Test]
    public void ThePreview_IsTheServersRenderingInASandboxedFrame()
    {
        var cut = Render();

        var frame = cut.Find("iframe[data-signature-preview]");
        var document = frame.GetAttribute("srcdoc")!;
        Assert.Multiple(() =>
        {
            Assert.That(frame.GetAttribute("sandbox"), Is.EqualTo(string.Empty), "no scripts, no popups, no same origin");
            Assert.That(frame.GetAttribute("tabindex"), Is.EqualTo("-1"));
            Assert.That(frame.GetAttribute("title"), Is.EqualTo("Náhled podpisu"));
            Assert.That(document, Does.Contain("<base target=\"_blank\">"));
            Assert.That(document, Does.Contain("Dobrý den"));
            Assert.That(document, Does.Contain("<div data-rendered>"));
            Assert.That(document, Does.EndWith("</body></html>"));
        });
        Assert.That(_apiClient.Previews.Single().IncludeEventBlock, Is.True);
    }

    [Test]
    public async Task ThePreview_FollowsTheDraft()
    {
        var cut = Render();

        await Type(cut, "<b>Nový podpis</b>");

        cut.WaitForAssertion(() => Assert.That(Preview(cut), Does.Contain("<b>Nový podpis</b>")));
        Assert.That(_apiClient.Previews.Last().Html, Is.EqualTo("<b>Nový podpis</b>"));
        Assert.That(_apiClient.Saves, Is.Empty, "a draft is not saved");
    }

    [Test]
    public void ThePreview_FollowsTheSwitch()
    {
        var cut = Render();

        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(_apiClient.Previews.Last().IncludeEventBlock, Is.False));
        cut.WaitForAssertion(() => Assert.That(Preview(cut), Does.Not.Contain("[blok akce]")));
    }

    [Test]
    public async Task OnlyTheAnswerOfTheNewestDraft_IsShown()
    {
        var cut = Render();
        var first = new TaskCompletionSource<EmailSignatureHtmlResponse>();
        var second = new TaskCompletionSource<EmailSignatureHtmlResponse>();
        var answers = new Queue<TaskCompletionSource<EmailSignatureHtmlResponse>>(new[] { first, second });
        _apiClient.PreviewHandler = _ => answers.Dequeue().Task;
        var asked = _apiClient.Previews.Count;

        await Type(cut, "<p>A</p>");
        await Type(cut, "<p>AB</p>");
        second.SetResult(new EmailSignatureHtmlResponse { Html = "<p>novější</p>" });
        cut.WaitForAssertion(() => Assert.That(Preview(cut), Does.Contain("<p>novější</p>")));
        first.SetResult(new EmailSignatureHtmlResponse { Html = "<p>starší</p>" });
        await Drained(cut);

        Assert.Multiple(() =>
        {
            Assert.That(Preview(cut), Does.Contain("<p>novější</p>").And.Not.Contain("<p>starší</p>"));
            Assert.That(_apiClient.PreviewTokens.Skip(asked).First().IsCancellationRequested, Is.True, "the newer draft cancelled the older request");
            Assert.That(_apiClient.PreviewTokens.Last().IsCancellationRequested, Is.False);
        });
    }

    // What the older request does after the newer one was asked for is no business of the card, whether it answers late or fails late.
    [Test]
    public async Task AnOlderPreviewThatFailsAfterTheNewerOne_ShowsNoError()
    {
        var cut = Render();
        var first = new TaskCompletionSource<EmailSignatureHtmlResponse>();
        var answers = new Queue<Task<EmailSignatureHtmlResponse>>(new[]
        {
            first.Task,
            Task.FromResult(new EmailSignatureHtmlResponse { Html = "<p>novější</p>" })
        });
        _apiClient.PreviewHandler = _ => answers.Dequeue();

        await Type(cut, "<p>A</p>");
        await Type(cut, "<p>AB</p>");
        cut.WaitForAssertion(() => Assert.That(Preview(cut), Does.Contain("<p>novější</p>")));
        first.SetException(ApiErrorResponses.ServiceError(500, "Starý náhled selhal."));
        await Drained(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-signature-preview-error]"), Is.Empty);
            Assert.That(Preview(cut), Does.Contain("<p>novější</p>"));
        });
    }

    // The answer (or failure) of an older request has been handled once everything queued on the renderer before this call has run: the
    // continuation of the request is posted there as soon as the request completes.
    private static Task Drained(IRenderedComponent<SignatureCard> cut) => cut.InvokeAsync(() => { });

    // The card waits a moment for the draft to rest, and a change in that moment replaces the one waiting: two quick changes make one request.
    [Test]
    public async Task TwoQuickChanges_AskForOnePreview()
    {
        var cut = Render(previewDelayMs: 1000);
        var asked = _apiClient.Previews.Count;

        await Type(cut, "<p>A</p>");
        await Type(cut, "<p>AB</p>");

        Assert.That(SpinWait.SpinUntil(() => _apiClient.Previews.Count > asked, TimeSpan.FromSeconds(10)), Is.True, "the draft that rested is previewed");
        // A request of the draft that was replaced would land right behind this one: give it the time to.
        await Task.Delay(300);
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Previews, Has.Count.EqualTo(asked + 1), "one request for two changes");
            Assert.That(_apiClient.Previews.Last().Html, Is.EqualTo("<p>AB</p>"), "the draft that rested");
            Assert.That(_apiClient.Previews.Select(p => p.Html), Does.Not.Contain("<p>A</p>"));
        });
    }

    [Test]
    public async Task TheSwitch_AsksForThePreviewAtOnce_WithTheTextTypedSoFar()
    {
        var cut = Render(previewDelayMs: 10_000);
        var asked = _apiClient.Previews.Count;

        await Type(cut, "<p>A</p>");
        Assert.That(_apiClient.Previews, Has.Count.EqualTo(asked), "the text waits for its pause");
        Switch(cut).Change(false);

        // The switch is a decision, not typing: it does not wait, and the request replaces the one that waits.
        cut.WaitForAssertion(() => Assert.That(_apiClient.Previews, Has.Count.EqualTo(asked + 1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Previews.Last().IncludeEventBlock, Is.False);
            Assert.That(_apiClient.Previews.Last().Html, Is.EqualTo("<p>A</p>"));
        });
    }

    [Test]
    public async Task APreviewThatFails_SaysSoUnderTheHeading_AndKeepsTheLastOne()
    {
        var cut = Render();
        _apiClient.PreviewHandler = _ => Task.FromException<EmailSignatureHtmlResponse>(ApiErrorResponses.ServiceError(500, "Náhled selhal."));

        await Type(cut, "<p>x</p>");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-signature-preview-error]").TextContent, Is.EqualTo("Náhled selhal.")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-signature-preview-error]").GetAttribute("role"), Is.EqualTo("alert"));
            Assert.That(Preview(cut), Does.Contain("<div data-rendered>"));
        });
    }

    // --- the save ---

    [Test]
    public async Task Save_SendsTheDraftWithTheSwitch_AndSaysSo()
    {
        var cut = Render();
        await Type(cut, "<p>Nový</p>");
        Switch(cut).Change(false);

        SaveButton(cut).Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Saves, Has.Count.EqualTo(1)));
        var request = _apiClient.Saves.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Html, Is.EqualTo("<p>Nový</p>"));
            Assert.That(request.IncludeEventBlock, Is.False);
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Podpis e-mailů je uložený." }));
            Assert.That(cut.FindAll("[data-signature-error]"), Is.Empty);
        });
    }

    [Test]
    public async Task AfterTheSave_TheEditorShowsWhatTheServerKept()
    {
        var cut = Render();
        await Type(cut, "<p onclick=\"x()\">Nový</p>");
        _apiClient.SaveResult = new EmailSignatureResponse { Html = "<p>Nový</p>", IncludeEventBlock = true };

        SaveButton(cut).Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Nový</p>")));
        cut.WaitForAssertion(() => Assert.That(LastArguments("setHtml")[1], Is.EqualTo("<p>Nový</p>")));
    }

    [Test]
    public async Task WhileSaving_TheButtonSaysSo_AndTheEditorIsLocked()
    {
        var cut = Render();
        await Type(cut, "<p>Nový</p>");
        var gate = new TaskCompletionSource<EmailSignatureResponse>();
        _apiClient.SaveGate = gate;

        SaveButton(cut).Click();

        Assert.Multiple(() =>
        {
            Assert.That(SaveButton(cut).TextContent.Trim(), Is.EqualTo("Ukládání..."));
            Assert.That(SaveButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("contenteditable"), Is.EqualTo("false"));
            Assert.That(cut.Find("[data-signature-restore]").HasAttribute("disabled"), Is.True);
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.True, "what is saved is what was sent: the switch cannot change meanwhile");
        });

        gate.SetResult(new EmailSignatureResponse { Html = "<p>Nový</p>", IncludeEventBlock = true });
        cut.WaitForAssertion(() => Assert.That(SaveButton(cut).TextContent.Trim(), Is.EqualTo("Uložit")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("contenteditable"), Is.EqualTo("true"));
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public async Task ARefusedSave_IsShownInTheCard_NotInAToast()
    {
        var cut = Render();
        await Type(cut, "<p>Nový</p>");
        _apiClient.SaveException = ApiErrorResponses.ServiceError(400, "Podpis je po vyčištění HTML příliš dlouhý, nejvýš 20 000 znaků. Zkraťte ho.");

        SaveButton(cut).Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-signature-error]").TextContent, Does.StartWith("Podpis je po vyčištění HTML příliš dlouhý")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-signature-error]").GetAttribute("role"), Is.EqualTo("alert"));
            Assert.That(_notifications.History, Is.Empty);
            Assert.That(SaveButton(cut).HasAttribute("disabled"), Is.False, "the organizer can try again");
        });
    }

    [TestCase(400, "Podpis je po vyčištění HTML příliš dlouhý, nejvýš 20 000 znaků. Zkraťte ho.")]
    [TestCase(409, "Podpis se právě změnil. Zkuste ho uložit znovu.")]
    public async Task ARefusedSave_KeepsTheDraftInTheEditor_AndSaysWhy(int statusCode, string message)
    {
        var cut = Render();
        await Type(cut, "<p>Můj koncept</p>");
        Switch(cut).Change(false);
        _apiClient.SaveException = ApiErrorResponses.ServiceError(statusCode, message);
        var surfaceSets = _module.Invocations["setHtml"].Count;

        SaveButton(cut).Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-signature-error]").TextContent, Is.EqualTo(message)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Můj koncept</p>"), "the draft stays in the editor");
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"), "and so does the switch");
            Assert.That(_module.Invocations["setHtml"], Has.Count.EqualTo(surfaceSets), "the surface was not given another text");
        });
    }

    [Test]
    public async Task EditingAfterARefusedSave_ClearsTheError()
    {
        var cut = Render();
        await Type(cut, "<p>Nový</p>");
        _apiClient.SaveException = ApiErrorResponses.ServiceError(409, "Podpis se právě změnil. Zkuste ho uložit znovu.");
        SaveButton(cut).Click();
        cut.WaitForElement("[data-signature-error]");

        await Type(cut, "<p>Nový 2</p>");

        Assert.That(cut.FindAll("[data-signature-error]"), Is.Empty);
    }

    [Test]
    public async Task ATextOverTheLimit_IsMarked_NotPreviewed_AndCannotBeSaved()
    {
        var cut = Render();
        var previewsBefore = _apiClient.Previews.Count;

        await Type(cut, new string('a', EmailSignatureLimits.MaxLength + 1));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-rte-error]").TextContent, Is.EqualTo("Podpis je příliš dlouhý, nejvýš 20 000 znaků."));
            Assert.That(cut.Find("[data-char-counter]").TextContent, Is.EqualTo($"{EmailSignatureLimits.MaxLength + 1}/{EmailSignatureLimits.MaxLength}"));
            Assert.That(SaveButton(cut).HasAttribute("disabled"), Is.True);
            Assert.That(_apiClient.Previews, Has.Count.EqualTo(previewsBefore), "the server would refuse it");
            // The last preview showed a text that is no longer in the editor (UX review P).
            Assert.That(cut.FindAll("[data-signature-preview]"), Is.Empty);
            Assert.That(cut.Find("[data-signature-preview-paused]").TextContent.Trim(), Is.EqualTo("Náhled se ukáže, až podpis zkrátíte."));
        });
        SaveButton(cut).Click();
        Assert.That(_apiClient.Saves, Is.Empty);

        await Type(cut, "<p>Kratší</p>");

        cut.WaitForAssertion(() => Assert.That(Preview(cut), Does.Contain("<p>Kratší</p>")));
        Assert.That(cut.FindAll("[data-signature-preview-paused]"), Is.Empty);
    }

    // --- unsaved changes (UX review P: the switch of the notices on the same page saves at once, this one only with "Uložit") ---

    private static string Unsaved(IRenderedComponent<SignatureCard> cut) => cut.Find("[data-signature-unsaved]").TextContent.Trim();

    [Test]
    public async Task AnEditedText_IsSaidToBeUnsaved_NextToTheButton_UntilItIsSaved()
    {
        var cut = Render();
        Assert.Multiple(() =>
        {
            Assert.That(Unsaved(cut), Is.Empty);
            Assert.That(cut.Find("[data-signature-unsaved]").GetAttribute("role"), Is.EqualTo("status"));
        });

        await Type(cut, "<p>Nový</p>");
        Assert.That(Unsaved(cut), Is.EqualTo("Změny zatím nejsou uložené."));

        SaveButton(cut).Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Saves, Has.Count.EqualTo(1)));
        cut.WaitForAssertion(() => Assert.That(Unsaved(cut), Is.Empty));
    }

    [Test]
    public void TheSwitchAlone_IsAnUnsavedChange_UntilItIsBackWhereItWasSaved()
    {
        var cut = Render();

        Switch(cut).Change(false);
        Assert.That(Unsaved(cut), Is.EqualTo("Změny zatím nejsou uložené."));

        Switch(cut).Change(true);
        Assert.That(Unsaved(cut), Is.Empty);
    }

    [Test]
    public async Task ARefusedSave_StaysUnsaved()
    {
        var cut = Render();
        await Type(cut, "<p>Nový</p>");
        _apiClient.SaveException = ApiErrorResponses.ServiceError(409, "Podpis se právě změnil. Zkuste ho uložit znovu.");

        SaveButton(cut).Click();

        cut.WaitForElement("[data-signature-error]");
        Assert.That(Unsaved(cut), Is.EqualTo("Změny zatím nejsou uložené."));
    }

    // --- the default ---

    [Test]
    public void TheDefaultThatIsAlreadyShown_IsReloadedWithoutAsking()
    {
        _apiClient.Signature = new EmailSignatureResponse { Html = "<p>Výchozí starý</p>", IsDefault = true, IncludeEventBlock = true };
        _apiClient.Default = new EmailSignatureHtmlResponse { Html = "<p>Výchozí nový</p>" };
        var cut = Render();

        cut.Find("[data-signature-restore]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Výchozí nový</p>")));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(_apiClient.Saves, Is.Empty, "restoring is a draft until it is saved");
    }

    [Test]
    public async Task AnEditedText_IsReplacedOnlyAfterTheOrganizerConfirms()
    {
        _apiClient.Default = new EmailSignatureHtmlResponse { Html = "<p>Výchozí</p>" };
        var cut = Render();
        await Type(cut, "<p>Moje úpravy</p>");

        cut.Find("[data-signature-restore]").Click();

        var dialog = cut.Find("[role='dialog']");
        Assert.Multiple(() =>
        {
            Assert.That(dialog.TextContent, Does.Contain("Obnovit výchozí podpis?"));
            Assert.That(dialog.TextContent, Does.Contain("Změna se uloží až tlačítkem Uložit"));
            Assert.That(_apiClient.DefaultCalls, Is.Zero);
        });

        cut.Find("[role='dialog'] [data-cancel]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Moje úpravy</p>"));
            Assert.That(_apiClient.DefaultCalls, Is.Zero);
        });

        cut.Find("[data-signature-restore]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Výchozí</p>")));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    [Test]
    public void ASavedOwnText_AsksBeforeItIsReplaced_EvenWithoutEdits()
    {
        _apiClient.Signature = new EmailSignatureResponse { Html = SavedByTheOrganizer, IsDefault = false, IncludeEventBlock = true };
        var cut = Render();

        cut.Find("[data-signature-restore]").Click();

        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheDefaultThatCannotBeLoaded_IsShownInTheCard()
    {
        _apiClient.Signature = new EmailSignatureResponse { Html = "<p>x</p>", IsDefault = true, IncludeEventBlock = true };
        _apiClient.DefaultException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = Render();

        cut.Find("[data-signature-restore]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-signature-error]").TextContent, Is.EqualTo("Server selhal.")));
        Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>x</p>"));
    }

    [Test]
    public void WhileTheDefaultLoads_TheButtonIsOff_AndThePreviewShowsTheDefaultAfterwards()
    {
        _apiClient.Signature = new EmailSignatureResponse { Html = "<p>Starý výchozí</p>", IsDefault = true, IncludeEventBlock = true };
        var gate = new TaskCompletionSource<EmailSignatureHtmlResponse>();
        _apiClient.DefaultGate = gate;
        var cut = Render();
        var asked = _apiClient.Previews.Count;

        cut.Find("[data-signature-restore]").Click();

        Assert.That(cut.Find("[data-signature-restore]").HasAttribute("disabled"), Is.True, "a second click would ask again");
        Assert.That(_apiClient.Previews, Has.Count.EqualTo(asked), "nothing to preview before the default is here");

        gate.SetResult(new EmailSignatureHtmlResponse { Html = "<p>Nový výchozí</p>" });

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-signature-restore]").HasAttribute("disabled"), Is.False));
        cut.WaitForAssertion(() => Assert.That(Preview(cut), Does.Contain("<p>Nový výchozí</p>")));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Previews.Last().Html, Is.EqualTo("<p>Nový výchozí</p>"));
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Nový výchozí</p>"));
            Assert.That(Unsaved(cut), Is.EqualTo("Změny zatím nejsou uložené."));
        });
    }

    // The button is off while the default loads, and the focus fell off it to the page (UX review P): it goes back to the button.
    private int FocusCalls(string refId) => _ctx.JSInterop.Invocations
        .Count(i => i.Identifier == "Blazor._internal.domWrapper.focus" && i.Arguments[0] is ElementReference r && r.Id == refId);

    private static string RestoreRefId(IRenderedComponent<SignatureCard> cut) =>
        cut.Find("[data-signature-restore]").GetAttribute("blazor:elementReference")!;

    [Test]
    public void AfterRestoringWithoutAsking_TheFocusIsBackOnTheButton()
    {
        var cut = Render();
        var refId = RestoreRefId(cut);
        Assert.That(refId, Is.Not.Null.And.Not.Empty);

        cut.Find("[data-signature-restore]").Click();

        cut.WaitForAssertion(() => Assert.That(FocusCalls(refId), Is.EqualTo(1)));
    }

    [Test]
    public async Task AfterRestoringFromTheDialog_TheFocusIsBackOnTheButton()
    {
        var cut = Render();
        var refId = RestoreRefId(cut);
        await Type(cut, "<p>Moje úpravy</p>");
        cut.Find("[data-signature-restore]").Click();

        cut.Find("[role='dialog'] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>Výchozí</p>")));
        cut.WaitForAssertion(() => Assert.That(FocusCalls(refId), Is.EqualTo(1)));
    }

    [Test]
    public void ARestoreThatFails_GivesTheFocusBackToTheButtonToo()
    {
        _apiClient.Signature = new EmailSignatureResponse { Html = "<p>x</p>", IsDefault = true, IncludeEventBlock = true };
        _apiClient.DefaultException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = Render();
        var refId = RestoreRefId(cut);

        cut.Find("[data-signature-restore]").Click();

        cut.WaitForElement("[data-signature-error]");
        cut.WaitForAssertion(() => Assert.That(FocusCalls(refId), Is.EqualTo(1)));
    }

    // A save that is refused leaves the button on again and the focus where it was (on the button, which was off while it saved).
    [Test]
    public async Task AfterARefusedSave_TheFocusIsBackOnTheSaveButton()
    {
        var cut = Render();
        var refId = SaveButton(cut).GetAttribute("blazor:elementReference")!;
        await Type(cut, "<p>Nový</p>");
        _apiClient.SaveException = ApiErrorResponses.ServiceError(409, "Podpis se právě změnil. Zkuste ho uložit znovu.");

        SaveButton(cut).Click();

        cut.WaitForElement("[data-signature-error]");
        cut.WaitForAssertion(() => Assert.That(FocusCalls(refId), Is.EqualTo(1)));
    }

    [Test]
    public async Task AfterASuccessfulSave_TheFocusIsBackOnTheSaveButton()
    {
        var cut = Render();
        var refId = SaveButton(cut).GetAttribute("blazor:elementReference")!;
        await Type(cut, "<p>Nový</p>");

        SaveButton(cut).Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Saves, Has.Count.EqualTo(1)));
        cut.WaitForAssertion(() => Assert.That(FocusCalls(refId), Is.EqualTo(1)));
    }

    // --- the logo ---

    [Test]
    public void TheLogoButton_PutsTheAddressOfTheLogoIntoTheEditor()
    {
        _apiClient.Signature = new EmailSignatureResponse
        {
            Html = "<p>x</p>",
            IsDefault = true,
            IncludeEventBlock = true,
            LogoUrl = "https://api.tabormat.cz/api/organizers/1d0c/logo?v=1&w=2"
        };
        var cut = Render();
        Assert.That(cut.FindAll("[data-signature-logo-hint]"), Is.Empty);

        cut.Find("[data-signature-logo]").Click();

        cut.WaitForAssertion(() => Assert.That(_module.Invocations["insertHtml"], Has.Count.EqualTo(1)));
        Assert.That(
            LastArguments("insertHtml")[1],
            Is.EqualTo("<img src=\"https://api.tabormat.cz/api/organizers/1d0c/logo?v=1&amp;w=2\" alt=\"Logo\" style=\"max-width:200px;height:auto;\">"));
    }

    [Test]
    public void WithoutALogo_TheCardPointsToTheProfile()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-signature-logo]"), Is.Empty);
            Assert.That(cut.Find("[data-signature-logo-hint] a").GetAttribute("href"), Is.EqualTo("/organizer/profile"));
        });
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public EmailSignatureResponse Signature { get; set; } = new() { Html = "<p>Podpis z profilu</p>", IsDefault = true, IncludeEventBlock = true };
        public Exception? GetException { get; set; }
        public TaskCompletionSource<EmailSignatureResponse>? GetGate { get; set; }

        public EmailSignatureHtmlResponse Default { get; set; } = new() { Html = "<p>Výchozí</p>" };
        public Exception? DefaultException { get; set; }
        public TaskCompletionSource<EmailSignatureHtmlResponse>? DefaultGate { get; set; }
        public int DefaultCalls { get; private set; }

        public List<EmailSignatureRequest> Saves { get; } = new();
        public EmailSignatureResponse? SaveResult { get; set; }
        public Exception? SaveException { get; set; }
        public TaskCompletionSource<EmailSignatureResponse>? SaveGate { get; set; }

        public List<EmailSignatureRequest> Previews { get; } = new();
        public List<CancellationToken> PreviewTokens { get; } = new();
        public Func<EmailSignatureRequest, Task<EmailSignatureHtmlResponse>>? PreviewHandler { get; set; }

        public override Task<EmailSignatureResponse> GetOrganizerEmailSignatureAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            if (GetException is not null)
            {
                return Task.FromException<EmailSignatureResponse>(GetException);
            }

            return GetGate?.Task ?? Task.FromResult(Signature);
        }

        public override Task<EmailSignatureHtmlResponse> GetOrganizerDefaultEmailSignatureAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            DefaultCalls++;
            if (DefaultGate is not null)
            {
                return DefaultGate.Task;
            }

            return DefaultException is null ? Task.FromResult(Default) : Task.FromException<EmailSignatureHtmlResponse>(DefaultException);
        }

        public override Task<EmailSignatureResponse> UpdateOrganizerEmailSignatureAsync(Guid organizerId, EmailSignatureRequest body, CancellationToken cancellationToken = default)
        {
            Saves.Add(body);
            if (SaveException is not null)
            {
                return Task.FromException<EmailSignatureResponse>(SaveException);
            }

            return SaveGate?.Task ?? Task.FromResult(SaveResult ?? new EmailSignatureResponse
            {
                Html = body.Html,
                IsDefault = false,
                IncludeEventBlock = body.IncludeEventBlock
            });
        }

        public override Task<EmailSignatureHtmlResponse> PreviewOrganizerEmailSignatureAsync(Guid organizerId, EmailSignatureRequest body, CancellationToken cancellationToken = default)
        {
            Previews.Add(body);
            PreviewTokens.Add(cancellationToken);
            return PreviewHandler is not null
                ? PreviewHandler(body)
                : Task.FromResult(new EmailSignatureHtmlResponse
                {
                    Html = $"<div data-rendered>{body.Html}{(body.IncludeEventBlock ? "[blok akce]" : string.Empty)}</div>"
                });
        }
    }
}
