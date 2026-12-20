using System.Net;
using System.Net.Http.Json;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Api.IntegrationTests.Authz;

/// <summary>
/// B4: every protected controller action is exercised over HTTP as anonymous, as an actor with the wrong role, as a
/// foreign tenant, as its owner and as the admin (the rows are in <see cref="AuthzMatrix"/>), and a sweep over the
/// endpoints of the running API fails when a new action has no row. One PostgreSQL container and one scenario
/// (<see cref="AuthzScenario"/>) serve all rows.
/// </summary>
public class AuthorizationMatrixTests
{
    private static readonly Actor[] ActorOrder = [Actor.Anonymous, Actor.ParentA, Actor.ParentB, Actor.OrganizerB, Actor.Viewer, Actor.Leader, Actor.OrganizerA, Actor.Admin];

    private string _uploads = null!;
    private TabormatApiFactory _factory = null!;
    private AuthzScenario _scenario = null!;

    private sealed class RefusingMailboxTester : IMailboxTester
    {
        public Task<MailboxTestResult> TestAsync(MailboxConnection connection, bool includeBaseline, CancellationToken cancellationToken = default) =>
            Task.FromResult(MailboxTestResult.Failed(MailboxFailureCategories.ConnectionFailed));
    }

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _uploads = Path.Combine(Path.GetTempPath(), $"tabormat-it-authz-{Guid.NewGuid():N}");
        // The mailbox rows save a mailbox on a loopback address and test it: the private host is allowed (the dev/e2e relaxation) and the tester never
        // connects anywhere (the rows prove who may use the endpoints, not the connection).
        _factory = new TabormatApiFactory(
            new Dictionary<string, string?> { ["FileStorage:BasePath"] = _uploads, ["MailSecurity:AllowPrivateHosts"] = "true" },
            services => services.Replace(ServiceDescriptor.Singleton<IMailboxTester>(new RefusingMailboxTester())));
        _scenario = await AuthzScenario.BuildAsync(_factory);
        await _scenario.AddTeamAsync();
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _factory.Dispose();
        if (Directory.Exists(_uploads))
        {
            Directory.Delete(_uploads, recursive: true);
        }
    }

    private static IEnumerable<TestCaseData> MatrixRows() =>
        AuthzMatrix.Rows.Select(row => new TestCaseData(row).SetName(row.ToString()));

    [TestCaseSource(nameof(MatrixRows))]
    public async Task Endpoint_AdmitsItsOwnersAndRefusesEveryoneElse(AuthzRow row)
    {
        var failures = new List<string>();
        foreach (var actor in ActorOrder)
        {
            var expected = row.ExpectationFor(actor);
            var reply = await SendAsync(actor, row.Verb, row.Route, row.Body);
            if (!expected.Matches(reply))
            {
                failures.Add($"{actor}: expected {expected.Description}, got {reply.Status} {Truncate(reply.Text)}");
            }
        }

        Assert.That(failures, Is.Empty, $"{row}{(row.Note is null ? "" : $" ({row.Note})")}\n" + string.Join("\n", failures));
    }

    [Test]
    public async Task Team_SeesOnlyItsPartOfSharedResponses()
    {
        var campId = _scenario.Shared("camp");
        var applicationId = _scenario.Shared("application");
        var leader = _scenario.ClientOf(Actor.Leader);
        var owner = _scenario.OrganizerA.Client;
        var applicationUrl = $"/api/applications/{applicationId}";
        var ownerDetail = await owner.GetFromJsonAsync<ApplicationDetailResponse>(applicationUrl);
        var leaderDetail = await leader.GetFromJsonAsync<ApplicationDetailResponse>(applicationUrl);
        Assert.That(ownerDetail!.Invoice, Is.Not.Null);
        Assert.That(leaderDetail!.Invoice, Is.Null);
        Assert.That(leaderDetail.Payment, Is.Null);
        Assert.That(leaderDetail.ChildSummary?.FirstName, Is.EqualTo(ownerDetail.ChildSummary?.FirstName));

        var participants = await leader.GetFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>($"/api/camps/{campId}/participants");
        Assert.That(participants!.Items, Is.Not.Empty);
        Assert.That(participants.Items.All(p => p.IsPaid is null), Is.True);
        var viewerCamps = await _scenario.ClientOf(Actor.Viewer).GetStringAsync($"/api/organizers/{_scenario.Shared("organizer")}/camps");
        Assert.That(viewerCamps, Does.Not.Contain(AuthzScenario.ChildFirstName));
        Assert.That(viewerCamps, Does.Not.Contain(_scenario.ParentA.Email));
        Assert.That(viewerCamps, Does.Not.Contain(applicationId));
    }

    private static IEnumerable<TestCaseData> NestedIdRows() =>
        AuthzMatrix.NestedIdRows.Select(row => new TestCaseData(row).SetName(row.ToString()));

    [TestCaseSource(nameof(NestedIdRows))]
    public async Task ForeignIdUnderOwnParent_IsRefusedOrIgnored(AuthzNestedRow row)
    {
        var reply = await SendAsync(row.Actor, row.Verb, row.Route, row.Body);

        Assert.That(row.Expected.Matches(reply), Is.True,
            $"{row}: expected {row.Expected.Description}, got {reply.Status} {Truncate(reply.Text)}");
    }

    private async Task<Reply> SendAsync(Actor actor, HttpMethod verb, string route, Func<AuthzContext, Task<HttpContent>>? body)
    {
        var context = new AuthzContext(_scenario);
        using var request = new HttpRequestMessage(verb, "/" + await context.ResolveAsync(route));
        if (body is not null)
        {
            request.Content = await body(context);
        }
        using var response = await _scenario.ClientOf(actor).SendAsync(request);
        if (actor != Actor.OrganizerA && route.Contains("{mcpGrant!}", StringComparison.Ordinal))
        {
            // A refused disconnect must leave the grant live, but the next row needs room under the per-user cap.
            using var cleanup = await _scenario.OrganizerA.Client.DeleteAsync($"/api/mcp/grants/{await context.IdAsync("mcpGrant!")}");
            await CampFlow.EnsureAsync(cleanup, HttpStatusCode.NoContent, "disconnect the throwaway grant as its owner");
        }
        return new Reply((int)response.StatusCode, await response.Content.ReadAsByteArrayAsync());
    }

    private static string Truncate(string text) => text.Length <= 160 ? text : text[..160] + "…";

    // The matrix row of GET health-insurance-companies only proves that the endpoint needs a sign-in. That includeInactive
    // is an admin-only switch is decided inside the service: a caller who is not the admin still gets the active list.
    [Test]
    public async Task HealthInsuranceCompanies_InactiveEntries_AreOnlyListedForTheAdmin()
    {
        var inactive = $"Neaktivní {Guid.NewGuid():N}";
        await _factory.WithDbAsync(async db =>
        {
            db.HealthInsuranceCompanies.Add(new HealthInsuranceCompany
            {
                Id = Guid.NewGuid(),
                Code = Guid.NewGuid().ToString("N")[..12],
                Name = inactive,
                IsActive = false,
            });
            await db.SaveChangesAsync();
        });

        var visibleTo = new List<Actor>();
        foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA, Actor.Admin })
        {
            using var response = await _scenario.ClientOf(actor).GetAsync("/api/health-insurance-companies?includeInactive=true");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), actor.ToString());
            if ((await response.Content.ReadAsStringAsync()).Contains(inactive, StringComparison.Ordinal))
            {
                visibleTo.Add(actor);
            }
        }

        Assert.That(visibleTo, Is.EqualTo(new[] { Actor.Admin }));
    }

    [Test]
    public void EveryEndpoint_HasARow_OrAnExplicitAllowListEntry()
    {
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["ANY"])
                .Select(verb => (
                    Key: AuthzRow.EndpointKey(verb, endpoint.RoutePattern.RawText ?? ""),
                    Anonymous: endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null,
                    Policies: string.Join(",", endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                        .Select(data => data.Policy ?? "").Distinct().Order()))))
            .Distinct()
            .ToList();
        var declaredPolicies = endpoints.Where(e => !e.Anonymous).ToLookup(e => e.Key, e => e.Policies);
        var protectedKeys = endpoints.Where(e => !e.Anonymous).Select(e => e.Key).ToHashSet();
        var anonymousKeys = endpoints.Where(e => e.Anonymous).Select(e => e.Key).ToHashSet();
        var rowKeys = AuthzMatrix.Rows.Select(r => r.Key).ToHashSet();
        var elsewhereKeys = AuthzMatrix.CoveredElsewhere.Keys.ToHashSet();
        var anonymousListed = AuthzMatrix.AnonymousByDesign.Keys.ToHashSet();

        Assert.Multiple(() =>
        {
            Assert.That(endpoints.Count(e => !e.Anonymous), Is.GreaterThan(100), "the sweep must see the controller actions");
            Assert.That(protectedKeys.Where(k => !rowKeys.Contains(k) && !elsewhereKeys.Contains(k)).Order(), Is.Empty,
                "protected endpoint without a matrix row: add a row to AuthzMatrix.Rows (or, with a reason, to CoveredElsewhere)");
            Assert.That(anonymousKeys.Where(k => !anonymousListed.Contains(k)).Order(), Is.Empty,
                "anonymous endpoint that is not listed: a new public endpoint needs a reason in AuthzMatrix.AnonymousByDesign");
            Assert.That(rowKeys.Concat(elsewhereKeys).Where(k => !protectedKeys.Contains(k)).Order(), Is.Empty,
                "row or CoveredElsewhere entry for a route that is not a protected endpoint any more (renamed, removed or made anonymous)");
            Assert.That(anonymousListed.Where(k => !anonymousKeys.Contains(k)).Order(), Is.Empty,
                "AnonymousByDesign entry for a route that is not an anonymous endpoint any more");
            // A weakened policy is often masked by the ownership check of the service (both answer 403), so the declared
            // gate of every row is pinned directly.
            Assert.That(AuthzMatrix.Rows
                    .Where(r => declaredPolicies[r.Key].Any(policies => policies != r.DeclaredPolicy))
                    .Select(r => $"{r}: the row says {r.Gate}, the endpoint declares '{string.Join("' / '", declaredPolicies[r.Key])}'"),
                Is.Empty,
                "the [Authorize] policy of an endpoint changed: fix the endpoint, or the Gate of its row if the change is intended");
        });
    }
}
