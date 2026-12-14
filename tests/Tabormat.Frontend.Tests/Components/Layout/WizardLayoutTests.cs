using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Layout;
using Microsoft.AspNetCore.Components;
using AngleSharp.Dom;
using static Tabormat.Frontend.Components.Layout.WizardLayout;

namespace Tabormat.Frontend.Tests.Components.Layout;

[TestFixture]
public class WizardLayoutTests : BunitContext
{
    private static readonly List<WizardStep> DefaultSteps = new()
    {
        new WizardStep("edit_note", "Základní info", "Název a popis"),
        new WizardStep("calendar_today", "Termíny", "Datum a místo"),
        new WizardStep("groups", "Publikum", "Věk a kapacita"),
        new WizardStep("payments", "Cena", "Cena a publikování")
    };

    [Test]
    public void RendersSidebar_WithWizardSteps()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        var aside = cut.Find("aside");
        Assert.That(aside, Is.Not.Null);
        Assert.That(aside.ClassList, Does.Contain("w-72"));
        Assert.That(aside.ClassList, Does.Contain("bg-bg-sidebar"));
    }

    [Test]
    public void ShowProgressFalse_HidesTheStepPosition()
    {
        var cut = Render<WizardLayout>(p => p
            .Add(x => x.Steps, DefaultSteps)
            .Add(x => x.CurrentStep, 3)
            .Add(x => x.ShowProgress, false));

        Assert.That(cut.FindAll("[data-wizard-progress]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Krok 4"));
    }

    [Test]
    public void FutureSteps_AreNotClickable_ByDefault()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        Assert.That(cut.FindAll("[data-wizard-step-forward]"), Is.Empty);
    }

    [Test]
    public void AllowForwardSteps_FutureStepsInvokeOnStepClick()
    {
        var clicked = new List<int>();
        var cut = Render<WizardLayout>(p => p
            .Add(x => x.Steps, DefaultSteps)
            .Add(x => x.CurrentStep, 1)
            .Add(x => x.AllowForwardSteps, true)
            .Add(x => x.OnStepClick, EventCallback.Factory.Create<int>(this, clicked.Add)));

        // Sidebar and mobile stepper each offer the two steps after the current one.
        var forward = cut.FindAll("[data-wizard-step-forward]");
        Assert.That(forward, Has.Count.EqualTo(4));
        Assert.That(forward.All(b => b.TagName == "BUTTON"), Is.True);
        forward[1].Click();
        Assert.That(clicked, Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void RendersProgressHeader_WithTitle()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0, title: "Nový tábor");

        var heading = cut.Find("aside h2");
        Assert.That(heading.TextContent, Is.EqualTo("Nový tábor"));
    }

    [Test]
    // The sidebar says where the user is ("Krok 1 ze 4"), not "Dokončeno 0 %"; the bar shows the same position.
    [TestCase(0, "Krok 1 ze 4", "25%")]
    [TestCase(2, "Krok 3 ze 4", "75%")]
    [TestCase(3, "Krok 4 ze 4", "100%")]
    public void RendersTheStepPosition(int currentStep, string expected, string barWidth)
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: currentStep);

        Assert.That(cut.Find("[data-wizard-progress]").TextContent, Is.EqualTo(expected));
        Assert.That(cut.Find("aside div.bg-primary.h-full").GetAttribute("style"), Does.Contain($"width: {barWidth}"));
    }

    // "ze" where Czech reads the number with a consonant cluster or a sibilant, "z" otherwise.
    [TestCase(2, "Krok 1 ze 2")]
    [TestCase(3, "Krok 1 ze 3")]
    [TestCase(4, "Krok 1 ze 4")]
    [TestCase(5, "Krok 1 z 5")]
    [TestCase(6, "Krok 1 ze 6")]
    [TestCase(7, "Krok 1 ze 7")]
    [TestCase(8, "Krok 1 z 8")]
    [TestCase(10, "Krok 1 z 10")]
    public void StepOf_UsesTheRightPreposition(int total, string expected)
    {
        Assert.That(WizardLayout.StepOf(1, total), Is.EqualTo(expected));
    }

    [Test]
    public void RendersProgressBar()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        var progressBar = cut.Find("aside div.bg-primary.h-full");
        Assert.That(progressBar, Is.Not.Null);
        Assert.That(progressBar.ClassList, Does.Contain("rounded-full"));
    }

    [Test]
    public void ActiveStep_ShowsStepIcon()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        var activeStep = cut.Find("[aria-current='step']");
        var icon = activeStep.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Not.Null);
        Assert.That(icon!.TextContent, Is.EqualTo("calendar_today"));
    }

    [Test]
    public void ActiveStep_ShowsItsTitle()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.QuerySelectorAll("p")[0].TextContent, Is.EqualTo("Základní info"));
    }

    [Test]
    public void ActiveStep_ShowsDescription()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.QuerySelectorAll("p").Select(p => p.TextContent), Is.EqualTo(new[] { "Základní info", "Název a popis" }));
    }

    [Test]
    public void CompletedStep_HasCheckIcon()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 2);

        // Step 0 and 1 are completed (buttons)
        var completedButtons = cut.FindAll("aside nav button");
        Assert.That(completedButtons.Count, Is.EqualTo(2));

        var firstCompletedIcon = completedButtons[0].QuerySelector("span.material-symbols-outlined");
        Assert.That(firstCompletedIcon, Is.Not.Null);
        Assert.That(firstCompletedIcon!.TextContent, Is.EqualTo("check_circle"));
    }

    [Test]
    public void CompletedStep_IsClickable()
    {
        int clickedStep = -1;
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 2,
            onStepClick: EventCallback.Factory.Create<int>(this, (int s) => clickedStep = s));

        var completedButtons = cut.FindAll("aside nav button");
        completedButtons[0].Click();

        Assert.That(clickedStep, Is.EqualTo(0));
    }

    [Test]
    public void CompletedStep_ClickNavigatesToStep()
    {
        int clickedStep = -1;
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 3,
            onStepClick: EventCallback.Factory.Create<int>(this, (int s) => clickedStep = s));

        var completedButtons = cut.FindAll("aside nav button");
        completedButtons[1].Click();

        Assert.That(clickedStep, Is.EqualTo(1));
    }

    [Test]
    public void FutureStep_IsNotClickable()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        // Only nav children: 1 active div + 3 future divs, no buttons
        var navButtons = cut.FindAll("aside nav button");
        Assert.That(navButtons.Count, Is.EqualTo(0));
    }

    [Test]
    public void RendersActionBar_WithNextButton()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        var nextButton = cut.Find("[data-wizard-next]");
        Assert.That(nextButton, Is.Not.Null);
        Assert.That(nextButton.TextContent.Trim(), Is.EqualTo("Další"));
    }

    [Test]
    public void LastStep_ShowsSubmitText()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 3);

        var submitButton = cut.Find("[data-wizard-next]");
        Assert.That(submitButton.TextContent, Does.Contain("Odeslat"));
    }

    [Test]
    public void BackButton_NotShownOnFirstStep()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        var actionBar = cut.FindAll("[data-wizard-actions] button");
        // Only Next (green), no Back
        var backButtons = actionBar.Where(b => b.TextContent.Trim() == "Zpět").ToList();
        Assert.That(backButtons, Is.Empty);
    }

    [Test]
    public void BackButton_ShownOnSubsequentSteps()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        var buttons = cut.FindAll("[data-wizard-actions] button");
        var backButton = buttons.FirstOrDefault(b => b.TextContent.Trim() == "Zpět");
        Assert.That(backButton, Is.Not.Null);
    }

    [Test]
    public void BackButton_TriggersOnBack()
    {
        bool backCalled = false;
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 2,
            onBack: EventCallback.Factory.Create(this, () => backCalled = true));

        var buttons = cut.FindAll("[data-wizard-actions] button");
        var backButton = buttons.First(b => b.TextContent.Trim() == "Zpět");
        backButton.Click();

        Assert.That(backCalled, Is.True);
    }

    [Test]
    public void NextButton_TriggersOnNext()
    {
        bool nextCalled = false;
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0,
            onNext: EventCallback.Factory.Create(this, () => nextCalled = true));

        var nextButton = cut.Find("[data-wizard-next]");
        nextButton.Click();

        Assert.That(nextCalled, Is.True);
    }

    [Test]
    public void NextButton_IsDisabled_WhenNextDisabledIsTrue()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0, nextDisabled: true);

        var nextButton = cut.Find("[data-wizard-next]");
        Assert.That(nextButton.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void ChildContent_RenderedInMainArea()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0,
            childContent: "<p class='test-content'>Form fields here</p>");

        var content = cut.Find("p.test-content");
        Assert.That(content, Is.Not.Null);
        Assert.That(content.TextContent, Is.EqualTo("Form fields here"));
    }

    [Test]
    public void SidebarFooter_RenderedWhenProvided()
    {
        var cut = Render<WizardLayout>(parameters => parameters
            .Add(p => p.Steps, DefaultSteps)
            .Add(p => p.CurrentStep, 0)
            .Add(p => p.OnNext, EventCallback.Factory.Create(this, () => { }))
            .Add(p => p.OnBack, EventCallback.Factory.Create(this, () => { }))
            .Add(p => p.SidebarFooter, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<div class='pro-tip'>Pro tip content</div>");
            }))
            .Add(p => p.ChildContent, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<div>Body</div>");
            })));

        var proTip = cut.Find("div.pro-tip");
        Assert.That(proTip, Is.Not.Null);
        Assert.That(proTip.TextContent, Is.EqualTo("Pro tip content"));
    }

    [Test]
    public void MobileStepper_VisibleOnMobile()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        // Mobile stepper div has lg:hidden
        var mobileStepper = cut.Find("div.lg\\:hidden");
        Assert.That(mobileStepper, Is.Not.Null);
    }

    [Test]
    public void MobileStepper_IsANamedKeyboardFocusableRegion()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        // On step 1 the horizontally scrolling stepper has no focusable step yet (axe scrollable-region-focusable).
        var mobileStepper = cut.Find("div.lg\\:hidden");
        Assert.That(mobileStepper.GetAttribute("role"), Is.EqualTo("region"));
        Assert.That(mobileStepper.GetAttribute("tabindex"), Is.EqualTo("0"));
        Assert.That(mobileStepper.GetAttribute("aria-label"), Is.EqualTo("Průvodce kroky"));
    }

    [Test]
    public void Sidebar_HasNavWithAriaLabel()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 0);

        var nav = cut.Find("aside nav");
        Assert.That(nav.GetAttribute("aria-label"), Is.EqualTo("Průvodce kroky"));
    }

    [Test]
    public void StepWithoutDescription_DoesNotRenderDescriptionParagraph()
    {
        var stepsNoDesc = new List<WizardStep>
        {
            new WizardStep("edit_note", "Základní info"),
            new WizardStep("calendar_today", "Termíny")
        };

        var cut = RenderWizard(steps: stepsNoDesc, currentStep: 0);

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.QuerySelectorAll("p").Select(p => p.TextContent), Is.EqualTo(new[] { "Základní info" }));
    }

    // ============================================================
    // STICKY BARS, LAST STEP, FOCUS AFTER A REJECTED STEP
    // ============================================================

    // Regression: the stepper was absolute top-0 (under the z-20 header) and the Back/Next bar sat at the end of the
    // content (y=1378 on a 900px screen) because the wizard's own scroller never scrolled inside the AppShell.
    [Test]
    public void MobileStepper_AndActionBar_AreStickyInTheFlow()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        var stepper = cut.Find("[data-wizard-stepper]");
        Assert.That(stepper.ClassList, Does.Contain("sticky"));
        Assert.That(stepper.ClassList, Does.Not.Contain("absolute"));
        var actions = cut.Find("[data-wizard-actions]");
        Assert.That(actions.ClassList, Does.Contain("sticky"));
        Assert.That(actions.ClassList, Does.Contain("bottom-0"));
        Assert.That(cut.FindAll(".overflow-y-auto.pt-14"), Is.Empty, "no inner scroller with stepper padding");
    }

    [Test]
    public void MobileStepper_CompletedStep_IsA44pxTarget()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 2);

        var completed = cut.Find("[data-wizard-stepper]").QuerySelectorAll("button");
        Assert.That(completed, Has.Length.EqualTo(2));
        Assert.That(completed.Select(b => b.ClassList.Contains("min-h-11")), Is.All.True);
        Assert.That(completed[0].GetAttribute("aria-label"), Is.EqualTo("Základní info (dokončeno)"));
    }

    // Regression (axe label-content-name-mismatch): the sidebar's completed steps were named „Title (dokončeno)“ by an
    // aria-label although their visible text also holds the step description.
    [Test]
    public void SidebarCompletedStep_IsNamedByItsVisibleText_PlusStateForScreenReaders()
    {
        var steps = new List<WizardLayout.WizardStep>
        {
            new("person", "Dítě", "Údaje o dítěti"),
            new("family_restroom", "Zástupci", "Zákonní zástupci")
        };
        var cut = RenderWizard(steps: steps, currentStep: 1);

        var button = cut.Find("aside nav button");
        Assert.That(button.HasAttribute("aria-label"), Is.False);
        Assert.That(button.QuerySelector(".sr-only")!.TextContent, Is.EqualTo("(dokončeno)"));
        var text = string.Join(" ", button.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.That(text, Does.Contain("Dítě").And.Contain("Údaje o dítěti").And.EndWith("(dokončeno)"));
    }

    [Test]
    public void LastStep_ButtonSaysOdeslat_WithoutAnArrow()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 3);

        Assert.That(cut.Find("[data-wizard-next]").TextContent.Trim(), Is.EqualTo("Odeslat"));
    }

    [Test]
    public void NextAfterARejectedStep_AsksTheBrowserToFocusTheFirstInvalidField()
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(0);
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);
        var callsBefore = JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.wizardAfterNext");

        cut.Find("[data-wizard-next]").Click();

        var call = JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.wizardAfterNext").Skip(callsBefore).Single();
        Assert.That(call.Arguments[1], Is.False, "the step did not change: focus the first aria-invalid field");
    }

    // Audit P12: after "Další" the focus stayed on the button at the bottom, so a keyboard user had to Tab through the
    // footer, the header and the stepper to reach the new step. A step that opened cleanly gets the focus on its heading.
    [Test]
    public void NextThatOpensTheNextStep_FocusesTheNewStepsHeading()
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(0);
        JSInterop.SetupVoid("Tabormat.focusStepHeading", _ => true);
        IRenderedComponent<WizardLayout>? cut = null;
        cut = RenderWizard(steps: DefaultSteps, currentStep: 1,
            onNext: EventCallback.Factory.Create(this, () => cut!.Render(p => p.Add(x => x.CurrentStep, 2))));

        cut.Find("[data-wizard-next]").Click();

        var calls = JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.focusStepHeading").ToList();
        Assert.That(calls, Has.Count.EqualTo(1), "the heading of the new step takes the focus");
        Assert.That(JSInterop.Invocations.Any(i => i.Identifier == "Tabormat.wizardAfterNext" && i.Arguments[1] is true), Is.True,
            "the page reported that the step changed");
    }

    // B-042 (3): the camp edit uploads the new photo on "Další" and renders an overlay meanwhile. That render used up the
    // check before the upload ended, so a rejected photo got neither the focus nor the summary. The check runs once the
    // page has finished.
    [Test]
    public void NextOfAPageThatRendersWhileWorking_ChecksTheStepOnlyOnceThePageHasFinished()
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(1);
        var upload = new TaskCompletionSource();
        IRenderedComponent<WizardLayout>? cut = null;
        cut = RenderWizard(steps: DefaultSteps, currentStep: 0,
            onNext: EventCallback.Factory.Create(this, async () =>
            {
                cut!.Render(p => p.Add(x => x.NextDisabled, true)); // the overlay while uploading
                await upload.Task;
            }));
        var callsBefore = JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.wizardAfterNext");

        cut.Find("[data-wizard-next]").Click();
        Assert.That(JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.wizardAfterNext"), Is.EqualTo(callsBefore),
            "still uploading: nothing to check yet");

        cut.InvokeAsync(upload.SetResult);

        cut.WaitForAssertion(() =>
            Assert.That(JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.wizardAfterNext"), Is.EqualTo(callsBefore + 1)));
        Assert.That(cut.WaitForElement("[data-wizard-invalid-summary]").TextContent.Trim(), Is.EqualTo("Doplňte nebo opravte 1 pole."));
    }

    [Test]
    public void NextRejectedByTheStep_KeepsTheFocusOnTheFirstInvalidFieldNotTheHeading()
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(2);
        JSInterop.SetupVoid("Tabormat.focusStepHeading", _ => true);
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        cut.Find("[data-wizard-next]").Click();

        Assert.That(JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.focusStepHeading"), Is.Empty);
    }

    // After a rejected "Další" the user only saw the focus jump; the bar now says how many fields need fixing.
    [TestCase(1, "Doplňte nebo opravte 1 pole.")]
    [TestCase(3, "Doplňte nebo opravte 3 pole.")]
    [TestCase(6, "Doplňte nebo opravte 6 polí.")]
    public void NextAfterARejectedStep_SaysHowManyFieldsNeedFixing(int invalidFields, string expected)
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(invalidFields);
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        cut.Find("[data-wizard-next]").Click();

        var summary = cut.WaitForElement("[data-wizard-invalid-summary]");
        Assert.That(summary.TextContent.Trim(), Is.EqualTo(expected));
        Assert.That(summary.GetAttribute("role"), Is.EqualTo("alert"));
    }

    // B-042 (2): the count is stale as soon as the user starts fixing; the first edit in the step clears it (the fields
    // keep their own messages).
    // "input" fires for text fields, selects, checkboxes, radios and dates alike and bubbles to the step's container.
    [TestCase("<input id=\"field\" aria-invalid=\"true\" />")]
    [TestCase("<select id=\"field\" aria-invalid=\"true\"><option>A</option><option>B</option></select>")]
    public void InvalidSummary_ClearsOnTheFirstEditInTheStep(string field)
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(2);
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1, childContent: field);
        cut.Find("[data-wizard-next]").Click();
        cut.WaitForElement("[data-wizard-invalid-summary]");

        cut.Find("#field").Input("B");

        Assert.That(cut.FindAll("[data-wizard-invalid-summary]"), Is.Empty);
    }

    [Test]
    public void WithoutASummary_EditsInTheStepAreNotListenedTo()
    {
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1, childContent: "<input id=\"name\" />");

        Assert.Throws<Bunit.MissingEventHandlerException>(() => cut.Find("#name").Input("Jan"),
            "no handler while there is no summary: typing must not re-render the wizard");
    }

    [Test]
    public void InvalidSummary_IsGoneOnTheNextStep()
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(2);
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);
        cut.Find("[data-wizard-next]").Click();
        cut.WaitForElement("[data-wizard-invalid-summary]");

        cut.Render(p => p.Add(x => x.CurrentStep, 2));

        Assert.That(cut.FindAll("[data-wizard-invalid-summary]"), Is.Empty);
    }

    [Test]
    public void NoInvalidFields_NoSummary()
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(0);
        var cut = RenderWizard(steps: DefaultSteps, currentStep: 1);

        cut.Find("[data-wizard-next]").Click();

        Assert.That(cut.FindAll("[data-wizard-invalid-summary]"), Is.Empty);
    }

    [Test]
    public void ShowActionsFalse_HidesTheBackNextBar()
    {
        var cut = Render<WizardLayout>(p => p
            .Add(x => x.Steps, DefaultSteps)
            .Add(x => x.CurrentStep, 0)
            .Add(x => x.ShowActions, false));

        Assert.That(cut.FindAll("[data-wizard-actions]"), Is.Empty);
        Assert.That(cut.FindAll("[data-wizard-stepper]"), Has.Count.EqualTo(1), "the steps stay visible");
    }

    // Regression: a click on a later step that the page rejected (invalid current step) left the focus on the step
    // button, so a keyboard user did not learn why nothing happened.
    [Test]
    public void StepClickRejectedByThePage_AsksTheBrowserToFocusTheFirstInvalidField()
    {
        JSInterop.Setup<int>("Tabormat.wizardAfterNext", _ => true).SetResult(0);
        var cut = Render<WizardLayout>(p => p
            .Add(x => x.Steps, DefaultSteps)
            .Add(x => x.CurrentStep, 1)
            .Add(x => x.AllowForwardSteps, true)
            .Add(x => x.OnStepClick, EventCallback.Factory.Create<int>(this, _ => { })));
        var callsBefore = JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.wizardAfterNext");

        cut.FindAll("[data-wizard-step-forward]").First().Click();

        var call = JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.wizardAfterNext").Skip(callsBefore).Single();
        Assert.That(call.Arguments[1], Is.False, "the step did not change: focus the first aria-invalid field");
    }

    private IRenderedComponent<WizardLayout> RenderWizard(
        List<WizardStep> steps,
        int currentStep,
        string? title = null,
        string childContent = "<div>Body</div>",
        EventCallback? onNext = null,
        EventCallback? onBack = null,
        EventCallback<int>? onStepClick = null,
        bool nextDisabled = false)
    {
        return Render<WizardLayout>(parameters =>
        {
            parameters
                .Add(p => p.Steps, steps)
                .Add(p => p.CurrentStep, currentStep)
                .Add(p => p.NextDisabled, nextDisabled)
                .Add(p => p.OnNext, onNext ?? EventCallback.Factory.Create(this, () => { }))
                .Add(p => p.OnBack, onBack ?? EventCallback.Factory.Create(this, () => { }))
                .Add(p => p.ChildContent, (RenderFragment)(builder =>
                {
                    builder.AddMarkupContent(0, childContent);
                }));

            if (title != null)
                parameters.Add(p => p.Title, title);

            if (onStepClick.HasValue)
                parameters.Add(p => p.OnStepClick, onStepClick.Value);
        });
    }
}
