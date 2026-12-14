using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The guards of the tools that act on many things or send e-mail (D-120): the cap of one call (<c>Mcp:MaxBulkTargets</c>), the e-mails an hour the tools of one user may cause
/// (<c>Mcp:EmailEffectsPerUserPerHour</c>, counted in recipients), and the refusal that is audited and changes nothing. The caps are small here so the tests stay small.
/// </summary>
[TestFixture]
public class McpWriteGuardTests
{
    private const int Cap = 3;
    private const int EmailBudget = 2;

    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?>
        {
            ["Mcp:ReadPermitLimit"] = "1000",
            ["Mcp:WritePermitLimit"] = "1000",
            ["Mcp:MaxBulkTargets"] = Cap.ToString(),
            ["Mcp:EmailEffectsPerUserPerHour"] = EmailBudget.ToString(),
        });
        _oauth = new OAuthClientHelper(_host);
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    /// <summary>An organizer with an open event, the applications of other parents (status New) and the token of his AI client.</summary>
    private async Task<(ApiSession Organizer, Guid CampId, List<Guid> Applications, string Token)> ShopAsync(int applications)
    {
        var organizer = await _host.Factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 100);
        var ids = new List<Guid>();
        for (var i = 0; i < applications; i++)
        {
            ids.Add(await (await _host.Factory.RegisterParentAsync()).SubmitNewApplicationAsync(campId));
        }

        return (organizer, campId, ids, (await _oauth.ObtainTokensAsync(organizer, "write", "Guard assistant")).Access);
    }

    private Task<RawMcp.Reply> CallAsync(string token, string tool, object arguments) => RawMcp.PostAsync(_host.NoRedirect, token, RawMcp.CallTool(tool, arguments));

    private async Task<List<ApplicationStatus>> StatusesAsync(IEnumerable<Guid> ids)
    {
        var wanted = ids.ToList();
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().Applications.AsNoTracking().Where(a => wanted.Contains(a.Id)).Select(a => a.Status).ToListAsync();
    }

    private async Task<List<McpAuditEntry>> AuditAsync(ApiSession organizer)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().McpAuditEntries.AsNoTracking().Where(e => e.UserId == organizer.UserId).OrderBy(e => e.CreatedAt).ToListAsync();
    }

    [Test]
    public async Task ACallOverTheCap_IsRefusedWithTheCount_ChangesNothing_AndIsAuditedAsRejected()
    {
        var shop = await ShopAsync(Cap + 1);

        var reply = await CallAsync(shop.Token, "bulk_update_application_status",
            new { campId = shop.CampId, applicationIds = shop.Applications, newStatus = "Rejected", rejectionReason = "CapacityFull", dryRun = false });

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(McpReadWorld.TextOf(reply), Does.Contain($"nejvýše {Cap} položek").And.Contain($"bylo jich {Cap + 1}"));
        Assert.That(await StatusesAsync(shop.Applications), Is.All.EqualTo(ApplicationStatus.New), "applications over the cap are not decided, not even the first of them");
        var entry = (await AuditAsync(shop.Organizer)).Single();
        Assert.That((entry.Outcome, entry.Reason, entry.Affected), Is.EqualTo((McpAuditOutcome.Rejected, "bulk_cap", 0)));
    }

    [Test]
    public async Task ACallAtTheCap_Passes()
    {
        var shop = await ShopAsync(Cap);

        var reply = await CallAsync(shop.Token, "bulk_update_application_status", new { campId = shop.CampId, applicationIds = shop.Applications, newStatus = "Rejected", rejectionReason = "CapacityFull" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(McpReadWorld.StructuredOf(reply)!["wouldApply"]!.GetValue<int>(), Is.EqualTo(Cap));
    }

    [Test]
    public async Task AnEmptyList_AndRepeatedIds_AreHandledBeforeAnythingHappens()
    {
        var shop = await ShopAsync(1);

        var empty = await CallAsync(shop.Token, "send_invoices", new { invoiceIds = Array.Empty<Guid>() });
        var repeated = await CallAsync(shop.Token, "bulk_update_application_status",
            new { campId = shop.CampId, applicationIds = new[] { shop.Applications[0], shop.Applications[0], shop.Applications[0], shop.Applications[0] }, newStatus = "Rejected", rejectionReason = "CapacityFull" });

        Assert.That(McpReadWorld.IsError(empty), Is.True);
        Assert.That(McpReadWorld.TextOf(empty), Is.EqualTo(McpWriteGuard.EmptyListText));
        Assert.That(McpReadWorld.IsError(repeated), Is.False, "the same id four times is one target, under the cap: " + repeated.Body);
        Assert.That(McpReadWorld.StructuredOf(repeated)!["requested"]!.GetValue<int>(), Is.EqualTo(1));
    }

    [Test]
    public async Task TheEmailBudget_IsCountedInRecipients_RefusesTheWholeCallAtOnce_AndAPreviewCostsNothing()
    {
        var shop = await ShopAsync(Cap);
        // The preview and then the real call with its token: the real call is what the budget is spent by.
        var statusCall = (IEnumerable<Guid> ids) => McpTwoStep.RunAsync(call => CallAsync(shop.Token, "bulk_update_application_status", call),
            new { campId = shop.CampId, applicationIds = ids.ToList(), newStatus = "Rejected", rejectionReason = "CapacityFull" });

        var (preview, tooMany) = await statusCall(shop.Applications);

        Assert.That(McpReadWorld.IsError(preview), Is.False, "a preview sends nothing, so it costs nothing: " + preview.Body);
        Assert.That(McpReadWorld.IsError(tooMany), Is.True);
        Assert.That(McpReadWorld.TextOf(tooMany), Is.EqualTo(McpWriteGuard.EmailBudgetText));
        Assert.That(await StatusesAsync(shop.Applications), Is.All.EqualTo(ApplicationStatus.New), "a call that does not fit is refused as a whole: nothing was decided and nothing was spent");

        var (_, fits) = await statusCall(shop.Applications.Take(EmailBudget));
        Assert.That(McpReadWorld.IsError(fits), Is.False, fits.Body);
        Assert.That(McpReadWorld.StructuredOf(fits)!["applied"]!.GetValue<int>(), Is.EqualTo(EmailBudget));

        var (_, spent) = await statusCall(shop.Applications.Skip(EmailBudget));
        Assert.That(McpReadWorld.IsError(spent), Is.True, "the hour's budget is spent");
        Assert.That(McpReadWorld.TextOf(spent), Is.EqualTo(McpWriteGuard.EmailBudgetText));
        Assert.That((await StatusesAsync(shop.Applications.Skip(EmailBudget))).Single(), Is.EqualTo(ApplicationStatus.New));

        var refusals = (await AuditAsync(shop.Organizer)).Where(e => e.Outcome == McpAuditOutcome.Rejected).ToList();
        Assert.That(refusals, Is.Not.Empty);
        Assert.That(refusals.Select(r => r.Reason), Is.All.EqualTo("email_budget"));
    }

    [Test]
    public async Task TheEmailBudget_BelongsToTheUser_NotToTheConnectedApplication()
    {
        var shop = await ShopAsync(Cap);
        var second = (await _oauth.ObtainTokensAsync(shop.Organizer, "write", "Second assistant")).Access;

        var (_, first) = await McpTwoStep.RunAsync(call => CallAsync(shop.Token, "bulk_update_application_status", call),
            new { campId = shop.CampId, applicationIds = shop.Applications.Take(EmailBudget).ToList(), newStatus = "Rejected", rejectionReason = "CapacityFull" });
        var (_, other) = await McpTwoStep.RunAsync(call => CallAsync(second, "bulk_update_application_status", call),
            new { campId = shop.CampId, applicationIds = shop.Applications.Skip(EmailBudget).ToList(), newStatus = "Rejected", rejectionReason = "CapacityFull" });

        Assert.That(McpReadWorld.IsError(first), Is.False, first.Body);
        Assert.That(McpReadWorld.IsError(other), Is.True, "a second connected application does not double the budget");
        Assert.That(McpReadWorld.TextOf(other), Is.EqualTo(McpWriteGuard.EmailBudgetText));
    }
}
