using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>What the tests of the signed links share: a link of a fresh organizer for the poster of a fresh event, opened the way the browser of the user does.</summary>
internal static class LinkTestKit
{
    /// <summary>A new organizer (a fresh user, because the tests change what they find) with an event and an AI client connected to it, and the access token of that connection.</summary>
    public sealed record Setup(ApiSession Organizer, Guid CampId, string Access);

    public sealed record Issued(string Url, string Token, DateTime ExpiresAt, Setup Setup, Guid GrantId)
    {
        public ApiSession Organizer => Setup.Organizer;

        public Guid CampId => Setup.CampId;
    }

    public static async Task<Setup> PrepareAsync(McpTestHost host)
    {
        var organizer = await host.Factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var tokens = await new OAuthClientHelper(host).ObtainTokensAsync(organizer);
        return new Setup(organizer, campId, tokens.Access);
    }

    /// <summary>A link for the poster of the event of a fresh organizer.</summary>
    public static async Task<Issued> IssueAsync(McpTestHost host) => await IssueAsync(host, await PrepareAsync(host));

    /// <summary>A link for the poster, asked for by the connection of <paramref name="setup"/> (so a second call gives a second link of the same connection).</summary>
    public static async Task<Issued> IssueAsync(McpTestHost host, Setup setup)
    {
        var reply = await RawMcp.PostAsync(host.NoRedirect, setup.Access, RawMcp.CallTool("get_camp_poster_link", new { campId = setup.CampId }));
        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        var url = McpReadWorld.StructuredOf(reply)!["url"]!.GetValue<string>();
        var token = url[(url.LastIndexOf('/') + 1)..];
        var hash = OAuthTokens.Hash(token);
        var row = await host.Factory.WithDbAsync(db => db.McpDocumentLinks.AsNoTracking().Where(l => l.TokenHash == hash).Select(l => new { l.GrantId, l.ExpiresAt }).SingleAsync());
        return new Issued(url, token, row.ExpiresAt, setup, row.GrantId);
    }

    public static Task<HttpResponseMessage> OpenAsync(McpTestHost host, string url) => host.NoRedirect.GetAsync(new Uri(url).AbsolutePath);

    /// <summary>The body the endpoint answers for a token that never existed: every other failure has to be told in exactly these bytes.</summary>
    public static async Task<string> UnknownBodyAsync(McpTestHost host)
    {
        using var response = await host.NoRedirect.GetAsync("/api/mcp/links/tmatl_" + new string('B', 43));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        return await response.Content.ReadAsStringAsync();
    }
}

/// <summary>
/// A link is checked from scratch when it is opened (D-114): whatever changed after it was issued (the password stamp or the role of the user, the user deleted, the
/// connection without a live token, the right to the document gone), the next opening is the same 404, with the same body as for a token that never existed and
/// with <c>Cache-Control: no-store</c>. Each test opens the link once first, so a 404 is the effect of the change and not of a link that never worked.
/// </summary>
[TestFixture]
public class McpDocumentLinkRecheckTests
{
    private McpTestHost _host = null!;

    [OneTimeSetUp]
    public void SetUp() => _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "5000", ["Mcp:LinkPermitLimit"] = "500", ["Mcp:LinkMaxOpens"] = "3" });

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private async Task AssertStopsOpeningAsync(Func<LinkTestKit.Issued, Task> change)
    {
        var link = await LinkTestKit.IssueAsync(_host);
        using var before = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the link works before the change: " + await before.Content.ReadAsStringAsync());

        await change(link);

        using var after = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await after.Content.ReadAsStringAsync(), Is.EqualTo(await LinkTestKit.UnknownBodyAsync(_host)), "the same words as for a token that never existed");
        Assert.That(after.Headers.CacheControl?.NoStore, Is.True, "even the refusal is not cached");
    }

    [Test]
    public Task ALink_StopsOpening_WhenThePasswordStampOfTheUserChanges() =>
        AssertStopsOpeningAsync(link => _host.Factory.WithDbAsync(db =>
            db.Users.Where(u => u.Id == link.Organizer.UserId).ExecuteUpdateAsync(set => set.SetProperty(u => u.SecurityStamp, Guid.NewGuid()))));

    [Test]
    public Task ALink_StopsOpening_WhenTheRoleOfTheUserChanges() =>
        AssertStopsOpeningAsync(link => _host.Factory.WithDbAsync(db =>
            db.Users.Where(u => u.Id == link.Organizer.UserId).ExecuteUpdateAsync(set => set.SetProperty(u => u.Role, UserRole.Parent))));

    [Test]
    public Task ALink_StopsOpening_WhenTheUserIsDeleted() =>
        AssertStopsOpeningAsync(link => _host.Factory.WithDbAsync(db =>
            db.Users.Where(u => u.Id == link.Organizer.UserId).ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletedAt, DateTime.UtcNow))));

    [Test]
    public Task ALink_StopsOpening_WhenTheConnectionHasNoLiveTokenLeft_EvenThoughNobodyRevokedIt() =>
        AssertStopsOpeningAsync(link => _host.Factory.WithDbAsync(db =>
            db.McpTokens.Where(t => t.GrantId == link.GrantId).ExecuteUpdateAsync(set => set.SetProperty(t => t.ConsumedAt, DateTime.UtcNow))));

    // The 180 days of a connection (D-119) are the same rule here as everywhere else (McpGrant.IsLiveAt): a link of a connection that has outlived them stops
    // opening although a token of it would still be alive by its own expiry (tokens issued before the rule, or by a clock that was off).
    [Test]
    public Task ALink_StopsOpening_WhenTheConnectionHasOutlivedItsAbsoluteLifetime_EvenWithATokenThatIsStillAlive() =>
        AssertStopsOpeningAsync(link => _host.Factory.WithDbAsync(async db =>
        {
            Assert.That(await db.McpTokens.AnyAsync(t => t.GrantId == link.GrantId && t.Type != McpTokenType.Code && t.ConsumedAt == null && t.ExpiresAt > DateTime.UtcNow),
                Is.True, "a token of the connection is alive by its own expiry, so the refusal below is the doing of the 180 days alone");
            await db.McpGrants.Where(g => g.Id == link.GrantId)
                .ExecuteUpdateAsync(set => set.SetProperty(g => g.CreatedAt, DateTime.UtcNow - McpGrant.AbsoluteLifetime - TimeSpan.FromDays(1)));
        }));

    [Test]
    public async Task ALink_StopsOpening_WhenTheUserLosesTheRightToTheDocument()
    {
        var other = await _host.Factory.RegisterOrganizerAsync();

        await AssertStopsOpeningAsync(link => _host.Factory.WithDbAsync(db =>
            db.Camps.Where(c => c.Id == link.CampId).ExecuteUpdateAsync(set => set.SetProperty(c => c.OrganizerId, other.OrganizerId!.Value))));
    }

    [Test]
    public async Task ALink_OpensAtMostMcpLinkMaxOpensTimes_AndTheCapIsPerLink()
    {
        var link = await LinkTestKit.IssueAsync(_host);
        var another = await LinkTestKit.IssueAsync(_host, link.Setup);

        for (var i = 1; i <= 3; i++)
        {
            using var opened = await LinkTestKit.OpenAsync(_host, link.Url);
            Assert.That(opened.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"opening {i} of 3");
        }

        using var used = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(used.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the fourth opening of a link that may be opened three times");
        Assert.That(await used.Content.ReadAsStringAsync(), Is.EqualTo(await LinkTestKit.UnknownBodyAsync(_host)));
        Assert.That(used.Headers.CacheControl?.NoStore, Is.True);
        var hash = OAuthTokens.Hash(link.Token);
        Assert.That(await _host.Factory.WithDbAsync(db => db.McpDocumentLinks.AsNoTracking().Where(l => l.TokenHash == hash).Select(l => l.Opens).SingleAsync()), Is.EqualTo(3),
            "a refused opening is not counted");
        using var fresh = await LinkTestKit.OpenAsync(_host, another.Url);
        Assert.That(fresh.StatusCode, Is.EqualTo(HttpStatusCode.OK), "another link of the same connection is not used up");
    }

    [Test]
    public async Task ParallelOpenings_CannotPassTheCapTogether()
    {
        var link = await LinkTestKit.IssueAsync(_host);

        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => LinkTestKit.OpenAsync(_host, link.Url)));

        try
        {
            Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.OK), Is.EqualTo(3), "three openings are let through, however many arrive at once");
            Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.NotFound), Is.EqualTo(9));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Test]
    public async Task EveryFailureOnTheWayToADocument_IsTheSame404_AndAKnownLinkOpensBeforeTheyHappen()
    {
        var link = await LinkTestKit.IssueAsync(_host);
        using var known = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(known.StatusCode, Is.EqualTo(HttpStatusCode.OK), "a link that was issued opens, the failures below are not its fault");

        var bodies = new List<string>();
        foreach (var token in new[] { "tmatl_" + new string('A', 43), "tmatl_abc", "tmat_" + new string('A', 43), "x" })
        {
            using var response = await _host.NoRedirect.GetAsync($"/api/mcp/links/{token}");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), token);
            Assert.That(response.Headers.CacheControl?.NoStore, Is.True, token);
            bodies.Add((await response.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>());
        }

        Assert.That(bodies.Distinct().Count(), Is.EqualTo(1), "a model cannot tell a token that never existed from one of the wrong shape");
        Assert.That(bodies[0], Is.EqualTo(McpDocumentLinkService.NotFoundError));
    }
}

/// <summary>
/// The links and the clock (D-113, D-114). The clock of the host is moved only here, in a fixture of its own, and every test works with a link and a token it issues
/// itself, so the order of the tests, or a token that outlived the minutes the clock was moved, can never decide the result.
/// </summary>
[TestFixture]
public class McpDocumentLinkClockTests
{
    private McpTestHost _host = null!;

    [OneTimeSetUp]
    public void SetUp() => _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "5000", ["Mcp:LinkPermitLimit"] = "500" });

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    [Test]
    public async Task ALink_OpensUpToTheLastMicrosecondBeforeItsExpiry_AndNotAtTheMomentItEnds()
    {
        var link = await LinkTestKit.IssueAsync(_host);
        // The database keeps microseconds, so the clock is put on the value the database holds.
        var expiresAt = link.ExpiresAt;

        _host.Time.Advance(expiresAt - TimeSpan.FromTicks(10) - _host.Time.GetUtcNow().UtcDateTime);
        using var alive = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(alive.StatusCode, Is.EqualTo(HttpStatusCode.OK), "one microsecond before the end");

        _host.Time.Advance(TimeSpan.FromTicks(10));
        Assert.That(_host.Time.GetUtcNow().UtcDateTime, Is.EqualTo(expiresAt));
        using var ended = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(ended.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "exactly at ExpiresAt the link has ended");
        Assert.That(await ended.Content.ReadAsStringAsync(), Is.EqualTo(await LinkTestKit.UnknownBodyAsync(_host)));
        Assert.That(ended.Headers.CacheControl?.NoStore, Is.True);
    }

    [Test]
    public async Task ALink_EndsAfterTenMinutes_AndAnotherOneIsIssuedWhenAskedAgain()
    {
        var link = await LinkTestKit.IssueAsync(_host);

        _host.Time.Advance(TimeSpan.FromMinutes(9));
        using var alive = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(alive.StatusCode, Is.EqualTo(HttpStatusCode.OK), "still alive after nine minutes");
        _host.Time.Advance(TimeSpan.FromMinutes(2));
        using var expired = await LinkTestKit.OpenAsync(_host, link.Url);
        Assert.That(expired.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "ended after eleven");
        Assert.That(expired.Headers.CacheControl?.NoStore, Is.True, "even the refusal is not cached");

        var again = await LinkTestKit.IssueAsync(_host, link.Setup);
        using var reopened = await LinkTestKit.OpenAsync(_host, again.Url);
        Assert.That(reopened.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task AGrantHoldsAtMostTwentyLiveLinks_AndTheNextOneIsRefusedInWords()
    {
        var setup = await LinkTestKit.PrepareAsync(_host);
        for (var i = 0; i < McpDocumentLinkService.MaxLiveLinksPerGrant; i++)
        {
            await LinkTestKit.IssueAsync(_host, setup);
        }

        var refused = await RawMcp.PostAsync(_host.NoRedirect, setup.Access, RawMcp.CallTool("get_camp_poster_link", new { campId = setup.CampId }));

        Assert.That(McpReadWorld.IsError(refused), Is.True);
        Assert.That(McpReadWorld.TextOf(refused), Is.EqualTo(McpDocumentLinkService.TooManyLinksError));
        _host.Time.Advance(TimeSpan.FromMinutes(11));
        var later = await RawMcp.PostAsync(_host.NoRedirect, setup.Access, RawMcp.CallTool("get_camp_poster_link", new { campId = setup.CampId }));
        Assert.That(McpReadWorld.IsError(later), Is.False, "the links ended, so the grant may ask again");
    }
}
