using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>
/// The waiting request of a parent in the organizer's application (D-144): what is on file next to what is asked for, the birth number shown while it waits and hidden otherwise, approving,
/// and rejecting with a note the parent reads. Nothing is rendered while no request waits.
/// </summary>
[TestFixture]
public class ApplicationChangeRequestsCardTests
{
    private static readonly Guid ApplicationId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private int _decided;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _decided = 0;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ApplicationChangeRequestsCard> Render() => _ctx.Render<ApplicationChangeRequestsCard>(p => p
        .Add(x => x.ApplicationId, ApplicationId)
        .Add(x => x.OnDecided, EventCallback.Factory.Create(this, () => _decided++)));

    private static ChangeRequestResponse Pending(string? note = "Překlep v matrice.") => new()
    {
        Id = Guid.NewGuid(), ApplicationId = ApplicationId, Status = ChangeRequestStatus.Pending, Note = note, CreatedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc),
        Fields =
        [
            new ChangeRequestFieldResponse { Key = "lastName", Label = "Příjmení", CurrentValue = "Novak", RequestedValue = "Novák" },
            new ChangeRequestFieldResponse { Key = "birthNumber", Label = "Rodné číslo", CurrentValue = "OLD-VALUE", RequestedValue = "NEW-VALUE" },
        ],
    };

    [Test]
    public void WithoutAWaitingRequest_RendersNothing()
    {
        _apiClient.Requests = [Pending().With(ChangeRequestStatus.Approved)];

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Loads, Is.EqualTo(1)));
        Assert.That(cut.FindAll("[data-change-request]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Rodič žádá"));
    }

    [Test]
    public void AWaitingRequest_ShowsWhatIsOnFile_WhatIsAskedFor_AndTheParentsNote()
    {
        _apiClient.Requests = [Pending()];

        var cut = Render();

        cut.WaitForElement("[data-change-request='Pending']");
        var rows = cut.FindAll("[data-change-field]");
        Assert.Multiple(() =>
        {
            Assert.That(rows.Select(r => r.GetAttribute("data-change-field")), Is.EqualTo(new[] { "lastName", "birthNumber" }));
            Assert.That(rows[0].QuerySelector("[data-change-current]")!.TextContent, Is.EqualTo("Novak"));
            Assert.That(rows[0].QuerySelector("[data-change-requested]")!.TextContent, Is.EqualTo("Novák"));
            Assert.That(rows[1].QuerySelector("[data-change-requested]")!.TextContent, Is.EqualTo("NEW-VALUE"), "the organizer compares the number with the document");
            Assert.That(cut.Find("[data-change-request-note]").TextContent, Does.Contain("Překlep v matrice."));
        });
    }

    [Test]
    public void AHiddenValue_IsNotRendered()
    {
        var request = Pending();
        request.Fields.Last().ValuesHidden = true;
        request.Fields.Last().CurrentValue = null;
        request.Fields.Last().RequestedValue = null;
        _apiClient.Requests = [request];

        var cut = Render();

        cut.WaitForElement("[data-change-request='Pending']");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-change-field='birthNumber'] [data-change-hidden]").TextContent, Does.Contain("nezobrazují"));
            Assert.That(cut.Markup, Does.Not.Contain("NEW-VALUE"));
        });
    }

    [Test]
    public void Approving_CallsTheApi_ReloadsAndTellsThePage()
    {
        var request = Pending();
        _apiClient.Requests = [request];
        var cut = Render();
        cut.WaitForElement("[data-approve-request]");

        cut.Find("[data-approve-request]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Approved, Is.EqualTo(new[] { request.Id })));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.SuccessMessages.Single(), Does.Contain("Oprava je schválená"));
            Assert.That(_decided, Is.EqualTo(1));
            Assert.That(cut.FindAll("[data-change-request]"), Is.Empty, "the decided request leaves the card");
        });
    }

    [Test]
    public void Rejecting_AsksForTheNoteFirst_AndSendsItTrimmed()
    {
        var request = Pending();
        _apiClient.Requests = [request];
        var cut = Render();
        cut.WaitForElement("[data-reject-request]");

        cut.Find("[data-reject-request]").Click();
        Assert.That(cut.FindAll("[data-approve-request]"), Is.Empty, "the decision is one of two at a time");
        cut.Find("[data-change-request] textarea").Input("  Nesedí s kartou pojišťovny.  ");
        cut.Find("[data-confirm-reject]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Rejected, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Rejected.Single(), Is.EqualTo((request.Id, (string?)"Nesedí s kartou pojišťovny.")));
            Assert.That(_notifications.SuccessMessages.Single(), Does.Contain("Žádost je zamítnutá"));
            Assert.That(_decided, Is.EqualTo(1));
        });
    }

    [Test]
    public void RejectingWithoutANote_SendsNoNote_AndBackLeavesTheDecision()
    {
        _apiClient.Requests = [Pending()];
        var cut = Render();
        cut.WaitForElement("[data-reject-request]");

        cut.Find("[data-reject-request]").Click();
        cut.Find("[data-cancel-reject]").Click();
        Assert.That(cut.FindAll("[data-approve-request]"), Has.Count.EqualTo(1));
        cut.Find("[data-reject-request]").Click();
        cut.Find("[data-confirm-reject]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Rejected, Has.Count.EqualTo(1)));
        Assert.That(_apiClient.Rejected.Single().Note, Is.Null);
    }

    [Test]
    public void ARefusedDecision_IsShownInTheCard_AndNothingIsReportedAsDone()
    {
        _apiClient.Requests = [Pending()];
        _apiClient.DecideException = ApiErrorResponses.ServiceError(400, "Žádost už byla vyřízená.");
        var cut = Render();
        cut.WaitForElement("[data-approve-request]");

        cut.Find("[data-approve-request]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-change-request-error]").TextContent, Does.Contain("už byla vyřízená")));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.SuccessMessages, Is.Empty);
            Assert.That(_decided, Is.EqualTo(0));
        });
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public List<ChangeRequestResponse> Requests { get; set; } = [];
        public List<Guid> Approved { get; } = [];
        public List<(Guid Id, string? Note)> Rejected { get; } = [];
        public Exception? DecideException { get; set; }
        public int Loads { get; private set; }

        public override Task<ICollection<ChangeRequestResponse>> GetApplicationChangeRequestsAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            Loads++;
            return Task.FromResult<ICollection<ChangeRequestResponse>>(Requests.ToList());
        }

        public override Task<ChangeRequestResponse> ApproveChangeRequestAsync(Guid requestId, CancellationToken cancellationToken = default)
        {
            if (DecideException is not null)
            {
                return Task.FromException<ChangeRequestResponse>(DecideException);
            }

            Approved.Add(requestId);
            return Task.FromResult(Decide(requestId, ChangeRequestStatus.Approved));
        }

        public override Task<ChangeRequestResponse> RejectChangeRequestAsync(Guid requestId, RejectChangeRequestRequest body, CancellationToken cancellationToken = default)
        {
            Rejected.Add((requestId, body.Note));
            return Task.FromResult(Decide(requestId, ChangeRequestStatus.Rejected));
        }

        private ChangeRequestResponse Decide(Guid requestId, ChangeRequestStatus status)
        {
            var request = Requests.Single(r => r.Id == requestId);
            request.Status = status;
            return request;
        }
    }
}

internal static class ChangeRequestExtensions
{
    public static ChangeRequestResponse With(this ChangeRequestResponse request, ChangeRequestStatus status)
    {
        request.Status = status;
        return request;
    }
}
