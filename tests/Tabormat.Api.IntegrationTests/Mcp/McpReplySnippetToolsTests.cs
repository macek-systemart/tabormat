using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.Mcp;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The tools that keep the quick replies of an organizer (D-125): a text an assistant wrote is marked, a partial change keeps what it leaves out, a character the organizer could not see is refused
/// before it is saved, the replies of another organizer are out of reach, and nothing any of these tools does queues an e-mail for a family.
/// </summary>
[TestFixture]
public class McpReplySnippetToolsTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "1000",
        ["Mcp:WritePermitLimit"] = "1000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private static string Marker() => "MARKER" + Guid.NewGuid().ToString("N")[..10];

    private Task<OrganizerReplySnippet?> RowAsync(Guid id) => _world.WithDbAsync(db => db.OrganizerReplySnippets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id));

    private Task<int> CountNamedAsync(string marker) => _world.WithDbAsync(db => db.OrganizerReplySnippets.CountAsync(s => s.Name.Contains(marker) || s.Body.Contains(marker)));

    private async Task<Guid> CreateAsync(string name, string body)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "create_reply_snippet", new { name, body });
        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.TextOf(reply));
        return McpReadWorld.StructuredOf(reply)!["id"]!.GetValue<Guid>();
    }

    [Test]
    public async Task ACreatedReply_IsMarkedAsWrittenByAnAssistant_AndTheListSaysSo()
    {
        var marker = Marker();
        var id = await CreateAsync($"Co chybí {marker}", "Dobrý den, {{guardianName}}, chybí: {{missingItems}}");

        var row = await RowAsync(id);
        var list = await _world.CallAsync(Actor.OrganizerA, "list_reply_snippets");
        var listed = McpReadWorld.StructuredOf(list)!["snippets"]!.AsArray().Single(s => s!["id"]!.GetValue<Guid>() == id)!;

        Assert.Multiple(() =>
        {
            Assert.That(row!.AiClientName, Is.Not.Null.And.Not.Empty, "the text is not the organizer's own until he has read it");
            Assert.That(row.OrganizerId, Is.EqualTo(_world.OrganizerAId));
            Assert.That(listed["writtenByAiAssistant"]!.GetValue<bool>(), Is.True);
        });
    }

    private static IEnumerable<string> WarningCodesOf(JsonNode? node) => node?["warnings"]?.AsArray().Select(w => w!["code"]!.GetValue<string>()) ?? [];

    // C3 of the independent review of W7: the organizer reads a quick reply when he inserts it, but the card of the replies and the insertion must tell him what the same text would be warned of in a draft.
    [Test]
    public async Task AReplyOfAnAssistant_ThatNamesAForeignAccountOrAddress_IsSavedWithTheWarningsTheOrganizerReads()
    {
        var marker = Marker();
        var created = await _world.CallAsync(Actor.OrganizerA, "create_reply_snippet",
            new { name = $"Platba {marker}", body = "Doplatek posílejte na účet 987654321/0100, potvrzení na https://platby-tabor.example.org/x" });
        Assert.That(McpReadWorld.IsError(created), Is.False, McpReadWorld.TextOf(created));
        var view = McpReadWorld.StructuredOf(created)!;
        var id = view["id"]!.GetValue<Guid>();

        var organizer = _world.SessionOf(Actor.OrganizerA).Client;
        var list = (await organizer.GetFromJsonAsync<JsonNode>($"/api/Organizers/{_world.OrganizerAId}/reply-snippets"))!;
        var listed = list["items"]!.AsArray().Single(i => i!["id"]!.GetValue<Guid>() == id);
        var listedByTool = McpReadWorld.StructuredOf(await _world.CallAsync(Actor.OrganizerA, "list_reply_snippets"))!["snippets"]!.AsArray().Single(i => i!["id"]!.GetValue<Guid>() == id);

        Assert.Multiple(() =>
        {
            Assert.That(WarningCodesOf(view), Is.EquivalentTo(new[] { "foreign_account", "foreign_link" }), "the tool tells the assistant, who tells the organizer");
            Assert.That(WarningCodesOf(listed), Is.EquivalentTo(new[] { "foreign_account", "foreign_link" }), "the card of the replies shows them");
            Assert.That(WarningCodesOf(listedByTool), Is.EquivalentTo(new[] { "foreign_account", "foreign_link" }));
        });
    }

    [Test]
    public async Task ATextThatAPersonSaves_HasNoMarkAndNoWarning_AsTheOrganizerOwnsIt()
    {
        var marker = Marker();
        var id = await CreateAsync($"Platba {marker}", "Doplatek posílejte na účet 987654321/0100");
        var organizer = _world.SessionOf(Actor.OrganizerA).Client;

        var saved = await organizer.PutAsJsonAsync($"/api/Organizers/{_world.OrganizerAId}/reply-snippets/{id}",
            new SaveReplySnippetRequest { Name = $"Platba {marker}", Body = "Doplatek posílejte na účet 987654321/0100" });
        var json = (await saved.Content.ReadFromJsonAsync<JsonNode>())!;

        Assert.Multiple(() =>
        {
            Assert.That(saved.IsSuccessStatusCode, Is.True);
            Assert.That(json["aiClientName"], Is.Null, "a person read it and saved it");
            Assert.That(WarningCodesOf(json), Is.Empty);
        });
    }

    [Test]
    public async Task APartialUpdate_KeepsWhatItLeavesOut_AndMarksTheReply()
    {
        var marker = Marker();
        var id = await CreateAsync($"Jméno {marker}", "Původní text");
        await _world.WithDbAsync(async db =>
        {
            var row = await db.OrganizerReplySnippets.SingleAsync(s => s.Id == id);
            row.AiClientName = null;
            return await db.SaveChangesAsync();
        });

        var onlyBody = await _world.CallAsync(Actor.OrganizerA, "update_reply_snippet", new { snippetId = id, body = "Nový text" });
        var afterBody = await RowAsync(id);
        var onlyName = await _world.CallAsync(Actor.OrganizerA, "update_reply_snippet", new { snippetId = id, name = $"Nové jméno {marker}" });
        var afterName = await RowAsync(id);

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(onlyBody), Is.False, McpReadWorld.TextOf(onlyBody));
            Assert.That(afterBody!.Name, Is.EqualTo($"Jméno {marker}"), "the name was left out, so it stays");
            Assert.That(afterBody.Body, Is.EqualTo("Nový text"));
            Assert.That(afterBody.AiClientName, Is.Not.Null.And.Not.Empty, "an assistant changed the text of a reply the organizer had written");
            Assert.That(McpReadWorld.IsError(onlyName), Is.False, McpReadWorld.TextOf(onlyName));
            Assert.That(afterName!.Name, Is.EqualTo($"Nové jméno {marker}"));
            Assert.That(afterName.Body, Is.EqualTo("Nový text"), "the text was left out, so it stays");
        });
    }

    [Test]
    public async Task AHiddenCharacter_InTheNameOrTheText_IsRefused_AndNothingIsSaved()
    {
        var marker = Marker();
        var id = await CreateAsync($"Jméno {marker}", "Původní text");
        var hidden = new[] { "‮", "​", "⁦" };

        var results = new List<(string Case, bool Refused, string Text)>();
        foreach (var character in hidden)
        {
            var createdBody = await _world.CallAsync(Actor.OrganizerA, "create_reply_snippet", new { name = $"Nové {marker}", body = $"Text{character}konec {marker}" });
            var createdName = await _world.CallAsync(Actor.OrganizerA, "create_reply_snippet", new { name = $"Ná{character}zev {marker}", body = "Text" });
            var updatedBody = await _world.CallAsync(Actor.OrganizerA, "update_reply_snippet", new { snippetId = id, body = $"Text{character}konec" });
            var updatedName = await _world.CallAsync(Actor.OrganizerA, "update_reply_snippet", new { snippetId = id, name = $"Ná{character}zev" });
            results.Add(("create body", McpReadWorld.IsError(createdBody), McpReadWorld.TextOf(createdBody)));
            results.Add(("create name", McpReadWorld.IsError(createdName), McpReadWorld.TextOf(createdName)));
            results.Add(("update body", McpReadWorld.IsError(updatedBody), McpReadWorld.TextOf(updatedBody)));
            results.Add(("update name", McpReadWorld.IsError(updatedName), McpReadWorld.TextOf(updatedName)));
        }

        var row = await RowAsync(id);
        Assert.Multiple(async () =>
        {
            Assert.That(results.Where(r => !r.Refused).Select(r => r.Case), Is.Empty, "every one of them is refused");
            Assert.That(results.Select(r => r.Text).Distinct(), Is.EqualTo(new[] { McpOutboundTextGuard.HiddenCharacterText }));
            Assert.That(row!.Name, Is.EqualTo($"Jméno {marker}"), "a refused update changed nothing");
            Assert.That(row.Body, Is.EqualTo("Původní text"));
            Assert.That(await CountNamedAsync(marker), Is.EqualTo(1), "a refused create saved nothing: only the reply of the start is there");
        });
    }

    [Test]
    public async Task ALineBreakAndATab_AreNoHiddenCharacter_AWholeLetterCanBeSaved()
    {
        var marker = Marker();

        var id = await CreateAsync($"Dopis {marker}", "Dobrý den,\r\n\r\n\tchybí: {{missingItems}}\n\nDěkujeme");

        Assert.That((await RowAsync(id))!.Body, Does.Contain("{{missingItems}}"));
    }

    [Test]
    public async Task TheRepliesOfAnotherOrganizer_AreOutOfReach_ForTheListTheChangeAndTheDeletion()
    {
        var marker = Marker();
        var id = await CreateAsync($"Moje {marker}", "Text");

        var listOfB = await _world.CallAsync(Actor.OrganizerB, "list_reply_snippets");
        var updateByB = await _world.CallAsync(Actor.OrganizerB, "update_reply_snippet", new { snippetId = id, body = "Cizí text" });
        var deleteByB = await _world.CallAsync(Actor.OrganizerB, "delete_reply_snippet", new { snippetId = id });

        var row = await RowAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.StructuredOf(listOfB)!["snippets"]!.AsArray().Select(s => s!["id"]!.GetValue<Guid>()), Does.Not.Contain(id));
            Assert.That(McpReadWorld.IsError(updateByB), Is.True);
            Assert.That(McpReadWorld.IsError(deleteByB), Is.True);
            Assert.That(row!.Body, Is.EqualTo("Text"), "the reply is as the owner left it");
        });
    }

    [Test]
    public async Task ADeletedReply_IsGone_AndNoToolQueuesAnEmailForAFamily()
    {
        var marker = Marker();
        await Task.Delay(150);
        var queued = _world.Host.Factory.EmailQueue.Emails.ToArray().Length;
        var id = await CreateAsync($"Smazat {marker}", "Text");

        var deleted = await _world.CallAsync(Actor.OrganizerA, "delete_reply_snippet", new { snippetId = id });
        await Task.Delay(150);

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(deleted), Is.False, McpReadWorld.TextOf(deleted));
            Assert.That(RowAsync(id).Result, Is.Null);
            Assert.That(_world.Host.Factory.EmailQueue.Emails.ToArray().Length, Is.EqualTo(queued), "a quick reply reaches a parent only when a person inserts it into a message and sends it");
        });
    }
}
