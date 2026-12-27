using ApplicationWizardSteps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;
using Bunit;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Linq;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardPage = Tabormat.Frontend.Pages.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>Step „Kontrola a odeslání“ (WizardReviewStep), through the page.</summary>
[TestFixture]
public class WizardReviewStepTests : ApplicationWizardTestBase
{
    [Test]
    public void ReviewStep_ShowsDerivedDateInsteadOfStaleManualDate()
    {
        _wizardState.SetState(CreateReviewReadyState(s => s with { Nationality = "CZ", BirthNumber = "140510/1005", DateOfBirth = new DateOnly(2016, 1, 1) }));
        var child = Render().Find("[data-review-section='child-info']");
        Assert.That(child.TextContent, Does.Contain("10.05.2014"));
        Assert.That(child.TextContent, Does.Not.Contain("01.01.2016"));
    }

    [Test]
    public void Step4_ReviewStep_HidesCampTerms_WhenTermsDisabled()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = ApplicationWizardSteps.Review }));
        var cut = Render();

        var consentsSection = cut.Find("[data-review-section='consents']");
        Assert.That(consentsSection.InnerHtml, Does.Not.Contain("Podmínky účasti"));
    }

    [Test]
    public void Step4_ReviewStep_ShowsCampTerms_WhenTermsEnabled()
    {
        _apiClient.CampPrivacyResult = ConsentInfo(Processing, Terms);
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = ApplicationWizardSteps.Review }));
        var cut = Render();

        var consentsSection = cut.Find("[data-review-section='consents']");
        Assert.That(consentsSection.InnerHtml, Does.Contain("Podmínky účasti"));
    }

    [Test]
    public void ReviewStep_MarksOnlyTheRequiredConsents()
    {
        _apiClient.CampPrivacyResult = ConsentInfo(Processing, Cancellation);
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = ApplicationWizardSteps.Review }));

        var labels = Render().FindAll("[data-review-section='consents'] dt").Select(dt => dt.TextContent.Trim()).ToList();

        Assert.That(labels, Does.Contain($"{Processing.Name} (povinné)").And.Contain(Cancellation.Name));
    }

    [Test]
    public void ReviewStep_HidesDocumentsSection_WhenNoDocuments()
    {
        _apiClient.RequiredDocumentsResult = new List<RequiredDocumentResponse>();
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        var reviewSections = cut.FindAll("[data-review-section]");
        // Should have 4 sections (child, guardians, custom-fields, consents) instead of 5
        Assert.That(reviewSections.Count, Is.EqualTo(4));
        Assert.That(cut.FindAll("[data-review-section='documents']").Count, Is.EqualTo(0));
    }

    [Test]
    public void ReviewStep_ShowsDocumentsSection_WhenDocumentsExist()
    {
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        Assert.That(cut.FindAll("[data-review-section='documents']").Count, Is.EqualTo(1));
    }

    [Test]
    public void ReviewStep_ShowsOptionalLabel_ForNonRequiredDocuments()
    {
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        var docSection = cut.Find("[data-review-section='documents']");
        Assert.That(docSection.InnerHtml, Does.Contain("Volitelné – lze doplnit později"));
    }

    [Test]
    public void ReviewStep_HasFewerEditButtons_WhenNoDocuments()
    {
        _apiClient.RequiredDocumentsResult = new List<RequiredDocumentResponse>();
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        // Should have 4 edit buttons (no documents edit) instead of 5
        Assert.That(cut.FindAll("button[data-edit-step]").Count, Is.EqualTo(4));
    }

    [Test]
    public void Step6_RendersReviewSummaryWithEditButtons()
    {
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Kontrola a odeslání"));
        Assert.That(cut.FindAll("[data-review-section]").Count, Is.EqualTo(5));
        Assert.That(cut.FindAll("button[data-edit-step]").Count, Is.EqualTo(5));
        Assert.That(cut.Markup, Does.Contain("Honza"));
    }

    [Test]
    public void Step6_EditSectionButton_DispatchesSetApplicationWizardStepAction()
    {
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button[data-edit-step='consents']").Click();

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Step, Is.EqualTo(3));
    }

    [Test]
    public void ReviewStep_ShowsNationality()
    {
        _wizardState.SetState(CreateReviewReadyState(s => s with { Nationality = "SK" }));
        var cut = Render();

        var reviewSection = cut.Find("[data-review-section='child-info']");
        Assert.That(reviewSection.InnerHtml, Does.Contain("Státní občanství"));
        Assert.That(reviewSection.InnerHtml, Does.Contain("Slovensko"));
    }

    // The state keeps the option value ("vegetarian"); the review shows what the parent picked: the organizer's label.
    [Test]
    public void ReviewStep_SelectAndMultiSelectCustomFields_ShowOptionLabelsNotValues()
    {
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        var select = cut.Find($"[data-review-custom-field='{SelectFieldId}']");
        var multiSelect = cut.Find($"[data-review-custom-field='{MultiSelectFieldId}']");
        Assert.That(select.TextContent, Does.Contain("Vegetariánská strava"));
        Assert.That(multiSelect.TextContent, Does.Contain("Plavání, Turistika"));
    }

    [Test]
    public void ReviewStep_SelectCustomFieldWithUnknownOption_ShowsTheStoredValue()
    {
        _wizardState.SetState(CreateReviewReadyState(s => s with
        {
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>(s.CustomFieldValues)
            {
                [SelectFieldId] = new(SelectFieldId, CustomFieldType.Select, StringValue: "smazaná možnost")
            }
        }));
        var cut = Render();

        Assert.That(cut.Find($"[data-review-custom-field='{SelectFieldId}']").TextContent, Does.Contain("smazaná možnost"));
    }

    [Test]
    public void ReviewStep_ShowsBirthNumber_WhenProvided()
    {
        _wizardState.SetState(CreateReviewReadyState(s => s with { BirthNumber = "140510/1005" }));
        var cut = Render();

        var reviewSection = cut.Find("[data-review-section='child-info']");
        Assert.That(reviewSection.InnerHtml, Does.Contain("Rodné číslo"));
        Assert.That(reviewSection.InnerHtml, Does.Contain("140510/1005"));
    }

    [Test]
    public void ReviewStep_HidesBirthNumber_WhenEmpty()
    {
        _wizardState.SetState(CreateReviewReadyState(s => s with { BirthNumber = null }));
        var cut = Render();

        var reviewSection = cut.Find("[data-review-section='child-info']");
        Assert.That(reviewSection.InnerHtml, Does.Not.Contain("Rodné číslo"));
    }

    // Every ISO country has its Czech name (Countries); a code outside the list stays readable as the code.
    [TestCase("FR", "Francie")]
    [TestCase("UA", "Ukrajina")]
    [TestCase("XK", "XK")]
    public void ReviewStep_Citizenship_ShowsTheCzechNameOfTheCode(string code, string expected)
    {
        _wizardState.SetState(CreateReviewReadyState(s => s with { Nationality = code }));
        var cut = Render();

        var row = cut.Find("[data-review-section='child-info']").QuerySelectorAll("dt")
            .Single(dt => dt.TextContent == "Státní občanství").NextElementSibling!;
        Assert.That(row.TextContent.Trim(), Is.EqualTo(expected));
    }
}
