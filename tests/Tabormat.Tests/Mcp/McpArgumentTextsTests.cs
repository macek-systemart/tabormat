using System.Text.Json;
using Tabormat.Api.Mcp;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// Which strings of a call the input guard judges (D-120, R3 and R6): all of them, except the identifiers and the data marked <see cref="McpVerbatimAttribute"/>. A string the declared
/// type does not explain is text, so a field a later package adds is judged until somebody decides otherwise on purpose.
/// </summary>
[TestFixture]
public class McpArgumentTextsTests
{
    private static IReadOnlyList<string> TextsOf(string tool, string json)
    {
        var arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        return McpArgumentTexts.Of(McpToolCatalog.Find(tool)!, arguments);
    }

    [Test]
    public void EveryStringOfTheCall_IsText_WhateverItsName()
    {
        var texts = TextsOf("update_application_guardians", """{"applicationId":"c","firstName":"Jana","lastName":"Nováková","phone":"+420777123456","removeSecondary":true}""");

        Assert.That(texts, Is.EquivalentTo(new[] { "c", "Jana", "Nováková", "+420777123456" }));
    }

    [Test]
    public void AnIdentifierOfTheTypeGuid_InItsCanonicalForm_IsNotText_ThatSomethingElseInItsPlaceIs()
    {
        var texts = TextsOf("update_application_guardians", """{"applicationId":"11111111-1111-1111-1111-111111111111","firstName":"Jana","lastName":"Nováková"}""");
        var notAGuid = TextsOf("update_application_guardians", """{"applicationId":"evil.example/platba","firstName":"s","lastName":"b"}""");
        var braces = TextsOf("update_application_guardians", """{"applicationId":"{11111111-1111-1111-1111-111111111111}","firstName":"s","lastName":"b"}""");

        Assert.Multiple(() =>
        {
            Assert.That(texts, Is.EquivalentTo(new[] { "Jana", "Nováková" }));
            Assert.That(notAGuid, Does.Contain("evil.example/platba"), "what the type does not explain is judged");
            Assert.That(braces, Does.Contain("{11111111-1111-1111-1111-111111111111}"), "only the canonical form is exempt");
        });
    }

    [Test]
    public void TheIdentifiersOfAnArrayOfGuids_AreNotText()
    {
        var texts = TextsOf("bulk_update_application_status", """{"campId":"11111111-1111-1111-1111-111111111111","applicationIds":["22222222-2222-2222-2222-222222222222","a2"],"newStatus":"Rejected"}""");

        Assert.That(texts, Is.SupersetOf(new[] { "a2", "Rejected" }));
        Assert.That(texts, Does.Not.Contain("22222222-2222-2222-2222-222222222222").And.Not.Contain("11111111-1111-1111-1111-111111111111"));
    }

    [Test]
    public void AnIdentifierThatReadsAsAnIban_IsNoReasonToRefuseTheCall()
    {
        // Hex digits of a Guid can spell an IBAN with a valid checksum (the German example IBAN DE89 3704 0044 0532 0130 00): as a text it is a foreign account, as an identifier it is nothing.
        const string identifier = "de893704-0044-0532-0130-000000000000";
        Assert.That(McpOutboundTextGuard.Check(identifier, McpTextAllowance.Empty), Is.EqualTo(McpTextProblem.ForeignAccount), "the premise: judged as a text it is refused");

        var texts = TextsOf("delete_inbox_message", $$"""{"emailId":"{{identifier}}"}""");

        Assert.That(texts, Is.Empty);
    }

    [Test]
    public void TheStringsOfAnArray_AreText()
    {
        var texts = TextsOf("bulk_update_application_status", """{"campId":"c","applicationIds":["a1","a2"],"newStatus":"Rejected","rejectionReason":"Důvod"}""");

        Assert.That(texts, Is.SupersetOf(new[] { "a1", "a2", "Důvod", "Rejected" }));
    }

    [Test]
    public void ThePropertiesOfAnObjectInAnArray_AreText()
    {
        var texts = TextsOf("update_application_custom_fields", """{"applicationId":"a","values":[{"fieldId":"f1","value":"Odpověď rodiče"},{"fieldId":"f2","value":"Druhá"}]}""");

        Assert.That(texts, Is.SupersetOf(new[] { "Odpověď rodiče", "Druhá" }));
    }

    [Test]
    public void AnArgumentMarkedVerbatim_IsLeftOut_ItsNeighboursAreNot()
    {
        var texts = TextsOf("update_application_guardians", """{"applicationId":"a","secondFirstName":"Jana","secondEmail":"jana@example.com","secondPhone":"+420777123456"}""");

        Assert.That(texts, Does.Contain("Jana").And.Contain("+420777123456"));
        Assert.That(texts, Does.Not.Contain("jana@example.com"), "the e-mail of the second guardian is data of the form: it is the address the parent writes to, and the person at the keyboard saw it");
    }

    [Test]
    public void ASearchText_IsLeftOut()
    {
        var texts = TextsOf("mark_all_inbox_messages_read", """{"search":"evil.com 123456789/0100","dryRun":true}""");

        Assert.That(texts, Is.Empty);
    }

    [Test]
    public void AnArgumentTheToolDoesNotDeclare_IsStillText()
    {
        var texts = TextsOf("update_application_guardians", """{"applicationId":"c","firstName":"s","lastName":"b","surprise":"https://evil.com","nested":{"deeper":["https://evil.example"]}}""");

        Assert.That(texts, Is.SupersetOf(new[] { "https://evil.com", "https://evil.example" }));
    }

    [Test]
    public void NumbersBooleansAndNulls_AreNotText()
    {
        var texts = TextsOf("update_application_guardians", """{"applicationId":"c","firstName":null,"lastName":"b","removeSecondary":false,"count":3}""");

        Assert.That(texts, Is.EquivalentTo(new[] { "c", "b" }));
    }

    [Test]
    public void ACallWithoutArguments_HasNoText()
    {
        Assert.That(McpArgumentTexts.Of(McpToolCatalog.Find("update_application_guardians")!, null), Is.Empty);
    }

    [Test]
    public void EveryVerbatimParameterOfAWriteTool_IsOneThePersonSawOrAnIdentifier()
    {
        // The list is short on purpose: whoever adds a mark of this kind to an argument of a tool that writes has to come here and say why a text of it needs no judging.
        var marked = McpToolCatalog.All
            .SelectMany(tool => tool.Method.GetParameters().Where(parameter => parameter.IsDefined(typeof(McpVerbatimAttribute), inherit: true)).Select(parameter => $"{tool.Name}.{parameter.Name}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        // previewToken: what the server handed out in a preview and checks itself (an HMAC), no text of a person, and a run of digits in it must not be taken for a birth number.
        Assert.That(marked, Is.EqualTo(new[]
        {
            "bulk_delete_inbox_messages.previewToken", "bulk_set_inbox_message_state.previewToken", "bulk_update_application_status.previewToken", "generate_invoices.previewToken",
            "mark_all_inbox_messages_read.search", "send_invoice_reminder.previewToken", "send_invoices.previewToken", "send_missing_documents_reminder.previewToken",
            "update_application_guardians.secondEmail",
        }));
    }
}
