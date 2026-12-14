using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// D-125 (W7): the quick replies of an organizer through the REST API: the list with the suggested replies, the order, the variables filled in for one application, and that one organizer
// cannot read or change another's. Who may call which endpoint at all: Authz/AuthzMatrix; the rules of the texts: unit ReplySnippetServiceTests; the tools of the assistant: McpWriteToolMatrixTests.
public class ReplySnippetsApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string Url(ApiSession organizer, string tail = "") => $"/api/organizers/{organizer.OrganizerId}/reply-snippets{tail}";

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.That(response.IsSuccessStatusCode, Is.True, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<HttpResponseMessage> CreateAsync(ApiSession organizer, string name, string body) =>
        organizer.Client.PostAsJsonAsync(Url(organizer), new SaveReplySnippetRequest { Name = name, Body = body });

    [Test]
    public async Task ANewOrganizer_HasNoReplies_ButIsOfferedTheSuggestedOnes_WhichDisappearOnceTheyAreAdded()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();

        var empty = await ReadAsync<ReplySnippetListResponse>(await organizer.Client.GetAsync(Url(organizer)));
        var suggestion = empty.Suggested.First();
        await ReadAsync<ReplySnippetResponse>(await CreateAsync(organizer, suggestion.Name, suggestion.Body));
        var after = await ReadAsync<ReplySnippetListResponse>(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(empty.Items, Is.Empty, "nothing is created for the organizer behind his back");
            Assert.That(empty.Suggested.Select(s => s.Key), Is.EquivalentTo(ReplySnippetDefaults.All.Select(d => d.Key)));
            Assert.That(empty.MaxCount, Is.GreaterThan(0));
            Assert.That(after.Items.Select(i => i.Name), Is.EqualTo(new[] { suggestion.Name }));
            Assert.That(after.Suggested.Select(s => s.Key), Does.Not.Contain(suggestion.Key), "an added suggestion is not suggested again");
        });
    }

    [Test]
    public async Task TheRepliesKeepTheirOrder_ATextCanBeChanged_AndADeletedOneIsGone()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var first = await ReadAsync<ReplySnippetResponse>(await CreateAsync(organizer, "První", "Text prvního."));
        var second = await ReadAsync<ReplySnippetResponse>(await CreateAsync(organizer, "Druhá", "Text druhé s {{chiledName}}."));

        var reordered = await ReadAsync<ReplySnippetListResponse>(
            await organizer.Client.PutAsJsonAsync(Url(organizer, "/order"), new ReorderReplySnippetsRequest { Ids = [second.Id, first.Id] }));
        var changed = await ReadAsync<ReplySnippetResponse>(
            await organizer.Client.PutAsJsonAsync(Url(organizer, $"/{first.Id}"), new SaveReplySnippetRequest { Name = "První (nové)", Body = "Nový text." }));
        var deleted = await organizer.Client.DeleteAsync(Url(organizer, $"/{second.Id}"));
        var list = await ReadAsync<ReplySnippetListResponse>(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(second.UnknownVariables, Is.EqualTo(new[] { "chiledName" }), "the list says which name nobody fills in");
            Assert.That(reordered.Items.Select(i => i.Id), Is.EqualTo(new[] { second.Id, first.Id }));
            Assert.That(changed.Name, Is.EqualTo("První (nové)"));
            Assert.That(changed.AiClientName, Is.Null, "a person wrote it");
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(list.Items.Select(i => i.Id), Is.EqualTo(new[] { first.Id }));
        });
    }

    [Test]
    public async Task AnOrderThatDoesNotNameAllTheReplies_IsRefused_AndKeepsTheOrder()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var first = await ReadAsync<ReplySnippetResponse>(await CreateAsync(organizer, "První", "A."));
        await ReadAsync<ReplySnippetResponse>(await CreateAsync(organizer, "Druhá", "B."));

        var response = await organizer.Client.PutAsJsonAsync(Url(organizer, "/order"), new ReorderReplySnippetsRequest { Ids = [first.Id] });
        var list = await ReadAsync<ReplySnippetListResponse>(await organizer.Client.GetAsync(Url(organizer)));

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(list.Items.Select(i => i.Name), Is.EqualTo(new[] { "První", "Druhá" }));
        });
    }

    [Test]
    public async Task ATextTooLong_AndAnEmptyName_AreRefused()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();

        var tooLong = await CreateAsync(organizer, "Dlouhá", new string('x', 10_001));
        var noName = await CreateAsync(organizer, " ", "Text.");

        Assert.Multiple(() =>
        {
            Assert.That(tooLong.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(noName.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    [Test]
    public async Task Render_FillsInTheVariablesOfTheApplication_AndLeavesThemWithoutOne()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        await scenario.Organizer.CreateRequiredDocumentAsync(scenario.CampId, submissionRequired: true, name: "Posudek");
        var snippet = await ReadAsync<ReplySnippetResponse>(
            await CreateAsync(scenario.Organizer, "Co chybí", "Dobrý den, {{childName}} na {{campName}}: {{missingItems}} {{nope}}"));

        var forApplication = await ReadAsync<RenderedReplySnippetResponse>(await scenario.Organizer.Client.PostAsJsonAsync(
            Url(scenario.Organizer, $"/{snippet.Id}/render"), new RenderReplySnippetRequest { ApplicationId = scenario.ApplicationId }));
        var withoutApplication = await ReadAsync<RenderedReplySnippetResponse>(await scenario.Organizer.Client.PostAsJsonAsync(
            Url(scenario.Organizer, $"/{snippet.Id}/render"), new RenderReplySnippetRequest()));

        Assert.Multiple(() =>
        {
            Assert.That(forApplication.Text, Does.Contain("Posudek").And.Not.Contain("{{childName}}").And.Not.Contain("{{campName}}").And.Not.Contain("{{missingItems}}"));
            Assert.That(forApplication.Text, Does.Contain("{{nope}}"), "an unknown name stays");
            Assert.That(forApplication.UnknownVariables, Is.EqualTo(new[] { "nope" }));
            Assert.That(withoutApplication.Text, Is.EqualTo(snippet.Body), "without an application the text is as it is");
        });
    }

    [Test]
    public async Task Render_ForAnApplicationOfAnotherOrganizer_IsRefused()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var stranger = await _factory.RegisterReadyOrganizerAsync();
        var snippet = await ReadAsync<ReplySnippetResponse>(await CreateAsync(stranger, "Moje", "Dobrý den, {{childName}}."));

        var response = await stranger.Client.PostAsJsonAsync(Url(stranger, $"/{snippet.Id}/render"), new RenderReplySnippetRequest { ApplicationId = scenario.ApplicationId });

        Assert.That(response.StatusCode, Is.Not.EqualTo(HttpStatusCode.OK), "the name of a child of another organizer is not filled in");
    }

    [Test]
    public async Task AnotherOrganizer_CannotReadChangeOrDeleteTheReplies()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var stranger = await _factory.RegisterReadyOrganizerAsync();
        var snippet = await ReadAsync<ReplySnippetResponse>(await CreateAsync(owner, "Moje", "Text."));
        var ownerUrl = Url(owner);

        var list = await stranger.Client.GetAsync(ownerUrl);
        var create = await stranger.Client.PostAsJsonAsync(ownerUrl, new SaveReplySnippetRequest { Name = "Cizí", Body = "Text." });
        var update = await stranger.Client.PutAsJsonAsync($"{ownerUrl}/{snippet.Id}", new SaveReplySnippetRequest { Name = "Přepsáno", Body = "Přepsáno." });
        var delete = await stranger.Client.DeleteAsync($"{ownerUrl}/{snippet.Id}");
        var after = await ReadAsync<ReplySnippetListResponse>(await owner.Client.GetAsync(ownerUrl));

        Assert.Multiple(() =>
        {
            Assert.That(new[] { list.StatusCode, create.StatusCode, update.StatusCode, delete.StatusCode }, Is.All.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(after.Items.Select(i => (i.Name, i.Body)), Is.EqualTo(new[] { ("Moje", "Text.") }), "nothing changed");
        });
    }

    [Test]
    public async Task TheReplyOfAnotherOrganizer_IsNotFound_UnderTheStrangersOwnUrl()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var stranger = await _factory.RegisterReadyOrganizerAsync();
        var snippet = await ReadAsync<ReplySnippetResponse>(await CreateAsync(owner, "Moje", "Text."));

        var update = await stranger.Client.PutAsJsonAsync(Url(stranger, $"/{snippet.Id}"), new SaveReplySnippetRequest { Name = "Přepsáno", Body = "Přepsáno." });
        var delete = await stranger.Client.DeleteAsync(Url(stranger, $"/{snippet.Id}"));
        var after = await ReadAsync<ReplySnippetListResponse>(await owner.Client.GetAsync(Url(owner)));

        Assert.Multiple(() =>
        {
            Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "an id of another organizer is not a reply of the stranger");
            Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(after.Items.Single().Body, Is.EqualTo("Text."));
        });
    }
}
