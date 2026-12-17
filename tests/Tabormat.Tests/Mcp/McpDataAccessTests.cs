using System.Text.Json;
using ModelContextProtocol.Protocol;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The two states of "Povolit AI přístup ke všem údajům" in one result of a tool: without it the properties marked <see cref="McpSensitiveAttribute"/> are not in the JSON at all and a birth number in a
/// text is masked, with it both are there as they were typed. The invisible characters go in both. The state belongs to the running call and is off outside one.
/// </summary>
[TestFixture]
public class McpDataAccessTests
{
    private const string BirthNumber = "800512/0002";
    private const string ZeroWidth = "\u200B";

    private static ChildProfile Child() => ApplicationTools.Map(Guid.NewGuid(), new GetChildInfoResponse
    {
        FirstName = "Petr" + ZeroWidth, LastName = "Vzorový " + BirthNumber, BirthNumber = BirthNumber, HealthInsuranceCompanyOther = "Zahraniční pojišťovna", HealthRestrictions = "Alergie na pyl, " + BirthNumber,
    });

    private static string TextOf(CallToolResult result) => ((TextContentBlock)result.Content[0]).Text;

    private static JsonElement Json<T>(T value) => McpToolResult.Ok(value).StructuredContent!.Value;

    [Test]
    public void OutsideACall_AndWithoutTheAccess_TheSensitivePropertiesAreNotInTheAnswer_AndABirthNumberInATextIsMasked()
    {
        Assert.That(McpDataAccess.AllowsSensitive, Is.False);
        var result = McpToolResult.Ok(Child());
        var json = result.StructuredContent!.Value;

        Assert.Multiple(() =>
        {
            Assert.That(json.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[]
            {
                "applicationId", "firstName", "lastName", "dateOfBirth", "age", "gender", "nationality", "hasHealthNote",
            }), "exactly the answer from before the switch existed: not even the names of the sensitive properties");
            Assert.That(json.GetProperty("lastName").GetString(), Is.EqualTo("Vzorový " + McpText.BirthNumberMask));
            Assert.That(json.GetProperty("hasHealthNote").GetBoolean(), Is.True);
            Assert.That(TextOf(result), Does.Not.Contain(BirthNumber).And.Not.Contain("Alergie").And.Not.Contain("pojišťovna"));
        });
    }

    [Test]
    public void WithTheAccess_TheSensitivePropertiesAreThere_TextsAreNotMasked_AndInvisibleCharactersAreStillGone()
    {
        using var access = McpDataAccess.Open(true);
        var result = McpToolResult.Ok(Child());
        var json = result.StructuredContent!.Value;

        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("birthNumber").GetString(), Is.EqualTo(BirthNumber));
            Assert.That(json.GetProperty("healthInsuranceCompany").GetString(), Is.EqualTo("Zahraniční pojišťovna"));
            Assert.That(json.GetProperty("untrustedHealthRestrictions").GetString(), Is.EqualTo("Alergie na pyl, " + BirthNumber));
            Assert.That(json.GetProperty("lastName").GetString(), Is.EqualTo("Vzorový " + BirthNumber));
            Assert.That(json.GetProperty("firstName").GetString(), Is.EqualTo("Petr"), "an invisible character is no data of anybody, and instructions hide in them");
            Assert.That(TextOf(result), Is.EqualTo(json.GetRawText()));
        });
    }

    [Test]
    public void WithTheAccess_AValueNobodyFilledIn_IsNull_SoTheModelSeesThatThereIsNone()
    {
        using var access = McpDataAccess.Open(true);

        Assert.That(Json(new GuardianContact("Jana", "Vzorová", Relationship.Mother, null, null)).GetProperty("address").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AnIdentifierMarkedVerbatim_IsWrittenAsItIs_InBothStates(bool allowed)
    {
        using var access = McpDataAccess.Open(allowed);

        Assert.That(Json(new InvoiceBrief(Guid.NewGuid(), BirthNumber, InvoiceStatus.Sent, 100m, 0m, 100m, "CZK", new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), null))
            .GetProperty("invoiceNumber").GetString(), Is.EqualTo(BirthNumber));
    }

    [Test]
    public void AnAnswerToASensitiveQuestion_IsHiddenWithoutTheAccess_AndThereWithIt()
    {
        var answer = new ApplicationCustomFieldValueItem { CustomFieldId = Guid.NewGuid(), CustomFieldLabel = "Léky", FieldType = CustomFieldType.ShortText, IsSensitive = true, StringValue = "Sirup ráno" };

        var hidden = ApplicationTools.Map(answer);
        CustomFieldValueView shown;
        using (McpDataAccess.Open(true))
        {
            shown = ApplicationTools.Map(answer);
        }

        Assert.Multiple(() =>
        {
            Assert.That((hidden.Hidden, hidden.UntrustedText), Is.EqualTo((true, (string?)null)));
            Assert.That((shown.Hidden, shown.UntrustedText), Is.EqualTo((false, (string?)"Sirup ráno")));
        });
    }

    [Test]
    public async Task TheState_FlowsIntoTheCall_AndEndsWithIt()
    {
        using (McpDataAccess.Open(true))
        {
            Assert.That(await Task.Run(() => McpDataAccess.AllowsSensitive), Is.True);
        }

        Assert.That(McpDataAccess.AllowsSensitive, Is.False);
    }
}
