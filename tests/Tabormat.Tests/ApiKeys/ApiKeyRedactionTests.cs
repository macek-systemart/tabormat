using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Mcp;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.ApiKeys;

/// <summary>What an answer looks like for a key without the sensitive data: the marked properties are gone and named, birth numbers in texts are masked, identifiers stay.</summary>
[TestFixture]
public class ApiKeyRedactionTests
{
    // Fictitious birth number (divisible by 11, the date 3. 5. 2014); without the slash it is also a possible ten-digit variable symbol.
    private const string BirthNumber = "140503/0033";

    private static readonly JsonSerializerOptions Options = ApiKeyRedaction.CreateOptions(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static JsonObject Write(object value) => JsonSerializer.SerializeToNode(value, value.GetType(), Options)!.AsObject();

    private static string[] Hidden(JsonNode node) => [.. node[ApiKeyRedaction.HiddenFieldsProperty]?.AsArray().Select(name => name!.GetValue<string>()) ?? []];

    [Test]
    public void AMarkedProperty_IsLeftOut_AndNamed_AlsoWhenItIsEmpty()
    {
        var child = Write(new GetChildInfoResponse { FirstName = "Anna", BirthNumber = BirthNumber, HealthRestrictions = null });

        Assert.Multiple(() =>
        {
            Assert.That(child["firstName"]!.GetValue<string>(), Is.EqualTo("Anna"));
            Assert.That(child.ContainsKey("birthNumber"), Is.False);
            Assert.That(child.ContainsKey("healthRestrictions"), Is.False);
            Assert.That(Hidden(child), Is.EquivalentTo(new[] { "birthNumber", "healthInsuranceCompany", "healthInsuranceCompanyOther", "healthRestrictions" }));
        });
    }

    [Test]
    public void AnAnswerToAQuestion_IsLeftOut_OnlyWhenTheQuestionIsSensitive()
    {
        var plain = Write(new ApplicationCustomFieldValueItem { CustomFieldLabel = "Tričko", StringValue = "M", IsSensitive = false });
        var sensitive = Write(new ApplicationCustomFieldValueItem { CustomFieldLabel = "Alergie", StringValue = "ořechy", IsSensitive = true });

        Assert.Multiple(() =>
        {
            Assert.That(plain["stringValue"]!.GetValue<string>(), Is.EqualTo("M"));
            Assert.That(plain.ContainsKey(ApiKeyRedaction.HiddenFieldsProperty), Is.False, "nothing was left out");
            Assert.That(sensitive.ToJsonString(), Does.Not.Contain("ořechy"));
            Assert.That(sensitive["customFieldLabel"]!.GetValue<string>(), Is.EqualTo("Alergie"));
            Assert.That(Hidden(sensitive), Does.Contain("stringValue").And.Contain("selectedOptionLabels"));
        });
    }

    [TestCase("birthNumber", true)]
    [TestCase("healthInsurance", true)]
    [TestCase("firstName", false)]
    public void ARequestedCorrection_IsLeftOut_WhenItIsAboutTheBirthNumberOrTheInsurer(string key, bool hidden)
    {
        var field = Write(new ChangeRequestFieldResponse { Key = key, Label = "Pole", CurrentValue = "staré", RequestedValue = "nové" });

        Assert.Multiple(() =>
        {
            Assert.That(field.ContainsKey("requestedValue"), Is.EqualTo(!hidden));
            Assert.That(Hidden(field), Has.Length.EqualTo(hidden ? 2 : 0));
            Assert.That(field.ContainsKey("isSensitive"), Is.False, "the flag is not part of the contract");
        });
    }

    [Test]
    public void ABirthNumberInAText_IsMasked_WhereverTheTextIs()
    {
        var value = new
        {
            Text = $"Máme číslo {BirthNumber}.",
            List = new List<string> { BirthNumber },
            Map = new Dictionary<string, string> { ["key"] = BirthNumber },
            Anything = (object)BirthNumber,
            Nested = new { Subject = BirthNumber },
        };

        var json = JsonSerializer.Serialize(value, Options);

        Assert.That(json, Does.Not.Contain("0033"));
        Assert.That(json.Split(McpText.BirthNumberMask), Has.Length.EqualTo(6));
    }

    /// <summary>A character nobody sees in the middle of the number must not carry it past the mask.</summary>
    [TestCase("\u200B", TestName = "ABirthNumberSplitByAZeroWidthSpace_IsMasked")]
    [TestCase("\u2060", TestName = "ABirthNumberSplitByAWordJoiner_IsMasked")]
    [TestCase("\u00AD", TestName = "ABirthNumberSplitByASoftHyphen_IsMasked")]
    [TestCase("\U000E0001", TestName = "ABirthNumberSplitByATagCharacter_IsMasked")]
    public void ABirthNumberSplitByAnInvisibleCharacter_IsMasked(string invisible)
    {
        var consents = new { Text = $"Máme číslo 1405{invisible}03/00{invisible}33.", List = new List<string> { $"140503{invisible}/0033" } };

        var json = JsonSerializer.Serialize(consents, Options);

        Assert.That(JsonNode.Parse(json)!["text"]!.GetValue<string>(), Is.EqualTo($"Máme číslo {McpText.BirthNumberMask}."));
        Assert.That(JsonNode.Parse(json)!["list"]![0]!.GetValue<string>(), Is.EqualTo(McpText.BirthNumberMask));
    }

    /// <summary>The HTML of an e-mail shows a number that its source splits with a tag or an entity, so the mask would not see it: the HTML does not go out at all.</summary>
    [TestCase("140503<b>/0033</b>")]
    [TestCase("140503&#47;0033")]
    [TestCase("140503&nbsp;/0033")]
    public void TheHtmlOfAnEmail_IsLeftOut(string html)
    {
        var message = Write(new InboxMessageDetailResponse { TextBody = "Dobrý den", SafeHtml = $"<p>{html}</p>" });

        Assert.Multiple(() =>
        {
            Assert.That(message.ToJsonString(), Does.Not.Contain("140503"));
            Assert.That(message["textBody"]!.GetValue<string>(), Is.EqualTo("Dobrý den"));
            Assert.That(Hidden(message), Is.EqualTo(new[] { "safeHtml" }));
        });
    }

    /// <summary>Ten digits of a payment can look like a birth number; a masked symbol or number of an invoice would be an error in somebody's accounting.</summary>
    [Test]
    public void AnIdentifier_StaysAsItIs()
    {
        var digits = BirthNumber.Replace("/", string.Empty);
        Assert.That(McpText.MaskBirthNumbers(digits), Is.EqualTo(McpText.BirthNumberMask), "the test needs digits that would be masked in a text");

        var invoice = Write(new InvoiceDetailResponse { InvoiceNumber = digits, VariableSymbol = digits, FileUrl = $"/files/{digits}", CancelReason = digits });
        var billing = Write(new BillingInfoResponse { BankAccount = "140503/0033", BankAccountIBAN = "CZ65 0800 0000 1920 0014 5399", ICO = digits, DIC = $"CZ{digits}" });

        Assert.Multiple(() =>
        {
            Assert.That(invoice["invoiceNumber"]!.GetValue<string>(), Is.EqualTo(digits));
            Assert.That(invoice["variableSymbol"]!.GetValue<string>(), Is.EqualTo(digits));
            Assert.That(invoice["fileUrl"]!.GetValue<string>(), Is.EqualTo($"/files/{digits}"));
            Assert.That(invoice["cancelReason"]!.GetValue<string>(), Is.EqualTo(McpText.BirthNumberMask));
            Assert.That(billing["bankAccount"]!.GetValue<string>(), Is.EqualTo("140503/0033"));
            Assert.That(billing["dic"]!.GetValue<string>(), Is.EqualTo($"CZ{digits}"));
        });
    }

    [Test]
    public void EveryCondition_OfAMark_IsABooleanPropertyOfItsObject()
    {
        var marked = typeof(SensitiveDataAttribute).Assembly.GetTypes().Where(type => type.GetProperties().Any(property => property.IsDefined(typeof(SensitiveDataAttribute), true))).ToList();

        Assert.That(marked, Is.Not.Empty);
        foreach (var type in marked)
        {
            // Also exercise positional response records, which have no parameterless constructor.
            Assert.DoesNotThrow(() => Write(JsonSerializer.Deserialize("{}", type)!), type.Name);
        }
    }

    [Test]
    public void TheFilter_RedactsAnObject_PassesAFile_AndRefusesWhatItDoesNotKnow()
    {
        var known = Run(new OkObjectResult(new GetConsentsResponse { ParentNote = "x" }), sensitive: false);
        var file = Run(new FileContentResult([1], "application/pdf"), sensitive: false);
        var unknown = Run(new JsonResult(new GetConsentsResponse { ParentNote = "x" }), sensitive: false);
        var withAccess = Run(new JsonResult(new { }), sensitive: true);

        Assert.Multiple(() =>
        {
            Assert.That(((ObjectResult)known).Formatters, Has.Count.EqualTo(1));
            Assert.That(file, Is.InstanceOf<FileContentResult>());
            Assert.That((unknown as ObjectResult)?.StatusCode, Is.EqualTo(500));
            Assert.That(withAccess, Is.InstanceOf<JsonResult>());
        });
    }

    private static IActionResult Run(IActionResult result, bool sensitive)
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ApiKeyAuth.KeyIdClaim, Guid.NewGuid().ToString()), new Claim(ApiKeyAuth.SensitiveDataClaim, sensitive ? bool.TrueString : bool.FalseString)], ApiKeyAuth.Scheme)),
        };
        var context = new ResultExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [], result, new object());
        new ApiKeyRedactionFilter(new ApiKeyRedaction(Microsoft.Extensions.Options.Options.Create(new JsonOptions())), NullLogger<ApiKeyRedactionFilter>.Instance).OnResultExecuting(context);
        return context.Result;
    }
}
