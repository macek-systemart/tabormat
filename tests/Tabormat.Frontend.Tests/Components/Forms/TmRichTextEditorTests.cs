using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

/// <summary>
/// The editor of formatted mail text (D-107): the toolbar and its accessibility, the commands it sends to the module of the
/// surface (wwwroot/js/rich-text.js, which the browser tests exercise), the value that goes up and down, the HTML tab, the
/// link field and the palette. The module is a stand-in here: what the component asks of it is the contract.
/// </summary>
[TestFixture]
public class TmRichTextEditorTests : BunitContext
{
    private const string ModulePath = "./js/rich-text.js";

    private BunitJSModuleInterop _module = null!;
    private List<string?> _changes = null!;

    [SetUp]
    public void SetUp()
    {
        _module = JSInterop.SetupModule(ModulePath);
        _module.Mode = JSRuntimeMode.Loose;
        _changes = new List<string?>();
    }

    private IRenderedComponent<TmRichTextEditor> Render(
        string? value = null, int maxLength = 0, string? error = null, bool disabled = false, bool htmlTab = true) =>
        Render<TmRichTextEditor>(p => p
            .Add(x => x.Label, "Podpis e-mailů")
            .Add(x => x.Value, value)
            .Add(x => x.MaxLength, maxLength)
            .Add(x => x.ErrorMessage, error)
            .Add(x => x.Disabled, disabled)
            .Add(x => x.ShowHtmlTab, htmlTab)
            .Add(x => x.ValueChanged, EventCallback.Factory.Create<string?>(this, html => _changes.Add(html))));

    private static IElement Tool(IRenderedComponent<TmRichTextEditor> cut, string key) => cut.Find($"[data-rte-tool='{key}']");

    private IReadOnlyList<object?> LastArguments(string identifier) => _module.Invocations[identifier].Last().Arguments;

    private Task EditorInput(IRenderedComponent<TmRichTextEditor> cut, string html) => cut.InvokeAsync(() => cut.Instance.OnEditorInput(html));

    [Test]
    public void TheSurface_IsALabelledMultilineTextbox()
    {
        var cut = Render();

        var surface = cut.Find("[data-rte-surface]");
        Assert.Multiple(() =>
        {
            Assert.That(surface.GetAttribute("contenteditable"), Is.EqualTo("true"));
            Assert.That(surface.GetAttribute("role"), Is.EqualTo("textbox"));
            Assert.That(surface.GetAttribute("aria-multiline"), Is.EqualTo("true"));
            Assert.That(surface.GetAttribute("aria-label"), Is.EqualTo("Podpis e-mailů"));
            Assert.That(surface.TextContent, Is.Empty, "the children of the surface belong to the module");
        });
    }

    // Typing waits for the module: what was typed before it put the value in was replaced by it, and the selection with it.
    [Test]
    public void TheSurface_TakesNoTyping_UntilTheModuleHasPutTheValueIn()
    {
        var init = _module.SetupVoid("init", _ => true);
        var cut = Render(value: "<p>Uložený podpis</p>");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("contenteditable"), Is.EqualTo("false"));
            Assert.That(_module.Invocations["setHtml"], Is.Empty);
        });

        cut.InvokeAsync(() => init.SetVoidResult());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-rte-surface]").GetAttribute("contenteditable"), Is.EqualTo("true")));
        Assert.That(LastArguments("setHtml")[1], Is.EqualTo("<p>Uložený podpis</p>"));
    }

    [Test]
    public void TheToolbar_HasTheNamedTools_AndOneTabStop()
    {
        var cut = Render();

        var toolbar = cut.Find("[role='toolbar']");
        var buttons = toolbar.QuerySelectorAll("button").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(toolbar.GetAttribute("aria-label"), Is.EqualTo("Formát textu"));
            Assert.That(buttons.Select(b => b.GetAttribute("aria-label")), Is.EqualTo(new[]
            {
                "Tučně", "Kurzíva", "Podtržení", "Odkaz", "Barva textu", "Dělicí čára", "Vymazat formátování"
            }));
            Assert.That(buttons.Select(b => b.GetAttribute("tabindex")), Is.EqualTo(new[] { "0", "-1", "-1", "-1", "-1", "-1", "-1" }));
            Assert.That(buttons.All(b => b.GetAttribute("type") == "button"), Is.True);
        });
    }

    [Test]
    public void TheModuleIsImportedAndStartedOnTheSurface()
    {
        var cut = Render();

        cut.WaitForAssertion(() => _module.VerifyInvoke("init"));
        Assert.That(_module.Invocations["init"].Single().Arguments, Has.Count.EqualTo(2), "the surface and the reference the module calls back");
    }

    [Test]
    public void AGivenValue_IsPutIntoTheSurface()
    {
        var cut = Render("<p>Ahoj</p>");

        cut.WaitForAssertion(() => _module.VerifyInvoke("setHtml"));
        Assert.That(LastArguments("setHtml")[1], Is.EqualTo("<p>Ahoj</p>"));
    }

    [Test]
    public void WithoutValue_NothingIsPutIntoTheSurface()
    {
        var cut = Render();

        cut.WaitForAssertion(() => _module.VerifyInvoke("init"));
        _module.VerifyNotInvoke("setHtml");
    }

    [Test]
    public async Task WhatIsTypedInTheSurface_GoesUp_AndIsNotPutBack()
    {
        var cut = Render("<p>a</p>", maxLength: 100);
        cut.WaitForAssertion(() => _module.VerifyInvoke("setHtml", 1));

        await EditorInput(cut, "<p>ab</p>");
        cut.Render(p => p.Add(x => x.Value, "<p>ab</p>"));

        Assert.Multiple(() =>
        {
            Assert.That(_changes, Is.EqualTo(new[] { "<p>ab</p>" }));
            Assert.That(_module.Invocations["setHtml"], Has.Count.EqualTo(1), "the surface already shows what it sent: only the first value was put in");
            Assert.That(cut.Find("[data-char-counter]").TextContent, Is.EqualTo("9/100"));
        });
    }

    [Test]
    public void AValueThatChangesFromOutside_IsPutIntoTheSurface()
    {
        var cut = Render("<p>a</p>");
        cut.WaitForAssertion(() => _module.VerifyInvoke("setHtml", 1));

        cut.Render(p => p.Add(x => x.Value, "<p>jiný</p>"));

        cut.WaitForAssertion(() => _module.VerifyInvoke("setHtml", 2));
        Assert.That(LastArguments("setHtml")[1], Is.EqualTo("<p>jiný</p>"));
    }

    [Test]
    public async Task BoldItalicAndUnderline_SayWhetherTheyAreOn()
    {
        var cut = Render();
        Assert.That(new[] { "bold", "italic", "underline" }.Select(k => Tool(cut, k).GetAttribute("aria-pressed")), Is.All.EqualTo("false"));

        await cut.InvokeAsync(() => cut.Instance.OnFormatChanged(true, false, true));

        Assert.Multiple(() =>
        {
            Assert.That(Tool(cut, "bold").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(Tool(cut, "italic").GetAttribute("aria-pressed"), Is.EqualTo("false"));
            Assert.That(Tool(cut, "underline").GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(Tool(cut, "link").HasAttribute("aria-pressed"), Is.False, "a command that is not a switch has no state");
        });
    }

    [TestCase("bold", "bold")]
    [TestCase("italic", "italic")]
    [TestCase("underline", "underline")]
    [TestCase("divider", "insertHorizontalRule")]
    [TestCase("clear", "clear")]
    public void ACommandButton_SendsItsCommandToTheModule(string tool, string command)
    {
        var cut = Render();

        Tool(cut, tool).Click();

        var arguments = LastArguments("exec");
        Assert.Multiple(() =>
        {
            Assert.That(arguments[1], Is.EqualTo(command));
            Assert.That(arguments[2], Is.Null);
        });
    }

    [Test]
    public void TheToolbarButtons_AreDisabledWithTheSurface()
    {
        var cut = Render(disabled: true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role='toolbar'] button").All(b => b.HasAttribute("disabled")), Is.True);
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("contenteditable"), Is.EqualTo("false"));
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("aria-readonly"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-rte-html]").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void TheArrowKeys_MoveTheTabStopAroundTheToolbar()
    {
        var cut = Render();

        Tool(cut, "bold").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.That(Tool(cut, "clear").GetAttribute("tabindex"), Is.EqualTo("0"), "wraps to the last");

        Tool(cut, "clear").KeyDown(new KeyboardEventArgs { Key = "Home" });
        Assert.That(Tool(cut, "bold").GetAttribute("tabindex"), Is.EqualTo("0"));

        Tool(cut, "bold").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.That(Tool(cut, "italic").GetAttribute("tabindex"), Is.EqualTo("0"));

        Tool(cut, "italic").KeyDown(new KeyboardEventArgs { Key = "End" });
        Assert.That(Tool(cut, "clear").GetAttribute("tabindex"), Is.EqualTo("0"));
        Assert.That(cut.FindAll("[role='toolbar'] button[tabindex='0']"), Has.Count.EqualTo(1));
    }

    [Test]
    public void AKeyWithCtrl_IsLeftToTheBrowser()
    {
        var cut = Render();

        Tool(cut, "bold").KeyDown(new KeyboardEventArgs { Key = "ArrowRight", CtrlKey = true });

        Assert.That(Tool(cut, "bold").GetAttribute("tabindex"), Is.EqualTo("0"));
    }

    // --- the link ---

    [Test]
    public void TheLinkButton_OpensTheFieldAndSaysSo()
    {
        var cut = Render();
        Assert.That(cut.FindAll("[data-rte-link-form]"), Is.Empty);
        Assert.That(Tool(cut, "link").GetAttribute("aria-expanded"), Is.EqualTo("false"));

        Tool(cut, "link").Click();

        var form = cut.Find("[data-rte-link-form]");
        Assert.Multiple(() =>
        {
            Assert.That(Tool(cut, "link").GetAttribute("aria-expanded"), Is.EqualTo("true"));
            Assert.That(Tool(cut, "link").GetAttribute("aria-controls"), Is.EqualTo(form.Id));
            Assert.That(form.QuerySelector("label")!.TextContent, Is.EqualTo("Adresa odkazu"));
            Assert.That(form.QuerySelector("label")!.GetAttribute("for"), Is.EqualTo(cut.Find("[data-rte-link-input]").Id));
        });
    }

    [Test]
    public void AnAddress_IsMadeIntoALinkOnTheSelection()
    {
        var cut = Render();
        Tool(cut, "link").Click();

        cut.Find("[data-rte-link-input]").Input("www.orlici.example");
        cut.Find("[data-rte-link-apply]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(LastArguments("link")[1], Is.EqualTo("https://www.orlici.example"));
            Assert.That(cut.FindAll("[data-rte-link-form]"), Is.Empty, "the field closes");
        });
    }

    // Enter is the submission of a form, which the browser raises after the keypress. A keydown handler that applied the link moved the focus
    // to the surface while Enter was still being typed: the keypress went to the surface and the selected text vanished (found by the review).
    [Test]
    public void TheLinkField_IsAFormWhoseSubmitButtonAppliesTheLink_AndWhoseCancelButtonDoesNot()
    {
        var cut = Render();
        Tool(cut, "link").Click();

        var form = cut.Find("[data-rte-link-form]");
        Assert.Multiple(() =>
        {
            Assert.That(form.TagName, Is.EqualTo("FORM"));
            Assert.That(cut.Find("[data-rte-link-apply]").GetAttribute("type"), Is.EqualTo("submit"));
            Assert.That(cut.Find("[data-rte-link-cancel]").GetAttribute("type"), Is.EqualTo("button"));
            Assert.That(form.QuerySelectorAll("button[type='submit']"), Has.Count.EqualTo(1), "Enter in the field submits through this one");
        });
    }

    [Test]
    public void SubmittingTheLinkForm_AppliesTheLink()
    {
        var cut = Render();
        Tool(cut, "link").Click();
        cut.Find("[data-rte-link-input]").Input("tel:+420123456789");

        cut.Find("[data-rte-link-form]").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(LastArguments("link")[1], Is.EqualTo("tel:+420123456789"));
            Assert.That(cut.FindAll("[data-rte-link-form]"), Is.Empty, "the field closes");
        });
    }

    [Test]
    public void TheEnterKey_IsNoLongerHandledByTheLinkForm()
    {
        var cut = Render();
        Tool(cut, "link").Click();
        cut.Find("[data-rte-link-input]").Input("www.orlici.example");

        cut.Find("[data-rte-link-form]").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        cut.Find("[data-rte-link-cancel]").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.Multiple(() =>
        {
            Assert.That(_module.Invocations["link"], Is.Empty, "the keydown applied the link and moved the focus before the keypress");
            Assert.That(cut.FindAll("[data-rte-link-form]"), Has.Count.EqualTo(1), "the form stays open");
        });
    }

    [Test]
    public void SubmittingTheLinkFormWithABadAddress_KeepsTheFieldOpenWithTheError()
    {
        var cut = Render();
        Tool(cut, "link").Click();
        cut.Find("[data-rte-link-input]").Input("slovo");

        cut.Find("[data-rte-link-form]").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(_module.Invocations["link"], Is.Empty);
            Assert.That(cut.Find("[data-rte-link-error]").TextContent, Does.Contain("Zadejte adresu odkazu"));
            Assert.That(cut.FindAll("[data-rte-link-form]"), Has.Count.EqualTo(1));
        });
    }

    [TestCase("")]
    [TestCase("slovo")]
    [TestCase("javascript:alert(1)")]
    [TestCase("https://orlici.example/\"onmouseover=alert(1)")]
    [TestCase("https://orlici.example/<b>x</b>")]
    public void AnAddressThatIsNoAddress_IsRefusedInTheField(string address)
    {
        var cut = Render();
        Tool(cut, "link").Click();

        cut.Find("[data-rte-link-input]").Input(address);
        cut.Find("[data-rte-link-apply]").Click();

        var input = cut.Find("[data-rte-link-input]");
        Assert.Multiple(() =>
        {
            Assert.That(_module.Invocations["link"], Is.Empty);
            Assert.That(cut.Find("[data-rte-link-error]").TextContent, Does.Contain("Zadejte adresu odkazu"));
            Assert.That(cut.Find("[data-rte-link-error]").GetAttribute("role"), Is.EqualTo("alert"));
            Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(input.GetAttribute("aria-describedby"), Is.EqualTo(cut.Find("[data-rte-link-error]").Id));
        });
    }

    [Test]
    public void TypingInTheLinkField_ClearsItsError()
    {
        var cut = Render();
        Tool(cut, "link").Click();
        cut.Find("[data-rte-link-input]").Input("slovo");
        cut.Find("[data-rte-link-apply]").Click();
        Assert.That(cut.FindAll("[data-rte-link-error]"), Has.Count.EqualTo(1));

        cut.Find("[data-rte-link-input]").Input("slovo.cz");

        Assert.That(cut.FindAll("[data-rte-link-error]"), Is.Empty);
    }

    [Test]
    public void Escape_ClosesTheLinkField_WithoutALink()
    {
        var cut = Render();
        Tool(cut, "link").Click();
        cut.Find("[data-rte-link-input]").Input("https://www.orlici.example");

        cut.Find("[data-rte-link-form]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-rte-link-form]"), Is.Empty);
            Assert.That(_module.Invocations["link"], Is.Empty);
        });
    }

    [Test]
    public void TheCancelButton_ClosesTheLinkField()
    {
        var cut = Render();
        Tool(cut, "link").Click();

        cut.Find("[data-rte-link-cancel]").Click();

        Assert.That(cut.FindAll("[data-rte-link-form]"), Is.Empty);
    }

    [Test]
    public void TheLinkField_StartsEmptyEachTime()
    {
        var cut = Render();
        Tool(cut, "link").Click();
        cut.Find("[data-rte-link-input]").Input("www.orlici.example");
        cut.Find("[data-rte-link-cancel]").Click();

        Tool(cut, "link").Click();

        Assert.That(cut.Find("[data-rte-link-input]").GetAttribute("value"), Is.Null.Or.Empty);
    }

    [TestCase("https://www.orlici.example/tabor", "https://www.orlici.example/tabor")]
    [TestCase("  http://orlici.example  ", "http://orlici.example")]
    [TestCase("HTTPS://ORLICI.EXAMPLE", "HTTPS://ORLICI.EXAMPLE")]
    [TestCase("www.orlici.example", "https://www.orlici.example")]
    [TestCase("orlici.example/tabor?rok=2027", "https://orlici.example/tabor?rok=2027")]
    [TestCase("orlici.example:8080", "https://orlici.example:8080")]
    [TestCase("mailto:info@orlici.example", "mailto:info@orlici.example")]
    [TestCase("MAILTO:info@orlici.example", "MAILTO:info@orlici.example")]
    [TestCase("info@orlici.example", "mailto:info@orlici.example")]
    [TestCase("tel:+420123456789", "tel:+420123456789")]
    public void NormalizeLink_AcceptsTheAddressesOfAMail(string input, string expected) =>
        Assert.That(TmRichTextEditor.NormalizeLink(input), Is.EqualTo(expected));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("slovo")]
    [TestCase("dva slova.cz")]
    [TestCase("javascript:alert(1)")]
    [TestCase("JavaScript:alert(1)")]
    [TestCase("data:text/html,<b>x</b>")]
    [TestCase("vbscript:x")]
    [TestCase("ftp://orlici.example")]
    [TestCase("mailto:")]
    [TestCase("tel:")]
    [TestCase("https://")]
    [TestCase("https://slovo")]
    [TestCase("@orlici.example")]
    [TestCase("jan@slovo")]
    [TestCase("https://orlici.example/a b")]
    [TestCase("https://orlici.example/\"onmouseover=alert(1)")]
    [TestCase("https://orlici.example/\"><script>alert(1)</script>")]
    [TestCase("https://orlici.example/<b>")]
    [TestCase("https://orlici.example/>")]
    [TestCase("orlici.example/\"x")]
    [TestCase("info@orlici.example\"")]
    [TestCase("mailto:info@orlici.example\"<x>")]
    [TestCase("tel:+420\"123")]
    public void NormalizeLink_RefusesWhatIsNoSafeAddress(string? input) =>
        Assert.That(TmRichTextEditor.NormalizeLink(input), Is.Null);

    // --- the colour ---

    [Test]
    public void TheColourButton_OpensThePaletteOfNamedColours()
    {
        var cut = Render();
        Assert.That(cut.FindAll("[data-rte-palette]"), Is.Empty);

        Tool(cut, "color").Click();

        var palette = cut.Find("[data-rte-palette]");
        var swatches = palette.QuerySelectorAll("button").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(palette.GetAttribute("role"), Is.EqualTo("group"));
            Assert.That(Tool(cut, "color").GetAttribute("aria-expanded"), Is.EqualTo("true"));
            Assert.That(Tool(cut, "color").GetAttribute("aria-controls"), Is.EqualTo(palette.Id));
            Assert.That(swatches, Has.Count.EqualTo(6));
            Assert.That(swatches.Select(s => s.GetAttribute("aria-label")), Does.Contain("Barva textu: Červená"));
            Assert.That(swatches.All(s => s.GetAttribute("style")!.Contains("background-color")), Is.True);
        });
    }

    [Test]
    public void ASwatch_SendsItsColour_AndClosesThePalette()
    {
        var cut = Render();
        Tool(cut, "color").Click();

        cut.Find("[data-rte-color='#b91c1c']").Click();

        var arguments = LastArguments("exec");
        Assert.Multiple(() =>
        {
            Assert.That(arguments[1], Is.EqualTo("foreColor"));
            Assert.That(arguments[2], Is.EqualTo("#b91c1c"));
            Assert.That(cut.FindAll("[data-rte-palette]"), Is.Empty);
        });
    }

    [Test]
    public void EscapeInThePalette_ClosesIt()
    {
        var cut = Render();
        Tool(cut, "color").Click();

        cut.Find("[data-rte-palette]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.That(cut.FindAll("[data-rte-palette]"), Is.Empty);
    }

    [Test]
    public void EscapeOnTheTool_ClosesThePaletteAndTheLinkFieldItOpened()
    {
        // UX review P: with the focus still on the tool (Enter opens, the focus stays there), Escape did nothing.
        var cut = Render();
        Tool(cut, "color").Click();

        Tool(cut, "color").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-rte-palette]"), Is.Empty);
            Assert.That(Tool(cut, "color").GetAttribute("aria-expanded"), Is.EqualTo("false"));
        });

        Tool(cut, "link").Click();
        Tool(cut, "link").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-rte-link-form]"), Is.Empty);
            Assert.That(Tool(cut, "link").GetAttribute("aria-expanded"), Is.EqualTo("false"));
            Assert.That(_module.Invocations["link"], Is.Empty);
        });
    }

    [Test]
    public void ThePaletteAndTheLinkField_AreNotOpenTogether()
    {
        var cut = Render();
        Tool(cut, "color").Click();

        Tool(cut, "link").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-rte-palette]"), Is.Empty);
            Assert.That(cut.FindAll("[data-rte-link-form]"), Has.Count.EqualTo(1));
        });
    }

    // --- the HTML tab ---

    [Test]
    public void TheTabs_ShowTheEditorFirst_AndTheHtmlAfterwards()
    {
        var cut = Render("<b>x</b>");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role='tab']").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Editor", "HTML" }));
            Assert.That(cut.Find("[data-rte-panel='editor']").HasAttribute("hidden"), Is.False);
            Assert.That(cut.Find("[data-rte-panel='html']").HasAttribute("hidden"), Is.True);
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<b>x</b>"));
            Assert.That(cut.Find("label[for='" + cut.Find("[data-rte-html]").Id + "']").TextContent, Is.EqualTo("Podpis e-mailů (HTML)"));
        });

        cut.Find("[data-rte-tab='html']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-rte-panel='editor']").HasAttribute("hidden"), Is.True);
            Assert.That(cut.Find("[data-rte-panel='html']").HasAttribute("hidden"), Is.False);
            Assert.That(cut.Find("[data-rte-tab='html']").GetAttribute("aria-selected"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void TheHtmlTab_EditsTheSameValue_AndTheSurfaceFollows()
    {
        var cut = Render("<p>a</p>");
        cut.WaitForAssertion(() => _module.VerifyInvoke("setHtml", 1));
        cut.Find("[data-rte-tab='html']").Click();

        cut.Find("[data-rte-html]").Input("<p>b</p>");

        cut.WaitForAssertion(() => _module.VerifyInvoke("setHtml", 2));
        Assert.Multiple(() =>
        {
            Assert.That(_changes, Is.EqualTo(new[] { "<p>b</p>" }));
            Assert.That(cut.Instance.Value, Is.EqualTo("<p>b</p>"));
            Assert.That(LastArguments("setHtml")[1], Is.EqualTo("<p>b</p>"), "the surface follows the other tab");
        });
    }

    [Test]
    public async Task WhatIsTypedInTheSurface_IsInTheHtmlTab()
    {
        var cut = Render("<p>a</p>");

        await EditorInput(cut, "<p>ab</p>");

        Assert.That(cut.Find("[data-rte-html]").GetAttribute("value"), Is.EqualTo("<p>ab</p>"));
    }

    [Test]
    public void WithoutTheHtmlTab_ThereAreNoTabs()
    {
        var cut = Render(htmlTab: false);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role='tab']"), Is.Empty);
            Assert.That(cut.FindAll("[data-rte-html]"), Is.Empty);
            Assert.That(cut.Find("[data-rte-panel='editor']").HasAttribute("role"), Is.False);
        });
    }

    [Test]
    public void SwitchingTheTab_ClosesTheLinkFieldAndThePalette()
    {
        var cut = Render();
        Tool(cut, "link").Click();
        cut.Find("[data-rte-tab='html']").Click();
        Assert.That(cut.FindAll("[data-rte-link-form]"), Is.Empty, "the link field");

        cut.Find("[data-rte-tab='editor']").Click();
        Tool(cut, "color").Click();
        Assert.That(cut.FindAll("[data-rte-palette]"), Has.Count.EqualTo(1));
        cut.Find("[data-rte-tab='html']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-rte-palette]"), Is.Empty, "the palette");
            Assert.That(Tool(cut, "color").GetAttribute("aria-expanded"), Is.EqualTo("false"));
        });
    }

    // --- the limit and the error ---

    [Test]
    public void TheCounter_TurnsRedAboveNinetyPercent()
    {
        var below = Render(new string('a', 90), maxLength: 100);
        var above = Render(new string('a', 91), maxLength: 100);

        Assert.Multiple(() =>
        {
            Assert.That(below.Find("[data-char-counter]").ClassList, Does.Not.Contain("text-status-error-text"));
            Assert.That(above.Find("[data-char-counter]").ClassList, Does.Contain("text-status-error-text"));
        });
    }

    [Test]
    public void WithoutALimit_ThereIsNoCounter()
    {
        var cut = Render("<p>a</p>");

        Assert.That(cut.FindAll("[data-char-counter]"), Is.Empty);
    }

    [Test]
    public void AnError_IsShown_AndMarksBothFieldsInvalid()
    {
        var cut = Render("<p>a</p>", maxLength: 100, error: "Podpis je příliš dlouhý.");

        var error = cut.Find("[data-rte-error]");
        Assert.Multiple(() =>
        {
            Assert.That(error.TextContent, Is.EqualTo("Podpis je příliš dlouhý."));
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("aria-describedby"), Is.EqualTo(error.Id));
            Assert.That(cut.Find("[data-rte-html]").GetAttribute("aria-invalid"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void WithoutAnError_TheSurfaceIsDescribedByTheCounter()
    {
        var cut = Render("<p>a</p>", maxLength: 100);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-rte-error]"), Is.Empty);
            Assert.That(cut.Find("[data-rte-surface]").HasAttribute("aria-invalid"), Is.False);
            Assert.That(cut.Find("[data-rte-surface]").GetAttribute("aria-describedby"), Is.EqualTo(cut.Find("[data-char-counter]").Id));
        });
    }

    // --- from the owner and to the module ---

    [Test]
    public async Task InsertHtml_GoesToTheSurface_AfterTheRenderInTheEditorTab()
    {
        var cut = Render();
        cut.Find("[data-rte-tab='html']").Click();

        await cut.InvokeAsync(() => cut.Instance.InsertHtml("<img src=\"https://api.example.cz/logo\" alt=\"Logo\">"));

        Assert.Multiple(() =>
        {
            Assert.That(LastArguments("insertHtml")[1], Is.EqualTo("<img src=\"https://api.example.cz/logo\" alt=\"Logo\">"));
            Assert.That(cut.Find("[data-rte-panel='editor']").HasAttribute("hidden"), Is.False, "the surface must be visible to take a caret");
            Assert.That(_module.Invocations["insertHtml"], Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task DisposingTheComponent_StopsTheModule()
    {
        var cut = Render();

        await DisposeComponentsAsync();

        _module.VerifyInvoke("dispose");
    }

    // The page can leave while the module is still being imported (a slow network): the reference the module would call is disposed
    // by then, and starting the module on it would throw ObjectDisposedException. The module that arrives is let go of unused.
    [Test]
    public async Task ADisposeWhileTheModuleIsLoading_NeverStartsTheModule_AndLetsItGo()
    {
        await using var context = new BunitContext();
        var runtime = new GatedJsRuntime();
        context.Services.AddSingleton<IJSRuntime>(runtime);
        var loaded = new RecordingModule();
        var cut = context.Render<TmRichTextEditor>(p => p.Add(x => x.Label, "Podpis e-mailů").Add(x => x.Value, "<p>a</p>"));
        Assert.That(SpinWait.SpinUntil(() => runtime.Imports == 1, TimeSpan.FromSeconds(5)), Is.True, "the module is being imported");

        await context.DisposeComponentsAsync();
        runtime.Module.SetResult(loaded);

        Assert.That(SpinWait.SpinUntil(() => loaded.Disposed, TimeSpan.FromSeconds(5)), Is.True, "the module is let go of");
        Assert.That(loaded.Calls, Is.Empty, "nothing was started on it: not init, not setHtml");
    }

    // bUnit's JS interop does not let a test hold the module import back, so this runtime answers `import` only when told to.
    private sealed class GatedJsRuntime : IJSRuntime
    {
        public TaskCompletionSource<IJSObjectReference> Module { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Imports { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier != "import") return ValueTask.FromResult(default(TValue)!);
            Imports++;
            return (ValueTask<TValue>)(object)new ValueTask<IJSObjectReference>(Module.Task);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    private sealed class RecordingModule : IJSObjectReference
    {
        public List<string> Calls { get; } = new();

        public bool Disposed { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier);
            return ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
