using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-145: who comes how. The table of participants, the exports, the overview "Kdo jak přijede" (screen data and PDF) and the readiness say what each application chose and who still has to choose;
// none of them carries the note or the adults who may collect a child (D-146).
public class TransportOverviewTests
{
    private const string SecretNote = "Poznámka-jen-pro-pořadatele-v-detailu";
    private const string PersonName = "Marie Testovací-Vyzvedávací";
    private const string PersonPhone = "+420 601 234 567";

    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        });
        _organizer = await _factory.RegisterReadyOrganizerAsync();
    }

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<TransportOptionResponse> CreateOptionAsync(Guid campId, TransportDirection direction, string name)
    {
        var response = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/transport-options",
            new CreateTransportOptionRequest { Direction = direction, Name = name, Place = "Florenc", Time = new TimeOnly(7, 30) });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "transport option");
        return (await response.Content.ReadFromJsonAsync<TransportOptionResponse>())!;
    }

    private static async Task<T> GetAsync<T>(ApiSession session, string url)
    {
        var response = await session.Client.GetAsync(url);
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<(ApiSession Parent, Guid ApplicationId)> SubmitAsync(Guid campId, UpdateApplicationLogisticsRequest? choice)
    {
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        if (choice is not null)
        {
            await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/logistics", choice), HttpStatusCode.OK, "choose");
        }

        return (parent, applicationId);
    }

    private sealed record World(Guid CampId, TransportOptionResponse Bus, TransportOptionResponse Back, Guid Chose, Guid Own, Guid Nothing);

    /// <summary>An event with a bus there and a bus back: one child on the bus there and own transport back, one on its own both ways, one that chose nothing.</summary>
    private async Task<World> BuildWorldAsync()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var bus = await CreateOptionAsync(campId, TransportDirection.Outbound, "Autobus z Prahy");
        var back = await CreateOptionAsync(campId, TransportDirection.Return, "Autobus do Prahy");
        var (_, chose) = await SubmitAsync(campId, new UpdateApplicationLogisticsRequest
        {
            OutboundOptionId = bus.Id,
            ReturnOwnTransport = true,
            Note = SecretNote,
            AuthorizedPersons = [new AuthorizedPersonDto { Name = PersonName, Relationship = "babička", Phone = PersonPhone }],
        });
        var (_, own) = await SubmitAsync(campId, new UpdateApplicationLogisticsRequest { OutboundOwnTransport = true, ReturnOwnTransport = true });
        var (_, nothing) = await SubmitAsync(campId, null);
        return new World(campId, bus, back, chose, own, nothing);
    }

    [Test]
    public async Task TheTable_SaysWhatEachApplicationChose_AndWhoStillHasToChoose_WithoutTheNoteOrTheAdults()
    {
        var world = await BuildWorldAsync();

        var page = await GetAsync<PaginatedResponse<ParticipantListItemResponse>>(_organizer, $"/api/camps/{world.CampId}/participants?page=1&pageSize=100");

        var rows = page.Items.ToDictionary(r => r.ApplicationId);
        Assert.Multiple(() =>
        {
            Assert.That(rows[world.Chose].TransportOutbound, Is.EqualTo("Autobus z Prahy, 07:30"));
            Assert.That(rows[world.Chose].TransportOutboundKey, Is.EqualTo(world.Bus.Id.ToString()));
            Assert.That(rows[world.Chose].TransportReturn, Is.EqualTo(TransportLabels.Own));
            Assert.That(rows[world.Chose].TransportMissing, Is.False);
            Assert.That(rows[world.Nothing].TransportOutbound, Is.Null);
            Assert.That(rows[world.Nothing].TransportMissing, Is.True);
        });
        var raw = await _organizer.Client.GetStringAsync($"/api/camps/{world.CampId}/participants?page=1&pageSize=100");
        Assert.That(raw, Does.Not.Contain(SecretNote).And.Not.Contain(PersonName).And.Not.Contain("601 234 567"));
    }

    [Test]
    public async Task TheCsvExport_HasTheTwoColumns_WithoutTheNoteOrTheAdults_AndAnEventWithoutOptionsKeepsItsColumns()
    {
        var world = await BuildWorldAsync();
        var plainCampId = await _organizer.CreateOpenCampAsync();

        var csv = await _organizer.Client.GetStringAsync($"/api/camps/{world.CampId}/participants/export");
        var plain = await _organizer.Client.GetStringAsync($"/api/camps/{plainCampId}/participants/export");

        Assert.Multiple(() =>
        {
            Assert.That(csv, Does.Contain("Doprava tam").And.Contain("Doprava zpět").And.Contain("Autobus z Prahy, 07:30").And.Contain(TransportLabels.Own));
            Assert.That(csv, Does.Not.Contain(SecretNote).And.Not.Contain(PersonName).And.Not.Contain("601 234 567"));
            Assert.That(plain, Does.Not.Contain("Doprava"));
        });
    }

    [Test]
    public async Task TheOverview_GroupsTheChildren_ForTheOrganizerAndTheAdmin_WithoutTheNoteOrTheAdults()
    {
        var world = await BuildWorldAsync();
        var admin = await _factory.LoginAdminAsync();

        var forOrganizer = await GetAsync<TransportOverviewResponse>(_organizer, $"/api/camps/{world.CampId}/transport-overview");
        var forAdmin = await GetAsync<TransportOverviewResponse>(admin, $"/api/camps/{world.CampId}/transport-overview");

        Assert.Multiple(() =>
        {
            Assert.That(forOrganizer.ApplicationCount, Is.EqualTo(3));
            Assert.That(forOrganizer.Groups.Select(g => (g.Direction, g.Kind, g.Children.Count)), Is.EqualTo(new[]
            {
                (TransportDirection.Outbound, TransportOverviewGroupKind.Option, 1),
                (TransportDirection.Outbound, TransportOverviewGroupKind.Own, 1),
                (TransportDirection.Outbound, TransportOverviewGroupKind.NotChosen, 1),
                (TransportDirection.Return, TransportOverviewGroupKind.Option, 0),
                (TransportDirection.Return, TransportOverviewGroupKind.Own, 2),
                (TransportDirection.Return, TransportOverviewGroupKind.NotChosen, 1),
            }));
            Assert.That(forAdmin.Groups, Has.Count.EqualTo(forOrganizer.Groups.Count));
        });
        var raw = await _organizer.Client.GetStringAsync($"/api/camps/{world.CampId}/transport-overview");
        Assert.That(raw, Does.Not.Contain(SecretNote).And.Not.Contain(PersonName).And.Not.Contain("601 234 567"));
    }

    [Test]
    public async Task ThePdf_IsServed_ToTheOrganizer_AndSaysNoTransportForAnEventWithoutOptions()
    {
        var world = await BuildWorldAsync();
        var plainCampId = await _organizer.CreateOpenCampAsync();

        var withTransport = await _organizer.Client.GetAsync($"/api/camps/{world.CampId}/transport-overview/pdf");
        var withoutTransport = await _organizer.Client.GetAsync($"/api/camps/{plainCampId}/transport-overview/pdf");

        Assert.Multiple(() =>
        {
            Assert.That(withTransport.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(withTransport.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
            Assert.That(withoutTransport.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
        var bytes = await withTransport.Content.ReadAsByteArrayAsync();
        Assert.That(System.Text.Encoding.ASCII.GetString(bytes, 0, 5), Is.EqualTo("%PDF-"));
    }

    [Test]
    public async Task TheOverview_IsRefusedToAForeignOrganizer_AndToAParent()
    {
        var world = await BuildWorldAsync();
        var foreignOrganizer = await _factory.RegisterReadyOrganizerAsync();
        var (parent, _) = await SubmitAsync(world.CampId, null);

        var foreign = await foreignOrganizer.Client.GetAsync($"/api/camps/{world.CampId}/transport-overview");
        var foreignPdf = await foreignOrganizer.Client.GetAsync($"/api/camps/{world.CampId}/transport-overview/pdf");
        var asParent = await parent.Client.GetAsync($"/api/camps/{world.CampId}/transport-overview");

        Assert.Multiple(() =>
        {
            Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(foreignPdf.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task TheReadiness_LacksTheChoice_ThenDoesNot_AndAnEventWithoutOptionsAsksForNothing()
    {
        var world = await BuildWorldAsync();
        var plainCampId = await _organizer.CreateOpenCampAsync();
        var (_, plain) = await SubmitAsync(plainCampId, null);

        var before = await GetAsync<ApplicationReadinessResponse>(_organizer, $"/api/applications/{world.Nothing}/readiness");
        var chose = await GetAsync<ApplicationReadinessResponse>(_organizer, $"/api/applications/{world.Chose}/readiness");
        var plainReadiness = await GetAsync<ApplicationReadinessResponse>(_organizer, $"/api/applications/{plain}/readiness");

        Assert.Multiple(() =>
        {
            Assert.That(before.Items.Single(i => i.Kind == ReadinessItemKind.TransportMissing).Severity, Is.EqualTo(ReadinessSeverity.Missing));
            Assert.That(chose.Items.Select(i => i.Kind), Has.None.EqualTo(ReadinessItemKind.TransportMissing));
            Assert.That(plainReadiness.Items.Select(i => i.Kind), Has.None.EqualTo(ReadinessItemKind.TransportMissing));
        });
    }
}
