using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>Vlastní pole (ApplicationCustomFieldsTab).</summary>
[TestFixture]
public class ApplicationCustomFieldsTabTests : ApplicationDetailTestBase
{
    // ============================================================
    // TAB: CUSTOM FIELDS
    // ============================================================

    [Test]
    public void CustomFieldsTab_ShowsFieldValues()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Tričko velikost", FieldType = CustomFieldType.ShortText, StringValue = "M" },
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Počet nocí", FieldType = CustomFieldType.Number, NumberValue = 7 }
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain("Tričko velikost"));
        Assert.That(cut.Markup, Does.Contain("M"));
        Assert.That(cut.Markup, Does.Contain("Počet nocí"));
    }

    // A number answer reads as entered, not as an amount with two fixed decimals ("Počet sourozenců 2,00").
    [TestCase(2, "2")]
    [TestCase(50.5, "50,5")]
    [TestCase(0, "0")]
    public void CustomFieldsTab_NumberField_ShowsTheValueWithoutTrailingZeros(decimal value, string expected)
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Počet sourozenců", FieldType = CustomFieldType.Number, NumberValue = value }
            }
        };
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(InfoRow(cut, "Počet sourozenců"), Is.EqualTo(expected));
    }

    [Test]
    public void CustomFieldsTab_ShowsDateFieldFormatted()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Příjezd", FieldType = CustomFieldType.Date, DateValue = new DateTime(2025, 7, 1) }
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain("01.07.2025"));
    }

    [Test]
    public void CustomFieldsTab_ShowsCheckboxField()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Vegetarián", FieldType = CustomFieldType.Checkbox, BoolValue = true }
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain("Vegetarián"));
        Assert.That(cut.Markup, Does.Contain("Ano"));
    }

    [Test]
    public void CustomFieldsTab_ShowsMultiSelectField()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Aktivity", FieldType = CustomFieldType.MultiSelect, MultiSelectValues = new[] { "Plavání", "Horolezectví" } }
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain("Plavání, Horolezectví"));
    }

    // The API returns the stored option value next to the label; the organizer reads the label.
    [Test]
    public void CustomFieldsTab_SelectAndMultiSelect_ShowOptionLabelsNotStoredValues()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new()
                {
                    CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Strava", FieldType = CustomFieldType.Select,
                    StringValue = "vegetariánská", SelectedOptionLabels = new[] { "Vegetariánská" }
                },
                new()
                {
                    CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Aktivity", FieldType = CustomFieldType.MultiSelect,
                    MultiSelectValues = new[] { "plavání", "smazaná" }, SelectedOptionLabels = new[] { "Plavání", "smazaná" }
                }
            }
        };
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain("Vegetariánská"));
        Assert.That(cut.Markup, Does.Not.Contain("vegetariánská"));
        Assert.That(cut.Markup, Does.Contain("Plavání, smazaná"));
    }

    [Test]
    public void CustomFieldsTab_ShowsEmptyState_WhenNoFields()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>()
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain("Žádná vlastní pole"));
    }

    // B-233, D-092: "Pro tento tábor / toto soustředění / tuto akci" (the demonstrative agrees with the type).
    [TestCase(EventType.Camp, "Pro tento tábor nejsou definována žádná vlastní pole.")]
    [TestCase(EventType.Training, "Pro toto soustředění nejsou definována žádná vlastní pole.")]
    [TestCase(EventType.Other, "Pro tuto akci nejsou definována žádná vlastní pole.")]
    public void CustomFieldsTab_EmptyState_NamesTheEventByItsType(EventType eventType, string expected)
    {
        _apiClient.CampEventType = eventType;
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>()
        };
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    // B6: the organizer got the storage path as plain text and no way to open the file.
    [Test]
    public void CustomFieldsTab_FileField_ShowsADownloadButtonWithTheFileName()
    {
        var fieldId = Guid.NewGuid();
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = fieldId, CustomFieldLabel = "Lékařský posudek", FieldType = CustomFieldType.File, FileName = "Lékařský posudek.pdf" }
            }
        };
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Vlastní pole")).Click();
        var downloadButton = cut.Find("button[title='Stáhnout soubor']");
        Assert.That(downloadButton.TextContent, Does.Contain("Lékařský posudek.pdf"));
        downloadButton.Click();

        Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/Applications/{TestApplicationId}/custom-fields/{fieldId}/file"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("Lékařský posudek.pdf"));
        Assert.That(_notificationService.SuccessMessages, Does.Contain("Soubor byl stažen."));
    }

    [Test]
    public void CustomFieldsTab_FileFieldWithoutAFile_ShowsADashAndNoDownloadButton()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Lékařský posudek", FieldType = CustomFieldType.File }
            }
        };
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Vlastní pole")).Click();

        Assert.That(cut.Markup, Does.Contain("Lékařský posudek"));
        Assert.That(cut.FindAll("button[title='Stáhnout soubor']"), Is.Empty);
    }

    [Test]
    public void CustomFieldsTab_FileFieldDownloadFails_ShowsTheError()
    {
        _apiClient.CustomFieldsGETResult = new GetApplicationCustomFieldValuesResponse
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>
            {
                new() { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Posudek", FieldType = CustomFieldType.File, FileName = "Posudek.pdf" }
            }
        };
        _fileDownloadService.ShouldThrow = new HttpRequestException("connection refused");
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Vlastní pole")).Click();
        cut.Find("button[title='Stáhnout soubor']").Click();

        Assert.That(_notificationService.SuccessMessages, Does.Not.Contain("Soubor byl stažen."));
        Assert.That(_notificationService.ErrorMessages, Is.Not.Empty);
    }
}
