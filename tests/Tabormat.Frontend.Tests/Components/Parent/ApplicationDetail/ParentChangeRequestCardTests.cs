using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>
/// "Požádat o opravu" (D-144): the name, the date of birth, the birth number and the insurance company of a sent application are asked for, not written. The card lists the requests (never a
/// birth number), offers the form while none waits, sends only what the parent filled in and lets him take a waiting request back.
/// </summary>
[TestFixture]
public class ParentChangeRequestCardTests
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid InsurerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private int _changed;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _changed = 0;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ParentChangeRequestCard> Render(params (string Key, ApplicationFieldMode Mode)[] fields)
    {
        var cut = _ctx.Render<ParentChangeRequestCard>(p => p
            .Add(x => x.ApplicationId, ApplicationId)
            .Add(x => x.Fields, ApplicationFieldModes.FromResponse(ApplicationWizardTestData.Modes(fields)))
            .Add(x => x.OnChanged, EventCallback.Factory.Create(this, () => _changed++)));
        cut.WaitForState(() => cut.FindAll("[data-change-request-card] [data-open-change-request], [data-change-request-waiting], [data-change-request-card] [role='alert']").Count > 0, TimeSpan.FromSeconds(5));
        return cut;
    }

    private static ChangeRequestResponse Request(ChangeRequestStatus status, string? note = null, string? decisionNote = null) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = ApplicationId, Status = status, Note = note, DecisionNote = decisionNote, CreatedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc),
        Fields =
        [
            new ChangeRequestFieldResponse { Key = "lastName", Label = "Příjmení", RequestedValue = "Nováková" },
            new ChangeRequestFieldResponse { Key = "birthNumber", Label = "Rodné číslo", ValuesHidden = true },
        ],
    };

    private static IElement FieldOf(IRenderedComponent<ParentChangeRequestCard> cut, string label)
    {
        var labelElement = cut.Find("[data-change-request-form]").QuerySelectorAll("label").First(l => l.TextContent.Replace("*", string.Empty).Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    [Test]
    public void OtherInsurance_IsRequiredAndSentWithoutAnId()
    {
        var cut = Render();
        cut.Find("[data-open-change-request]").Click();
        FieldOf(cut, "Zdravotní pojišťovna").Change("other");
        cut.Find("[data-send-change-request]").Click();
        Assert.That(_apiClient.Sent, Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Vyplňte název jiné pojišťovny"));

        FieldOf(cut, "Název jiné pojišťovny").Input("Zahraniční pojišťovna");
        cut.Find("[data-send-change-request]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Sent, Has.Count.EqualTo(1)));
        var body = _apiClient.Sent.Single().Body;
        Assert.That(body.HealthInsuranceCompanyId, Is.Null);
        Assert.That(body.HealthInsuranceCompanyOther, Is.EqualTo("Zahraniční pojišťovna"));
    }

    [Test]
    public void WithoutRequests_OffersTheButton_AndTheFormOpensOnlyOnClick()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-change-request-form]"), Is.Empty);
        cut.Find("[data-open-change-request]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-change-request-form]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-open-change-request]"), Is.Empty);
        });
    }

    [Test]
    public void TheList_NamesTheFields_NeverAValue_AndShowsTheOrganizersNoteOfARejection()
    {
        _apiClient.Requests =
        [
            Request(ChangeRequestStatus.Rejected, note: "Překlep.", decisionNote: "Nesedí s kartou pojišťovny."),
            Request(ChangeRequestStatus.Approved),
        ];

        var cut = Render();

        var items = cut.FindAll("[data-change-request-list] > li");
        Assert.Multiple(() =>
        {
            Assert.That(items, Has.Count.EqualTo(2));
            Assert.That(items[0].TextContent, Does.Contain("Zamítnuto").And.Contain("příjmení, rodné číslo").And.Contain("Nesedí s kartou pojišťovny."));
            Assert.That(items[1].TextContent, Does.Contain("Schváleno"));
            Assert.That(cut.Markup, Does.Not.Contain("Nováková"), "the requested values are not repeated in the list");
            Assert.That(cut.FindAll("[data-withdraw-request]"), Is.Empty);
            Assert.That(cut.FindAll("[data-open-change-request]"), Has.Count.EqualTo(1), "decided requests do not block a new one");
        });
    }

    [Test]
    public void AWaitingRequest_CanBeTakenBack_AndBlocksANewOne()
    {
        var waiting = Request(ChangeRequestStatus.Pending);
        _apiClient.Requests = [waiting];

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-change-request-waiting]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-open-change-request]"), Is.Empty);
        });

        cut.Find("[data-withdraw-request]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Withdrawn, Is.EqualTo(new[] { waiting.Id })));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Žádost je vzatá zpět." }));
            Assert.That(_changed, Is.EqualTo(1), "the tab reloads the history");
            Assert.That(cut.FindAll("[data-open-change-request]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Sending_SendsOnlyWhatWasFilledIn_ClearsTheNumber_AndTellsTheParent()
    {
        var cut = Render();
        cut.Find("[data-open-change-request]").Click();

        FieldOf(cut, "Příjmení").Input("  Nováková  ");
        FieldOf(cut, "Vysvětlení").Input("Překlep v matrice.");
        cut.Find("[data-send-change-request]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Sent, Has.Count.EqualTo(1)));
        var (applicationId, body) = _apiClient.Sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(applicationId, Is.EqualTo(ApplicationId));
            Assert.That(body.LastName, Is.EqualTo("Nováková"));
            Assert.That(body.FirstName, Is.Null);
            Assert.That(body.BirthNumber, Is.Null);
            Assert.That(body.DateOfBirth, Is.Null);
            Assert.That(body.HealthInsuranceCompanyId, Is.Null);
            Assert.That(body.Note, Is.EqualTo("Překlep v matrice."));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Žádost o opravu je odeslaná. Pořadatel ji vyřídí a dá vám vědět e-mailem." }));
            Assert.That(_changed, Is.EqualTo(1));
            Assert.That(cut.FindAll("[data-change-request-form]"), Is.Empty, "the form closes once the request is sent");
        });
    }

    [Test]
    public void TheBirthNumberAndTheInsurer_AreSent_AndTheBirthNumberDoesNotStayInTheForm()
    {
        var cut = Render();
        cut.Find("[data-open-change-request]").Click();

        Assert.That(FieldOf(cut, "Rodné číslo").GetAttribute("maxlength"), Is.EqualTo("20"));
        FieldOf(cut, "Rodné číslo").Input("111111/1111");
        FieldOf(cut, "Zdravotní pojišťovna").Change(InsurerId.ToString());
        cut.Find("[data-send-change-request]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Sent, Has.Count.EqualTo(1)));
        Assert.That(_apiClient.Sent.Single().Body.HealthInsuranceCompanyId, Is.EqualTo(InsurerId));
        Assert.That(_apiClient.Sent.Single().Body.BirthNumber, Is.EqualTo("111111/1111"));

        // The request waits now; once it is taken back the form opens again, empty.
        cut.Find("[data-withdraw-request]").Click();
        cut.WaitForElement("[data-open-change-request]").Click();
        Assert.That(FieldOf(cut, "Rodné číslo").GetAttribute("value") ?? string.Empty, Is.Empty, "a number typed once is not kept in the page");
    }

    [Test]
    public void FieldsTheEventHides_AreNotOfferedForACorrection()
    {
        var cut = Render((ApplicationFieldCatalog.ChildDateOfBirth, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.ChildInsurance, ApplicationFieldMode.Hidden));

        cut.Find("[data-open-change-request]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-change-request-form] label").Select(l => l.TextContent.Trim()), Has.None.StartsWith("Datum").And.None.StartsWith("Zdravotní").And.Some.StartsWith("Rodné číslo"));
            Assert.That(cut.Find("[data-change-request-card] p").TextContent.Trim(), Does.StartWith("Jméno, příjmení a rodné číslo dítěte"));
            Assert.That(cut.Find("[data-change-request-form]").TextContent, Does.Not.Contain("datum narození"), "the number does not fill in a date the event does not keep");
        });
    }

    [Test]
    public void ARefusedRequest_ShowsTheReasonInTheForm_AndKeepsTheForm()
    {
        _apiClient.SendException = ApiErrorResponses.ServiceError(400, "V žádosti není žádná změna proti tomu, co je v přihlášce.");
        var cut = Render();
        cut.Find("[data-open-change-request]").Click();

        cut.Find("[data-send-change-request]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-change-request-error]").TextContent, Does.Contain("není žádná změna")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-change-request-form]"), Has.Count.EqualTo(1));
            Assert.That(_notifications.SuccessMessages, Is.Empty);
            Assert.That(_changed, Is.EqualTo(0));
        });
    }

    [Test]
    public void AFailedLoad_ShowsTheError_AndNoForm()
    {
        _apiClient.LoadException = ApiErrorResponses.ServiceError(500, "Server selhal.");

        var cut = _ctx.Render<ParentChangeRequestCard>(p => p.Add(x => x.ApplicationId, ApplicationId));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Server selhal.")));
        Assert.That(cut.FindAll("[data-open-change-request]"), Is.Empty);
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public List<ChangeRequestResponse> Requests { get; set; } = [];
        public List<(Guid ApplicationId, CreateChangeRequestRequest Body)> Sent { get; } = [];
        public List<Guid> Withdrawn { get; } = [];
        public Exception? LoadException { get; set; }
        public Exception? SendException { get; set; }

        public override Task<ICollection<ChangeRequestResponse>> GetApplicationChangeRequestsAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            LoadException is null
                ? Task.FromResult<ICollection<ChangeRequestResponse>>(Requests.ToList())
                : Task.FromException<ICollection<ChangeRequestResponse>>(LoadException);

        public override Task<ICollection<HealthInsuranceCompanyResponse>> GetHealthInsuranceCompaniesAsync(bool? includeInactive = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<HealthInsuranceCompanyResponse>>([new HealthInsuranceCompanyResponse { Id = InsurerId, Code = "111", Name = "VZP" }]);

        public override Task<ChangeRequestResponse> CreateChangeRequestAsync(Guid applicationId, CreateChangeRequestRequest body, CancellationToken cancellationToken = default)
        {
            Sent.Add((applicationId, body));
            if (SendException is not null)
            {
                return Task.FromException<ChangeRequestResponse>(SendException);
            }

            var created = Request(ChangeRequestStatus.Pending);
            Requests.Insert(0, created);
            return Task.FromResult(created);
        }

        public override Task<ChangeRequestResponse> WithdrawChangeRequestAsync(Guid requestId, CancellationToken cancellationToken = default)
        {
            Withdrawn.Add(requestId);
            var request = Requests.Single(r => r.Id == requestId);
            request.Status = ChangeRequestStatus.Withdrawn;
            return Task.FromResult(request);
        }
    }
}
