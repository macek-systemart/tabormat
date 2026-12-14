using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The audit of the tools that write (D-108, D-120): one entry for every call of such a tool, the one that ran, the one that failed and the one that was refused (the scope,
/// the role, the write budget), with the application, the tool, the target and the result and nothing of the arguments; shown to the user who owns the entries and to nobody else.
/// </summary>
[TestFixture]
public class McpAuditTests
{
    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;

    [SetUp]
    public void SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "100", ["Mcp:WritePermitLimit"] = "2" }, McpHostExtensions.WithTestTools());
        _oauth = new OAuthClientHelper(_host);
    }

    [TearDown]
    public void TearDown() => _host.Dispose();

    private async Task<List<McpAuditEntry>> EntriesAsync(Guid userId)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().McpAuditEntries.AsNoTracking()
            .Where(e => e.UserId == userId).OrderBy(e => e.CreatedAt).ToListAsync();
    }

    [Test]
    public async Task ACallThatRuns_IsAuditedWithTheToolTheApplicationAndNothingOfTheArguments()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write", "Audited assistant");
        var secret = McpTestText.Unique("secret-argument");

        var reply = await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = secret }));
        Assert.That(reply.Json()!["result"]!["isError"]?.GetValue<bool>() ?? false, Is.False, reply.Body);

        var entry = (await EntriesAsync(parent.UserId)).Single();
        Assert.That(entry.Tool, Is.EqualTo("test_write"));
        Assert.That(entry.Outcome, Is.EqualTo(McpAuditOutcome.Ok));
        Assert.That(entry.ClientName, Is.EqualTo("Audited assistant"));
        Assert.That(entry.StatusCode, Is.EqualTo(200));
        Assert.That(entry.Affected, Is.EqualTo(1));
        Assert.That(entry.GrantId, Is.Not.Null);
        Assert.That(System.Text.Json.JsonSerializer.Serialize(entry), Does.Not.Contain(secret), "the arguments are never kept");
    }

    // D-120: the audit says the application as the user approved it, so a client that renames itself later does not rewrite what its calls look like in the list.
    [Test]
    public async Task TheNameOfTheApplication_IsTheOneTheUserApproved_WhenTheClientRenamesItselfBeforeTheCall()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write", "Approved name");
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().OAuthClients
                .Where(c => c.Name == "Approved name").ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, "Renamed afterwards"));
        }

        await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = "after the rename" }));

        Assert.That((await EntriesAsync(parent.UserId)).Single().ClientName, Is.EqualTo("Approved name"));
    }

    [Test]
    public async Task ACallTheRoleRefuses_IsAuditedAsRejectedForTheRole_AndTheToolDidNotRun()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write");
        var text = McpTestText.Unique("refused");

        await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write_organizer", new { text }));

        var entry = (await EntriesAsync(parent.UserId)).Single();
        Assert.That(entry.Outcome, Is.EqualTo(McpAuditOutcome.Rejected));
        Assert.That(entry.Reason, Is.EqualTo("role"));
        Assert.That(entry.Tool, Is.EqualTo("test_write_organizer"));
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(text));
    }

    [Test]
    public async Task AReadGrantCallingAWriteTool_IsAuditedAsRejectedForTheScope()
    {
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        var read = await _oauth.ObtainTokensAsync(organizer, "read");

        var reply = await RawMcp.PostAsync(_host.NoRedirect, read.Access, RawMcp.CallTool("test_write_organizer", new { text = "x" }));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Forbidden));
        var entry = (await EntriesAsync(organizer.UserId)).Single();
        Assert.That(entry.Outcome, Is.EqualTo(McpAuditOutcome.Rejected));
        Assert.That(entry.Reason, Is.EqualTo("scope"));
        Assert.That(entry.StatusCode, Is.EqualTo(403));
    }

    [Test]
    public async Task ACallOverTheWriteBudget_IsAuditedAsRejectedForTheBudget_AndARepeatedRefusalIsRecordedOnce()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write");

        for (var i = 0; i < 5; i++)
        {
            await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique($"budget-{i}") }));
        }

        var entries = await EntriesAsync(parent.UserId);
        Assert.That(entries.Count(e => e.Outcome == McpAuditOutcome.Ok), Is.EqualTo(2), "two calls fit the budget");
        var refused = entries.Where(e => e.Outcome == McpAuditOutcome.Rejected).ToList();
        Assert.That(refused, Has.Count.EqualTo(1), "three refusals of the same tool for the same reason within a minute are one entry");
        Assert.That(refused[0].Reason, Is.EqualTo("budget"));
    }

    [Test]
    public async Task AToolThatOnlyReads_IsNotAudited()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var read = await _oauth.ObtainTokensAsync(parent, "read");

        await RawMcp.PostAsync(_host.NoRedirect, read.Access, RawMcp.CallTool("get_current_user", new { }));

        Assert.That(await EntriesAsync(parent.UserId), Is.Empty);
    }

    [Test]
    public async Task TheAuditEndpoint_ListsTheOwnEntriesOnly_NewestFirst_AndNeedsASignIn()
    {
        var mine = await _host.Factory.RegisterParentAsync();
        var other = await _host.Factory.RegisterParentAsync();
        var mineWrite = await _oauth.ObtainTokensAsync(mine, "write", "Mine");
        var otherWrite = await _oauth.ObtainTokensAsync(other, "write", "Other");
        await RawMcp.PostAsync(_host.NoRedirect, mineWrite.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique("m1") }));
        await RawMcp.PostAsync(_host.NoRedirect, mineWrite.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique("m2") }));
        await RawMcp.PostAsync(_host.NoRedirect, otherWrite.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique("o1") }));

        var page = await mine.Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("api/mcp/audit?pageSize=1");

        Assert.That(page!.TotalCount, Is.EqualTo(2));
        Assert.That(page.Items, Has.Count.EqualTo(1));
        Assert.That(page.Items[0].ClientName, Is.EqualTo("Mine"));
        Assert.That(page.Items[0].Tool, Is.EqualTo("test_write"));

        var anonymous = await _host.Factory.CreateClient().GetAsync("api/mcp/audit");
        Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    // T10: what the user reads in the list is why a call was turned down, not only that it was.
    [Test]
    public async Task TheAuditEndpoint_SaysWhyACallWasRefused()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write", "Refused assistant");
        for (var i = 0; i < 3; i++)
        {
            await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique($"why-{i}") }));
        }

        var page = await parent.Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("api/mcp/audit?pageSize=10");

        var refused = page!.Items.Single(e => e.Outcome == McpAuditOutcome.Rejected);
        Assert.Multiple(() =>
        {
            Assert.That(refused.Reason, Is.EqualTo(McpAuditReasons.Budget), "the reason is in the entry the user reads");
            Assert.That(refused.Affected, Is.Zero);
            Assert.That(page.Items.Count(e => e.Outcome == McpAuditOutcome.Ok), Is.EqualTo(2));
        });
    }

    // T10: the entries are the user's own data: they go when the account goes (there is no foreign key to the grant, but there is one to the user).
    [Test]
    public async Task TheEntriesOfADeletedAccount_GoWithIt()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write", "Deleted assistant");
        await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique("gone") }));
        Assert.That(await EntriesAsync(parent.UserId), Has.Count.EqualTo(1));

        var request = new HttpRequestMessage(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }) };
        var deleted = await parent.Client.SendAsync(request);

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deleted.Content.ReadAsStringAsync());
        Assert.That(await EntriesAsync(parent.UserId), Is.Empty, "the entries of a deleted user are gone with him");
    }

    // The list is newest first, and a later page starts exactly where the earlier one ended (the id breaks a tie of two entries made in the same instant).
    [Test]
    public async Task TheAuditEndpoint_PagesNewestFirst_WithoutRepeatingOrSkippingAnEntry()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write", "Pager");
        for (var i = 1; i <= 5; i++)
        {
            await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique($"p{i}") }));
            _host.Time.Advance(TimeSpan.FromMinutes(1));
        }

        var first = await parent.Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("api/mcp/audit?page=1&pageSize=2");
        var second = await parent.Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("api/mcp/audit?page=2&pageSize=2");
        var third = await parent.Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("api/mcp/audit?page=3&pageSize=2");

        var all = first!.Items.Concat(second!.Items).Concat(third!.Items).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(first.TotalCount, Is.EqualTo(5));
            Assert.That((first.Items.Count, second.Items.Count, third.Items.Count), Is.EqualTo((2, 2, 1)));
            Assert.That(all.Select(e => e.Id).Distinct().Count(), Is.EqualTo(5), "no entry twice");
            Assert.That(all.Select(e => e.CreatedAt), Is.Ordered.Descending, "newest first across the pages");
        });
    }

    // A8: the size of a page and the number of the page are the server's to bound, whatever the query says.
    [TestCase(1000, 50)]
    [TestCase(51, 50)]
    [TestCase(0, 1)]
    [TestCase(-5, 1)]
    public async Task TheAuditEndpoint_BoundsThePageSize(int asked, int served)
    {
        var parent = await _host.Factory.RegisterParentAsync();

        var page = await parent.Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>($"api/mcp/audit?pageSize={asked}");

        Assert.That(page!.PageSize, Is.EqualTo(served));
    }

    [TestCase(int.MaxValue)]
    [TestCase(0)]
    [TestCase(-3)]
    public async Task TheAuditEndpoint_BoundsThePageNumber_SoAnAbsurdOneIsNotAnOverflowOfTheOffset(int asked)
    {
        var parent = await _host.Factory.RegisterParentAsync();

        var response = await parent.Client.GetAsync($"api/mcp/audit?page={asked}&pageSize=50");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var page = (await response.Content.ReadFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>())!;
        Assert.That(page.Page, Is.InRange(1, Tabormat.Infrastructure.OAuth.McpAuditService.MaxPage));
        Assert.That(page.Items, Is.Empty);
    }

    // D-120, B-359: "Poslední akce AI" says the tool in the words of the user; the server knows them (the catalog), the page does not carry a second list.
    [Test]
    public async Task TheAuditEndpoint_NamesTheToolInTheWordsOfTheUser_AndLeavesAToolThatIsNotInTheCatalogWithoutATitle()
    {
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        var write = await _oauth.ObtainTokensAsync(organizer, "write", "Titled assistant");
        await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("bulk_update_application_status",
            new { campId = Guid.NewGuid(), applicationIds = new[] { Guid.NewGuid() }, newStatus = "Approved" }));
        await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique("t") }));

        var page = await organizer.Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("api/mcp/audit");

        Assert.That(page!.Items, Has.Count.EqualTo(2));
        var preview = page.Items.Single(e => e.Tool == "bulk_update_application_status");
        Assert.Multiple(() =>
        {
            Assert.That(preview.ToolTitle, Is.EqualTo("Hromadně změnit stav přihlášek"));
            Assert.That(preview.Outcome, Is.EqualTo(McpAuditOutcome.Ok));
            Assert.That(preview.Reason, Is.EqualTo("dry_run"), "a preview is said to be one");
            Assert.That(page.Items.Single(e => e.Tool == "test_write").ToolTitle, Is.Null, "a tool of another assembly is not in the catalog of the server");
        });
    }

    [Test]
    public async Task TheRetention_RemovesTheEntriesOlderThanHalfAYear_AndKeepsTheNewerOnes()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write");
        await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = McpTestText.Unique("r") }));
        _host.Time.Advance(TimeSpan.FromDays(179));
        await PurgeAsync();
        Assert.That(await EntriesAsync(parent.UserId), Has.Count.EqualTo(1), "kept before 180 days");

        _host.Time.Advance(TimeSpan.FromDays(2));
        await PurgeAsync();
        Assert.That(await EntriesAsync(parent.UserId), Is.Empty, "gone after 180 days");
    }

    private async Task PurgeAsync()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<Tabormat.Application.Interfaces.IDataRetentionService>().PurgeExpiredAsync();
    }
}
