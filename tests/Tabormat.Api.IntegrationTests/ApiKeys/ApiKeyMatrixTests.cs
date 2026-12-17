using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using UglyToad.PdfPig;

namespace Tabormat.Api.IntegrationTests.ApiKeys;

/// <summary>
/// Every row of the authorization matrix sent with a key of the REST API instead of the JWT: what the marks of the endpoint promise (<see cref="ApiKeyAllowedAttribute"/>,
/// <see cref="ApiKeySensitiveAttribute"/>) is what a key really gets, and where a key is admitted it gets exactly what its organizer would, so another tenant's key is refused like the other tenant. The
/// application of the scenario carries a marker in every sensitive field; an answer to a key without the sensitive data never holds one.
/// </summary>
public class ApiKeyMatrixTests
{
    // Fictitious birth numbers of children who do not exist; the second one is only in free texts.
    private const string ChildBirthNumber = "140503/0033";
    private const string BirthNumberInText = "150610/0013";

    private static readonly string[] Markers =
    [
        ChildBirthNumber, BirthNumberInText, "ZNACKA-POJISTOVNA", "ZNACKA-ZDRAVI", "ZNACKA-RODIC", "ZNACKA-ADRESA1", "ZNACKA-ADRESA2", "ZNACKA-ODPOVED", "ZNACKA-DOPRAVA", "ZNACKA-ODJEZD",
        "ZNACKA-ZADOST", "ZNACKA-NOVAPOJ", "ZNACKA-ROZHODNUTI", "ZNACKA-HISTORIE", "ZNACKA-HTML",
    ];

    private TabormatApiFactory _factory = null!;
    private AuthzScenario _scenario = null!;
    private Dictionary<string, (ApiKeyAllowedAttribute? Allowed, bool Sensitive)> _endpoints = null!;
    private HttpClient _everything = null!;
    private HttpClient _writerWithoutSensitive = null!;
    private HttpClient _reader = null!;
    private HttpClient _foreign = null!;

    private sealed class RefusingMailboxTester : IMailboxTester
    {
        public Task<MailboxTestResult> TestAsync(MailboxConnection connection, bool includeBaseline, CancellationToken cancellationToken = default) =>
            Task.FromResult(MailboxTestResult.Failed(MailboxFailureCategories.ConnectionFailed));
    }

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _factory = new TabormatApiFactory(
            new Dictionary<string, string?> { ["MailSecurity:AllowPrivateHosts"] = "true" },
            services => services.Replace(ServiceDescriptor.Singleton<IMailboxTester>(new RefusingMailboxTester())));
        _scenario = await AuthzScenario.BuildAsync(_factory);
        await PutMarkersAsync();

        _endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["ANY"]).Select(verb => (Key: AuthzRow.EndpointKey(verb, endpoint.RoutePattern.RawText ?? ""), endpoint)))
            .DistinctBy(entry => entry.Key)
            .ToDictionary(entry => entry.Key, entry => (entry.endpoint.Metadata.GetMetadata<ApiKeyAllowedAttribute>(), entry.endpoint.Metadata.GetMetadata<ApiKeySensitiveAttribute>() is not null));

        var organizer = _scenario.SessionOf(Actor.OrganizerA);
        _everything = _factory.ClientWithKey((await organizer.CreateApiKeyAsync(ApiKeyAccess.Write, sensitiveData: true)).Secret);
        _writerWithoutSensitive = _factory.ClientWithKeyHeader((await organizer.CreateApiKeyAsync(ApiKeyAccess.Write)).Secret);
        _reader = _factory.ClientWithKey((await organizer.CreateApiKeyAsync(ApiKeyAccess.Read)).Secret);
        _foreign = _factory.ClientWithKey((await _scenario.SessionOf(Actor.OrganizerB).CreateApiKeyAsync(ApiKeyAccess.Write, sensitiveData: true)).Secret);
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _everything?.Dispose();
        _writerWithoutSensitive?.Dispose();
        _reader?.Dispose();
        _foreign?.Dispose();
        _factory.Dispose();
    }

    private static IEnumerable<TestCaseData> Rows() => AuthzMatrix.Rows.Select(row => new TestCaseData(row).SetName($"Key {row}"));

    [TestCaseSource(nameof(Rows))]
    public async Task AKey_GetsWhatTheMarksOfTheEndpointSay_AndNothingOfAnotherTenant(AuthzRow row)
    {
        var (allowed, sensitive) = _endpoints[row.Key];
        var owner = row.ExpectationFor(Actor.OrganizerA);
        var closed = Expectation.Refusal(403, ApiKeyGuardMiddleware.NotAllowedError);
        var writes = allowed?.Access == ApiKeyAccess.Write;
        var failures = new List<string>();

        await CheckAsync("the key with everything", _everything, allowed is null ? closed : owner);
        await CheckAsync("the key of another organizer", _foreign, allowed is null ? closed : row.ExpectationFor(Actor.OrganizerB));
        await CheckAsync("the reading key", _reader,
            allowed is null ? closed : writes ? Expectation.Refusal(403, ApiKeyGuardMiddleware.ReadOnlyError) : sensitive ? Expectation.Refusal(403, ApiKeyGuardMiddleware.SensitiveDataError) : owner, noMarkers: true);
        await CheckAsync("the writing key without the sensitive data", _writerWithoutSensitive,
            allowed is null ? closed : sensitive ? Expectation.Refusal(403, ApiKeyGuardMiddleware.SensitiveDataError) : owner, noMarkers: true);

        Assert.That(failures, Is.Empty, $"{row}\n" + string.Join("\n", failures));

        async Task CheckAsync(string who, HttpClient client, Expectation expected, bool noMarkers = false)
        {
            var reply = await SendAsync(client, row);
            if (!expected.Matches(reply))
            {
                failures.Add($"{who}: expected {expected.Description}, got {reply.Status} {reply.Text[..Math.Min(reply.Text.Length, 160)]}");
            }

            if (noMarkers && Markers.Where(marker => Holds(reply, marker)).ToList() is { Count: > 0 } leaked)
            {
                failures.Add($"{who}: the answer holds {string.Join(", ", leaked)}");
            }
        }
    }

    /// <summary>The control of the markers: they are in the answers the keys without the sensitive data were asked about, and a key with it reads every one of them.</summary>
    [Test]
    public async Task AKeyWithTheSensitiveData_ReadsEveryMarker()
    {
        var answers = new List<Reply>();
        foreach (var row in AuthzMatrix.Rows.Where(row => row.Verb == HttpMethod.Get && _endpoints[row.Key] is { Allowed: not null, Sensitive: false } && row.Allowed.Contains(Actor.OrganizerA)))
        {
            answers.Add(await SendAsync(_everything, row));
        }

        Assert.That(Markers.Where(marker => !answers.Any(answer => Holds(answer, marker))), Is.Empty);
    }

    /// <summary>The control of the PDFs: the search reads them. The printed application, closed to a key without the sensitive data, holds the markers; the lists it may print do not.</summary>
    [Test]
    public async Task ThePrintedLists_HaveNoSensitiveData_AndThePrintedApplicationDoes()
    {
        var campId = _scenario.Shared("camp");
        var printForm = await GetAsync(_everything, $"/api/applications/{_scenario.Shared("application")}/print-form");
        var entryList = await GetAsync(_reader, $"/api/camps/{campId}/check-in/pdf?mode=entry");
        var returnList = await GetAsync(_reader, $"/api/camps/{campId}/check-in/pdf?mode=return");

        Assert.Multiple(() =>
        {
            Assert.That(Markers.Where(marker => Holds(printForm, marker)), Does.Contain(ChildBirthNumber).And.Contain("ZNACKA-ZDRAVI"));
            Assert.That(PdfText(entryList), Does.Contain("Nástupní kontrola").And.Contain("Dítě"));
            Assert.That(Markers.Where(marker => Holds(entryList, marker) || Holds(returnList, marker)), Is.Empty);
        });

        static async Task<Reply> GetAsync(HttpClient client, string path)
        {
            using var response = await client.GetAsync(path);
            return new Reply((int)response.StatusCode, await response.Content.ReadAsByteArrayAsync());
        }
    }

    private static bool Holds(Reply reply, string marker) =>
        reply.Text.Contains(marker, StringComparison.Ordinal) || reply.ArchiveText().Contains(marker, StringComparison.Ordinal) || PdfText(reply).Contains(marker, StringComparison.Ordinal);

    /// <summary>The words of a PDF (its streams are compressed, so a marker is not in the bytes), else empty.</summary>
    private static string PdfText(Reply reply)
    {
        if (!reply.Bytes.AsSpan().StartsWith("%PDF"u8))
        {
            return "";
        }

        using var document = PdfDocument.Open(reply.Bytes);
        return string.Join(' ', document.GetPages().SelectMany(page => page.GetWords()).Select(word => word.Text));
    }

    private async Task<Reply> SendAsync(HttpClient client, AuthzRow row)
    {
        var context = new AuthzContext(_scenario);
        using var request = new HttpRequestMessage(row.Verb, "/" + await context.ResolveAsync(row.Route));
        if (row.Body is not null)
        {
            request.Content = await row.Body(context);
        }

        using var response = await client.SendAsync(request);
        return new Reply((int)response.StatusCode, await response.Content.ReadAsByteArrayAsync());
    }

    /// <summary>A marker into every sensitive field of the application of the scenario, and a birth number into the free texts of the application and of the mailbox.</summary>
    private async Task PutMarkersAsync()
    {
        var applicationId = Guid.Parse(_scenario.Shared("application"));
        var fieldId = Guid.Parse(_scenario.Shared("customField"));
        var emailId = Guid.Parse(_scenario.Shared("inboxEmail"));
        await _factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var child = db.ChildInfos.Single(c => c.ApplicationId == applicationId);
            child.BirthNumber = ChildBirthNumber;
            child.HealthInsuranceCompanyId = null;
            child.HealthInsuranceCompanyOther = "ZNACKA-POJISTOVNA";
            child.HealthRestrictions = "ZNACKA-ZDRAVI";
            db.ApplicationConsents.Single(c => c.ApplicationId == applicationId).ParentNote = "ZNACKA-RODIC";
            db.PrimaryGuardians.Single(g => g.ApplicationId == applicationId).Address = "ZNACKA-ADRESA1";
            var second = db.SecondaryGuardians.SingleOrDefault(g => g.ApplicationId == applicationId);
            if (second is null)
            {
                second = new SecondaryGuardian { Id = Guid.NewGuid(), ApplicationId = applicationId, FirstName = "Petr", LastName = "Zkušební", CreatedAt = now };
                db.SecondaryGuardians.Add(second);
            }

            second.Address = "ZNACKA-ADRESA2";
            db.CustomFields.Single(f => f.Id == fieldId).IsSensitive = true;
            db.CustomFieldValues.Add(new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = applicationId, CustomFieldId = fieldId, StringValue = "ZNACKA-ODPOVED", CreatedAt = now, UpdatedAt = now });
            db.ApplicationLogistics.Add(new ApplicationLogistics
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, Note = "ZNACKA-DOPRAVA", EarlyPickupStatus = EarlyPickupStatus.Requested, EarlyPickupReason = "ZNACKA-ODJEZD",
                EarlyPickupDate = now.Date.AddDays(30), EarlyPickupTime = new TimeOnly(10, 0), EarlyPickupRequestedAt = now, CreatedAt = now, UpdatedAt = now,
            });
            db.ApplicationChangeRequests.Add(new ApplicationChangeRequest
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, RequestedByUserId = _scenario.ParentA.UserId, Status = ChangeRequestStatus.Pending, Note = "ZNACKA-ZADOST",
                BirthNumber = BirthNumberInText, BirthNumberRequested = true, HealthInsuranceCompanyOther = "ZNACKA-NOVAPOJ", HealthInsuranceRequested = true, CreatedAt = now,
            });
            db.ApplicationChangeRequests.Add(new ApplicationChangeRequest
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, RequestedByUserId = _scenario.ParentA.UserId, Status = ChangeRequestStatus.Rejected, FirstName = "Jiné", DecisionNote = "ZNACKA-ROZHODNUTI",
                CreatedAt = now.AddDays(-1), DecidedAt = now,
            });
            db.ApplicationChangeLogs.Add(new ApplicationChangeLog
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, ChangedAt = now, Actor = ChangeActor.Parent, ActorUserId = _scenario.ParentA.UserId, FieldKey = $"customField:{fieldId}",
                FieldLabel = "Alergie", OldValue = "nic", NewValue = "ZNACKA-HISTORIE",
            });
            var email = db.InboundEmails.Single(e => e.Id == emailId);
            email.Subject = $"Rodné číslo {BirthNumberInText}";
            email.TextBody = $"Dobrý den, posílám rodné číslo {BirthNumberInText}.";
            email.Preview = email.TextBody;
            email.HtmlBody = $"<p>ZNACKA-HTML</p><p>Posílám rodné číslo {BirthNumberInText.Replace("/", "<b>/</b>")}.</p>";
            await db.SaveChangesAsync();
        });
    }
}
