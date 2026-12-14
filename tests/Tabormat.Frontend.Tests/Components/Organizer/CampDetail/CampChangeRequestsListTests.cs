using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>The waiting requests to correct a sent application, listed in the tab of the event (D-144); the decision is made in the application the row opens.</summary>
[TestFixture]
public class CampChangeRequestsListTests
{
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly Guid ApplicationId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<Tabormat.Frontend.Services.INotificationService>(new FakeNotificationService());
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<CampChangeRequestsList> Render() => _ctx.Render<CampChangeRequestsList>(p => p.Add(x => x.CampId, CampId));

    [Test]
    public void AsksForTheWaitingRequestsOfTheEvent()
    {
        Render();

        Assert.That(_apiClient.Asked.Single(), Is.EqualTo((CampId, (ChangeRequestStatus?)ChangeRequestStatus.Pending, (int?)1, (int?)20)));
    }

    [Test]
    public void Empty_SaysNothingWaits()
    {
        var cut = Render();

        cut.WaitForElement("[data-camp-change-requests-empty]");
        Assert.That(cut.Find("[data-camp-change-requests-empty]").TextContent, Does.Contain("Žádná žádost o opravu nečeká."));
    }

    [Test]
    public void Rows_NameTheChildAndTheFields_AndOpenTheApplication()
    {
        _apiClient.Items =
        [
            new ChangeRequestResponse
            {
                Id = Guid.NewGuid(), ApplicationId = ApplicationId, CampId = CampId, ChildName = "Ondřej Testový", Status = ChangeRequestStatus.Pending,
                CreatedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc),
                Fields =
                [
                    new ChangeRequestFieldResponse { Key = "lastName", Label = "Příjmení", CurrentValue = "Testovy", RequestedValue = "Testový" },
                    new ChangeRequestFieldResponse { Key = "birthNumber", Label = "Rodné číslo", ValuesHidden = true },
                ],
            },
        ];

        var cut = Render();

        var row = cut.WaitForElement("[data-camp-change-requests-list] li");
        Assert.Multiple(() =>
        {
            Assert.That(row.TextContent, Does.Contain("Ondřej Testový").And.Contain("příjmení, rodné číslo").And.Contain("06.05.2026 09:30"));
            Assert.That(row.TextContent, Does.Not.Contain("Testovy"), "the values are decided in the application");
            Assert.That(row.QuerySelector("[data-open-application]")!.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{CampId}/participants/{ApplicationId}"));
        });
    }

    [Test]
    public void WhenMoreWait_SaysHowManyAreShown()
    {
        _apiClient.Items = [new ChangeRequestResponse { Id = Guid.NewGuid(), ApplicationId = ApplicationId, CampId = CampId, Status = ChangeRequestStatus.Pending }];
        _apiClient.Total = 31;

        var cut = Render();

        cut.WaitForElement("[data-camp-change-requests-list]");
        Assert.That(cut.Markup, Does.Contain("Zobrazeno 1 z 31"));
    }

    [Test]
    public void AFailedLoad_ShowsTheError()
    {
        _apiClient.Failure = new HttpRequestException("down");

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru.")));
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public List<ChangeRequestResponse> Items { get; set; } = [];
        public int? Total { get; set; }
        public Exception? Failure { get; set; }
        public List<(Guid CampId, ChangeRequestStatus? Status, int? Page, int? PageSize)> Asked { get; } = [];

        public override Task<PaginatedResponseOfChangeRequestResponse> GetCampChangeRequestsAsync(
            Guid campId, ChangeRequestStatus? status = null, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            Asked.Add((campId, status, page, pageSize));
            return Failure is null
                ? Task.FromResult(new PaginatedResponseOfChangeRequestResponse { Items = Items, Page = page ?? 1, PageSize = pageSize ?? 20, TotalCount = Total ?? Items.Count })
                : Task.FromException<PaginatedResponseOfChangeRequestResponse>(Failure);
        }
    }
}
