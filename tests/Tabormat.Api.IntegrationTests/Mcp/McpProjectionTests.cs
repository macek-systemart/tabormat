using System.Text.Json;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The projections the tools make of what the services return (D-113, D-114): what an AI client is shown of a child, of the answer to a sensitive question and of a
/// mail, tested on the functions themselves, with no database, so every type of field and every edge of a text is a case.
/// </summary>
[TestFixture]
public class McpProjectionTests
{
    private const string Secret = "TAJNE-HODNOTA-4711";

    private static ApplicationCustomFieldValueItem Item(CustomFieldType type, bool sensitive) => new()
    {
        CustomFieldId = Guid.NewGuid(),
        CustomFieldLabel = "Otázka",
        FieldType = type,
        IsSensitive = sensitive,
        StringValue = Secret,
        NumberValue = 4711m,
        DateValue = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        BoolValue = true,
        FileName = Secret + ".pdf",
        MultiSelectValues = [Secret],
        SelectedOptionLabels = [Secret],
    };

    // --- the answer to a custom question ----------------------------------------------------------------------------------------

    [TestCaseSource(nameof(EveryFieldType))]
    public void ASensitiveField_OfEveryType_IsHidden_AndEveryValueIsNull(CustomFieldType type)
    {
        var item = Item(type, sensitive: true);

        var view = ApplicationTools.Map(item);

        Assert.Multiple(() =>
        {
            Assert.That(view.Hidden, Is.True, type.ToString());
            Assert.That(view.CustomFieldId, Is.EqualTo(item.CustomFieldId));
            Assert.That(view.Label, Is.EqualTo("Otázka"), "what was asked stays, so the user knows what is hidden");
            Assert.That(view.FieldType, Is.EqualTo(type));
            Assert.That(view.UntrustedText, Is.Null);
            Assert.That(view.Number, Is.Null);
            Assert.That(view.Date, Is.Null);
            Assert.That(view.Checked, Is.Null);
            Assert.That(view.SelectedOptions, Is.Null);
            Assert.That(view.UntrustedFileName, Is.Null);
            Assert.That(JsonSerializer.Serialize(view, McpToolResult.Options), Does.Not.Contain(Secret), "not a trace of the value in the serialized answer");
        });
    }

    [TestCaseSource(nameof(EveryFieldType))]
    public void AnOrdinaryField_OfEveryType_IsPassedOnWithItsValues(CustomFieldType type)
    {
        var view = ApplicationTools.Map(Item(type, sensitive: false));

        Assert.Multiple(() =>
        {
            Assert.That(view.Hidden, Is.False, type.ToString());
            Assert.That(view.UntrustedText, Is.EqualTo(Secret));
            Assert.That(view.Number, Is.EqualTo(4711m));
            Assert.That(view.Checked, Is.True);
            Assert.That(view.UntrustedFileName, Is.EqualTo(Secret + ".pdf"));
            Assert.That(view.SelectedOptions, Is.EqualTo(new[] { Secret }), "the labels of the options, what a person reads");
        });
    }

    public static IEnumerable<CustomFieldType> EveryFieldType => Enum.GetValues<CustomFieldType>();

    [Test]
    public void ASelectField_WithoutLabels_FallsBackToTheStoredValues()
    {
        var item = Item(CustomFieldType.MultiSelect, sensitive: false);
        item.SelectedOptionLabels = null;
        item.MultiSelectValues = ["a", "b"];

        Assert.That(ApplicationTools.Map(item).SelectedOptions, Is.EqualTo(new[] { "a", "b" }));
    }

    // --- the child --------------------------------------------------------------------------------------------------------------

    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("\t \n", false)]
    [TestCase("ořechy", true)]
    [TestCase("ne", true)]
    [TestCase("žádné", true)]
    [TestCase("-", true)]
    public void HasHealthNote_SaysOnlyThatTheFieldIsFilledIn_NotWhatItSays(string? text, bool expected)
    {
        var profile = ApplicationTools.Map(Guid.NewGuid(), new GetChildInfoResponse { FirstName = "Eva", HealthRestrictions = text });

        Assert.That(profile.HasHealthNote, Is.EqualTo(expected));
    }

    [Test]
    public void TheChild_NeverCarriesTheBirthNumberTheInsurerOrTheHealthText()
    {
        var child = new GetChildInfoResponse
        {
            FirstName = "Eva", LastName = "Nová", BirthNumber = "130812/1001", HealthInsuranceCompanyOther = Secret + "-POJISTOVNA", HealthRestrictions = Secret + "-ZDRAVI",
            HealthInsuranceCompany = new HealthInsuranceCompanyInfo { Id = Guid.NewGuid(), Code = "111", Name = Secret + "-KOD" },
        };

        var json = JsonSerializer.Serialize(ApplicationTools.Map(Guid.NewGuid(), child), McpToolResult.Options);

        Assert.That(json, Does.Not.Contain(Secret).And.Not.Contain("130812").And.Not.Contain("1308121001"));
        Assert.That(json, Does.Contain("Eva").And.Contain("hasHealthNote"));
    }

    // --- the mail ---------------------------------------------------------------------------------------------------------------

    private static InboxListItemResponse ListItem(string preview) => new()
    {
        Id = Guid.NewGuid(), FromAddress = "jana@example.test", FromName = "Jana", Subject = "Dotaz", Preview = preview, ReceivedAt = DateTime.UtcNow,
    };

    [Test]
    public void ThePreviewOfAMailInTheList_IsOnlyInTheFullSize_AndIsCut()
    {
        var item = ListItem(new string('x', 500));

        var concise = InboxTools.Map(item, full: false);
        var full = InboxTools.Map(item, full: true);

        Assert.That(concise.UntrustedPreview, Is.Null, "the concise list holds no text of the mail");
        Assert.That(full.UntrustedPreview, Has.Length.EqualTo(301), "300 characters and the mark of the cut");
        Assert.That(full.UntrustedPreview, Does.EndWith("…"));
    }

    [Test]
    public void AShortPreview_IsNotCut()
    {
        Assert.That(InboxTools.Map(ListItem("krátký text"), full: true).UntrustedPreview, Is.EqualTo("krátký text"));
    }

    private static InboxMessageDetailResponse Detail(string text, string? html = null, string replyBody = "odpověď") => new()
    {
        Id = Guid.NewGuid(), FromAddress = "jana@example.test", FromName = "Jana", To = "tabor@poradatel.example.test", Cc = "", Subject = "Dotaz", ReceivedAt = DateTime.UtcNow,
        TextBody = text, SafeHtml = html,
        Replies = [new InboxSentReplyResponse { Id = Guid.NewGuid(), SentAt = DateTime.UtcNow, Recipient = "jana@example.test", Subject = "Re", Body = replyBody }],
    };

    [Test]
    public void TheBodyOfAMail_IsCutAtTheLimitOfTheSize_AndSaysSo()
    {
        var detail = Detail(new string('a', 30_000));

        var concise = InboxTools.Map(detail, full: false);
        var full = InboxTools.Map(detail, full: true);

        Assert.That(concise.BodyTruncated, Is.True);
        Assert.That(concise.UntrustedBody, Has.Length.EqualTo(4_001));
        Assert.That(full.BodyTruncated, Is.True);
        Assert.That(full.UntrustedBody, Has.Length.EqualTo(20_001));
    }

    [Test]
    public void AShortBody_IsNotMarkedAsCut()
    {
        var view = InboxTools.Map(Detail("Dobrý den."), full: false);

        Assert.That(view.BodyTruncated, Is.False);
        Assert.That(view.UntrustedBody, Is.EqualTo("Dobrý den."));
    }

    [Test]
    public void AMailWithoutATextPart_GivesTheTextOfItsHtml_WithoutTheTagsAndTheScripts()
    {
        var view = InboxTools.Map(Detail(string.Empty, "<p>Dobrý <b>den</b></p><script>alert('x')</script><style>p{}</style>"), full: false);

        Assert.That(view.UntrustedBody, Is.EqualTo("Dobrý den"));
    }

    [Test]
    public void TheBodyOfASentAnswer_IsOnlyInTheFullSize_AndCut()
    {
        var detail = Detail("text", replyBody: new string('r', 9_000));

        var concise = InboxTools.Map(detail, full: false);
        var full = InboxTools.Map(detail, full: true);

        Assert.That(concise.Replies.Single().UntrustedBody, Is.Null);
        Assert.That(full.Replies.Single().UntrustedBody, Has.Length.EqualTo(4_001), "an answer may quote the mail it answers, so it is cut like the mail");
    }

    [Test]
    public void TheMailView_CarriesTheNoticeAndNoHtml()
    {
        var json = JsonSerializer.Serialize(InboxTools.Map(Detail("text", "<p>SECRET-HTML-4711</p>"), full: true), McpToolResult.Options);

        Assert.That(json, Does.Contain("notice"));
        Assert.That(json, Does.Not.Contain("SECRET-HTML-4711").And.Not.Contain("<p>"));
    }
}
