using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What the cleaning of the output (D-114, <see cref="McpText"/>) does to a real <c>tools/call</c> through the SDK, not only to a string in a unit test: a birth number
/// in the free texts that tools hand out (the subject, the preview and the body of a mail, the reason of a rejection and the message asking for more, the answer to an
/// ordinary custom question, the description of an event) is masked, the invisible characters are gone, and both channels of the result, the text a model reads
/// (<c>content</c>) and <c>structuredContent</c>, say so. An identifier marked <c>[McpVerbatim]</c> stays as it is, even when it has the shape of a birth number.
/// </summary>
[TestFixture]
public class McpOutputCleaningTests
{
    // 130812/1001 and 140510/1005 are valid birth numbers; the ten digits without a slash are only taken for one when the checksum holds, and it does for both.
    private const string Slash = "130812/1001";
    private const string Plain = "1405101005";
    private const string ZeroWidth = "\u200B";
    private const string RightToLeft = "\u202E";

    private static readonly string[] BirthNumberForms = [Slash, Slash.Replace("/", string.Empty, StringComparison.Ordinal), "140510/1005", Plain];

    // What the owner of the data typed: the invisible characters sit inside words and in front of a number, one number is split by one.
    private static readonly string Subject = $"Doplnění{ZeroWidth} přihlášky {RightToLeft}{Plain}";
    private static readonly string Body = $"Dobrý{ZeroWidth} den, moje dítě má rodné číslo {Slash}, případně {Plain}.{RightToLeft} Také 13081{ZeroWidth}2/1001.";
    private static readonly string Preview = $"Posílám{ZeroWidth} rodné číslo {Slash}";
    private static readonly string RejectionReason = $"Zamítnuto{ZeroWidth}: číslo {Slash} nesedí";
    private static readonly string CompletionMessage = $"Doplňte{RightToLeft} údaj{ZeroWidth} {Plain}";
    private static readonly string FieldAnswer = $"Hraje{ZeroWidth} fotbal, {Slash}";
    private static readonly string Description = $"Tábor{ZeroWidth} u řeky, kontakt {RightToLeft}{Plain}";

    private sealed record Probe(Actor Actor, string Tool, object Arguments, (string Property, string Expected)[] Texts);

    private McpReadWorld _world = null!;
    private Dictionary<string, Probe> _probes = null!;

    public static IEnumerable<string> ProbeNames =>
    [
        "get_inbox_message", "get_mail_thread", "list_inbox_messages", "get_application of the organizer", "get_application of the parent", "get_application_custom_fields", "get_camp",
    ];

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _world = await McpReadWorld.BuildAsync();
        await _world.WithDbAsync(async db =>
        {
            await db.InboundEmails.Where(e => e.Id == _world.MarkedMailId).ExecuteUpdateAsync(set => set
                .SetProperty(e => e.Subject, Subject).SetProperty(e => e.TextBody, Body).SetProperty(e => e.Preview, Preview));
            await db.Applications.Where(a => a.Id == _world.MarkedApplicationId).ExecuteUpdateAsync(set => set
                .SetProperty(a => a.RejectionReason, RejectionReason).SetProperty(a => a.CompletionMessage, CompletionMessage));
            await db.CustomFieldValues.Where(v => v.ApplicationId == _world.MarkedApplicationId && v.CustomFieldId == _world.OrdinaryFieldId)
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.StringValue, FieldAnswer));
            await db.Camps.Where(c => c.Id == _world.CampId).ExecuteUpdateAsync(set => set.SetProperty(c => c.Description, Description));
            // Identifiers in the shape of a birth number: the number of an invoice with a slash, a variable symbol of ten digits. The invoice of the other application of parent A,
            // because the detail of the marked application lists its invoices and its probes look for a number that is not masked.
            await db.Invoices.Where(i => i.Id == _world.InvoiceId).ExecuteUpdateAsync(set => set
                .SetProperty(i => i.InvoiceNumber, Slash).SetProperty(i => i.VariableSymbol, Plain));
            return 0;
        });

        var applicationId = _world.MarkedApplicationId;
        var mask = McpText.BirthNumberMask;
        _probes = new Dictionary<string, Probe>
        {
            ["get_inbox_message"] = new(Actor.OrganizerA, "get_inbox_message", new { emailId = _world.MarkedMailId, detail = "full" },
            [
                ("untrustedSubject", $"Doplnění přihlášky {mask}"),
                ("untrustedBody", $"Dobrý den, moje dítě má rodné číslo {mask}, případně {mask}."),
                ("untrustedBody", $"Také {mask}."),
            ]),
            ["get_mail_thread"] = new(Actor.OrganizerA, "get_mail_thread", new { threadId = _world.MarkedMailId },
            [
                ("untrustedSubject", $"Doplnění přihlášky {mask}"),
                ("untrustedText", $"Dobrý den, moje dítě má rodné číslo {mask}, případně {mask}."),
                ("untrustedText", $"Také {mask}."),
            ]),
            ["list_inbox_messages"] = new(Actor.OrganizerA, "list_inbox_messages", new { applicationId, detail = "full" },
            [
                ("untrustedSubject", $"Doplnění přihlášky {mask}"),
                ("untrustedPreview", $"Posílám rodné číslo {mask}"),
            ]),
            ["get_application of the organizer"] = new(Actor.OrganizerA, "get_application", new { applicationId, detail = "full" },
            [
                ("rejectionReason", $"Zamítnuto: číslo {mask} nesedí"),
                ("completionMessage", $"Doplňte údaj {mask}"),
            ]),
            ["get_application of the parent"] = new(Actor.ParentA, "get_application", new { applicationId, detail = "full" },
            [
                ("rejectionReason", $"Zamítnuto: číslo {mask} nesedí"),
                ("completionMessage", $"Doplňte údaj {mask}"),
            ]),
            ["get_application_custom_fields"] = new(Actor.OrganizerA, "get_application_custom_fields", new { applicationId },
            [
                ("untrustedText", $"Hraje fotbal, {mask}"),
            ]),
            ["get_camp"] = new(Actor.OrganizerA, "get_camp", new { campId = _world.CampId, detail = "full" },
            [
                ("description", $"Tábor u řeky, kontakt {mask}"),
            ]),
        };
    }

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    /// <summary>The seeded characters written the way JSON escapes them (the wire and the text of a result are escaped unless the serializer was asked not to).</summary>
    private static bool EscapedInvisible(string json) =>
        json.Contains("\\u200b", StringComparison.OrdinalIgnoreCase) || json.Contains("\\u202e", StringComparison.OrdinalIgnoreCase);

    private static bool HasInvisibleCharacter(string text) => text.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format);

    /// <summary>Every string of the node (names of properties included), as the parser decoded it.</summary>
    private static IEnumerable<string> Strings(JsonNode? node)
    {
        switch (node)
        {
            case JsonValue value when value.TryGetValue<string>(out var text):
                yield return text;
                break;
            case JsonObject properties:
                foreach (var (name, child) in properties)
                {
                    yield return name;
                    foreach (var text in Strings(child))
                    {
                        yield return text;
                    }
                }

                break;
            case JsonArray items:
                foreach (var child in items)
                {
                    foreach (var text in Strings(child))
                    {
                        yield return text;
                    }
                }

                break;
        }
    }

    /// <summary>The values of every string property of that name, wherever it is in the node.</summary>
    private static IEnumerable<string> ValuesOf(JsonNode? node, string property)
    {
        switch (node)
        {
            case JsonObject properties:
                foreach (var (name, child) in properties)
                {
                    if (string.Equals(name, property, StringComparison.OrdinalIgnoreCase) && child is JsonValue value && value.TryGetValue<string>(out var text))
                    {
                        yield return text;
                    }

                    foreach (var nested in ValuesOf(child, property))
                    {
                        yield return nested;
                    }
                }

                break;
            case JsonArray items:
                foreach (var child in items)
                {
                    foreach (var nested in ValuesOf(child, property))
                    {
                        yield return nested;
                    }
                }

                break;
        }
    }

    /// <summary>The two channels of a tool result: <c>structuredContent</c> and the JSON a model reads in the text block of <c>content</c>.</summary>
    private static Dictionary<string, (JsonNode Node, string RawText)> Channels(RawMcp.Reply reply)
    {
        var structured = McpReadWorld.StructuredOf(reply);
        Assert.That(structured, Is.Not.Null, "the tool has a structured answer: " + reply.Body);
        var blocks = reply.Json()!["result"]!["content"]!.AsArray().Select(block => block!["text"]!.GetValue<string>()).ToList();
        Assert.That(blocks, Is.Not.Empty, "the result has a text a model reads");
        var text = string.Concat(blocks);
        return new Dictionary<string, (JsonNode, string)>
        {
            ["structuredContent"] = (structured!, structured!.ToJsonString()),
            ["content"] = (JsonNode.Parse(text)!, text),
        };
    }

    [Test]
    public async Task TheSeededTexts_AreReallyStored_WithTheNumbersAndTheInvisibleCharacters()
    {
        var stored = await _world.WithDbAsync(async db => new[]
        {
            await db.InboundEmails.Where(e => e.Id == _world.MarkedMailId).Select(e => e.Subject + "\n" + e.TextBody + "\n" + e.Preview).SingleAsync(),
            await db.Applications.Where(a => a.Id == _world.MarkedApplicationId).Select(a => a.RejectionReason + "\n" + a.CompletionMessage).SingleAsync(),
            await db.CustomFieldValues.Where(v => v.ApplicationId == _world.MarkedApplicationId && v.CustomFieldId == _world.OrdinaryFieldId).Select(v => v.StringValue!).SingleAsync(),
            await db.Camps.Where(c => c.Id == _world.CampId).Select(c => c.Description!).SingleAsync(),
        });

        foreach (var text in stored)
        {
            Assert.That(HasInvisibleCharacter(text), Is.True, "an invisible character is stored in: " + text);
            Assert.That(BirthNumberForms.Any(form => text.Contains(form, StringComparison.Ordinal)), Is.True, "a birth number is stored in: " + text);
        }

        foreach (var part in new[] { ZeroWidth, RightToLeft, Slash, Plain, $"13081{ZeroWidth}2/1001" })
        {
            Assert.That(stored[0].Contains(part, StringComparison.Ordinal), Is.True, $"the mail holds {part} (a number split by an invisible character is the last one)");
        }
    }

    [TestCaseSource(nameof(ProbeNames))]
    public async Task ATextTypedByAPerson_ComesOutMasked_AndWithoutInvisibleCharacters_InBothChannelsOfTheResult(string name)
    {
        var probe = _probes[name];

        var reply = await _world.CallAsync(probe.Actor, probe.Tool, probe.Arguments);

        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        Assert.That(EscapedInvisible(reply.Body), Is.False, "not on the wire either: " + name);
        foreach (var (channel, (node, rawText)) in Channels(reply))
        {
            var strings = Strings(node).ToList();
            var all = string.Join("\n", strings);

            Assert.That(all.Contains(McpText.BirthNumberMask, StringComparison.Ordinal), Is.True, $"{name}, {channel}: the number is masked: {all}");
            foreach (var form in BirthNumberForms)
            {
                Assert.That(strings.Where(text => text.Contains(form, StringComparison.Ordinal)), Is.Empty, $"{name}, {channel}: {form} is not in the result");
                Assert.That(rawText.Contains(form, StringComparison.Ordinal), Is.False, $"{name}, {channel}: {form} is not in the text of the result");
            }

            Assert.That(strings.Where(HasInvisibleCharacter), Is.Empty, $"{name}, {channel}: no invisible character in any string");
            // Ordinal on purpose: a comparison that follows the culture takes an invisible character for nothing and finds it everywhere.
            Assert.That(all.Contains(ZeroWidth, StringComparison.Ordinal) || all.Contains(RightToLeft, StringComparison.Ordinal), Is.False,
                $"{name}, {channel}: the characters that were seeded are gone");
            Assert.That(EscapedInvisible(rawText), Is.False, $"{name}, {channel}: not in the escaped text either");

            foreach (var (property, expected) in probe.Texts)
            {
                Assert.That(ValuesOf(node, property).Any(value => value.Contains(expected, StringComparison.Ordinal)), Is.True,
                    $"{name}, {channel}: {property} holds \"{expected}\" (what the property holds: {string.Join(" | ", ValuesOf(node, property))})");
            }
        }
    }

    [Test]
    public async Task AnIdentifierInTheShapeOfABirthNumber_IsLeftAsItIs_InBothChannels()
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "get_invoice", new { invoiceId = _world.InvoiceId, detail = "full" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        foreach (var (channel, (node, _)) in Channels(reply))
        {
            Assert.That(ValuesOf(node, "invoiceNumber"), Is.EqualTo(new[] { Slash }), $"{channel}: the number of the invoice is not masked");
            Assert.That(ValuesOf(node, "variableSymbol"), Is.EqualTo(new[] { Plain }), $"{channel}: the variable symbol is not masked");
            Assert.That(Strings(node).Any(text => text.Contains(McpText.BirthNumberMask, StringComparison.Ordinal)), Is.False, $"{channel}: nothing else of the invoice looks like a number to hide");
        }
    }
}
