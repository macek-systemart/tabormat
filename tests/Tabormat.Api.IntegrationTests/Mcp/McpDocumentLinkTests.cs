using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The signed links of the documents Tabormat generates (D-108, D-113): who gets one, what opens, that an uploaded invoice never has one, that a link lives ten
/// minutes and ends with its grant, that the database holds only the hash of the token and the log never the token, and that every failure is the same 404.
/// The tests share one world and never move its clock (the expiry, the boundary and the cap of live links are in <see cref="McpDocumentLinkClockTests"/>, what is checked again at the opening in <see cref="McpDocumentLinkRecheckTests"/>).
/// </summary>
[TestFixture]
public class McpDocumentLinkTests
{
    private McpReadWorld _world = null!;
    private readonly List<string> _tokens = [];

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync();

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private async Task<(string Url, string Token, DateTime ExpiresAt)> IssueAsync(Actor actor, string tool, object arguments, string access = "read")
    {
        var reply = await _world.CallAsync(actor, tool, arguments, access);
        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        var link = McpReadWorld.StructuredOf(reply)!;
        var url = link["url"]!.GetValue<string>();
        Assert.That(url, Does.StartWith($"{McpTestHost.Api}/api/mcp/links/tmatl_"));
        var token = url[(url.LastIndexOf('/') + 1)..];
        _tokens.Add(token);
        return (url, token, link["expiresAt"]!.GetValue<DateTime>());
    }

    /// <summary>The browser of the user opens the link: no credential, no redirect.</summary>
    private async Task<HttpResponseMessage> OpenAsync(string url) => await _world.Host.NoRedirect.GetAsync(new Uri(url).AbsolutePath);

    private static async Task AssertIsAPdfAttachmentAsync(HttpResponseMessage response, string what)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), what + ": " + await response.Content.ReadAsStringAsync());
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"), what);
        Assert.That(response.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"), $"{what}: the browser saves it, it does not render it");
        Assert.That(response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName, Is.Not.Empty, what);
        Assert.That(response.Headers.CacheControl?.NoStore, Is.True, $"{what}: Cache-Control: no-store");
        Assert.That(response.Headers.Pragma.ToString(), Is.EqualTo("no-cache"), what);
        Assert.That(response.Headers.GetValues("Referrer-Policy"), Is.EqualTo(new[] { "no-referrer" }), what);
        Assert.That(response.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }), what);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.That(System.Text.Encoding.ASCII.GetString(bytes, 0, 5), Is.EqualTo("%PDF-"), $"{what}: a PDF");
    }

    [Test]
    public async Task AnInvoiceLink_OfTheParentAndOfTheOrganizer_OpensAsAPdfAttachment_WithoutASignIn()
    {
        foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA })
        {
            var link = await IssueAsync(actor, "get_invoice_document_link", new { invoiceId = _world.InvoiceId });

            await AssertIsAPdfAttachmentAsync(await OpenAsync(link.Url), $"the invoice link of {actor}");
        }
    }

    [Test]
    public async Task ThePosterLink_OpensAsAPdf()
    {
        var poster = await IssueAsync(Actor.OrganizerA, "get_camp_poster_link", new { campId = _world.CampId });

        await AssertIsAPdfAttachmentAsync(await OpenAsync(poster.Url), "the poster");
    }

    [Test]
    public async Task ALink_StatesWhenItEnds_TenMinutesFromNow()
    {
        var link = await IssueAsync(Actor.ParentA, "get_invoice_document_link", new { invoiceId = _world.InvoiceId });

        Assert.That(link.ExpiresAt, Is.EqualTo(_world.Host.Time.GetUtcNow().UtcDateTime.AddMinutes(10)).Within(TimeSpan.FromSeconds(1)));
    }

    [Test]
    public async Task TheDatabase_HoldsTheHashOfTheToken_NeverTheToken()
    {
        var link = await IssueAsync(Actor.OrganizerA, "get_camp_poster_link", new { campId = _world.CampId });
        var hash = OAuthTokens.Hash(link.Token);

        var rows = await _world.WithDbAsync(db => db.McpDocumentLinks.AsNoTracking().ToListAsync());

        Assert.That(rows.Select(r => r.TokenHash), Does.Contain(hash));
        Assert.That(rows.Select(r => r.TokenHash), Has.None.EqualTo(link.Token));
        Assert.That(rows.Select(r => r.TokenHash), Has.All.Length.EqualTo(hash.Length), "every row holds a hash, none a token");
        var row = rows.Single(r => r.TokenHash == hash);
        Assert.That((row.Kind, row.TargetId), Is.EqualTo((McpDocumentKind.CampPoster, _world.CampId)));
        Assert.That(row.UserId, Is.EqualTo(_world.SessionOf(Actor.OrganizerA).UserId), "the link belongs to the user of the grant");
    }

    [TestCase(Actor.ParentA)]
    [TestCase(Actor.OrganizerA)]
    public async Task AnInvoiceTheOrganizerUploadedAsAFile_GetsNoLink_BecauseTabormatDidNotMakeIt(Actor actor)
    {
        var before = await _world.WithDbAsync(db => db.McpDocumentLinks.CountAsync(l => l.TargetId == _world.UploadedInvoiceId));

        var reply = await _world.CallAsync(actor, "get_invoice_document_link", new { invoiceId = _world.UploadedInvoiceId });

        Assert.That(McpReadWorld.IsError(reply), Is.True);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpDocumentLinkService.UploadedInvoiceError));
        Assert.That(await _world.WithDbAsync(db => db.McpDocumentLinks.CountAsync(l => l.TargetId == _world.UploadedInvoiceId)), Is.EqualTo(before), "no row, so no token to open it with");
    }

    [Test]
    public async Task TheUploadedInvoice_IsReadAsData_ButItsFileIsInNoAnswer()
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "get_invoice", new { invoiceId = _world.UploadedInvoiceId, detail = "full" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        Assert.That(McpReadWorld.StructuredOf(reply)!["isGenerated"]!.GetValue<bool>(), Is.False);
        foreach (var marker in McpReadWorld.ForbiddenMarkers)
        {
            Assert.That(McpReadWorld.Searchable(reply), Does.Not.Contain(marker));
        }
    }

    [Test]
    public async Task AStranger_CannotGetALink_ForAnInvoiceOrAnEventOfSomebodyElse()
    {
        var invoice = await _world.CallAsync(Actor.ParentB, "get_invoice_document_link", new { invoiceId = _world.InvoiceId });
        var invoiceOfOrganizer = await _world.CallAsync(Actor.OrganizerB, "get_invoice_document_link", new { invoiceId = _world.InvoiceId });
        var poster = await _world.CallAsync(Actor.OrganizerB, "get_camp_poster_link", new { campId = _world.CampId });
        var missing = await _world.CallAsync(Actor.OrganizerA, "get_camp_poster_link", new { campId = Guid.NewGuid() });

        foreach (var (name, reply) in new[] { ("invoice, parent", invoice), ("invoice, organizer", invoiceOfOrganizer), ("poster", poster), ("missing", missing) })
        {
            Assert.That(McpReadWorld.IsError(reply), Is.True, name);
            Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText), $"{name}: the same words as for an id that does not exist");
        }
    }

    [Test]
    public async Task ALink_EndsWithItsGrant_TheUserDisconnectsTheApplication()
    {
        var parent = _world.SessionOf(Actor.ParentA);
        var tokens = await _world.Oauth.ObtainTokensAsync(parent);
        var reply = await RawMcp.PostAsync(_world.Host.NoRedirect, tokens.Access, RawMcp.CallTool("get_invoice_document_link", new { invoiceId = _world.InvoiceId }));
        var url = McpReadWorld.StructuredOf(reply)!["url"]!.GetValue<string>();
        _tokens.Add(url[(url.LastIndexOf('/') + 1)..]);
        Assert.That((await OpenAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var hash = OAuthTokens.Hash(url[(url.LastIndexOf('/') + 1)..]);
        var grantId = await _world.WithDbAsync(db => db.McpDocumentLinks.AsNoTracking().Where(l => l.TokenHash == hash).Select(l => l.GrantId).SingleAsync());
        var disconnected = await parent.Client.DeleteAsync($"/api/mcp/grants/{grantId}");
        Assert.That(disconnected.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        Assert.That((await OpenAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the link dies with the connection it was made for");
    }

    [Test]
    public async Task TheTokenOfALink_IsNeverInTheLog_AndThePathIsRedacted()
    {
        var link = await IssueAsync(Actor.ParentA, "get_invoice_document_link", new { invoiceId = _world.InvoiceId });
        await OpenAsync(link.Url);

        var texts = _world.Sink.Texts().ToList();

        Assert.That(texts.Any(t => t.Contains("/api/mcp/links/{redacted}", StringComparison.Ordinal)), Is.True, "the request log has the path of the link, with the token redacted");
        Assert.That(texts.Where(t => t.Contains("tmatl_", StringComparison.Ordinal)), Is.Empty, "no value shaped like a link token appears in a log at all");
        foreach (var token in _tokens.Distinct())
        {
            Assert.That(texts.Where(t => t.Contains(token, StringComparison.Ordinal)), Is.Empty, "the log holds a link token");
        }
    }
}

/// <summary>The anonymous address of the links has a limit of its own, per client network (D-113).</summary>
[TestFixture]
public class McpDocumentLinkLimitTests
{
    [Test]
    public async Task TheLinkAddress_IsLimitedPerClientNetwork_AndEveryRequestCounts()
    {
        using var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:LinkPermitLimit"] = "3" });
        async Task<HttpResponseMessage> Open(string ip)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/mcp/links/tmatl_" + new string('A', 43));
            request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
            return await host.NoRedirect.SendAsync(request);
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.That((await Open("198.51.100.7")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"request {i + 1} reaches the endpoint and finds nothing");
        }

        var limited = await Open("198.51.100.7");
        Assert.That(limited.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "the fourth request of one network");
        Assert.That(limited.Headers.RetryAfter, Is.Not.Null);
        Assert.That((await Open("203.0.113.9")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "another network is not affected");
    }
}
