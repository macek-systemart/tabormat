using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>
/// The tab "Změny po odeslání" of an event (D-143): the day until which parents change sent applications themselves. It says which day
/// applies (the default three days before the start, or the one the organizer set), saves a chosen day, and returns to the default.
/// </summary>
[TestFixture]
public class CampParentChangesTabTests
{
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly DateTime CampEnd = new(2026, 7, 20);

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<CampParentChangesTab> Render() =>
        _ctx.Render<CampParentChangesTab>(p => p.Add(x => x.CampId, CampId).Add(x => x.CampEnd, CampEnd));

    private static AngleSharp.Dom.IElement Day(IRenderedComponent<CampParentChangesTab> cut) => cut.Find("[data-parent-changes] input[type='date']");

    [Test]
    public void TheDefaultDeadline_IsShownAsTheDefault()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-parent-changes-effective]").TextContent, Does.Contain("výchozí").And.Contain("12. 7. 2026").And.Contain("tři dny před začátkem"));
            Assert.That(Day(cut).GetAttribute("value"), Is.EqualTo("2026-07-12"));
            Assert.That(cut.Find("[data-reset-deadline]").HasAttribute("disabled"), Is.True, "there is nothing to reset to");
        });
    }

    [Test]
    public void TheDatePicker_CannotOfferADayAfterTheEndOfTheEvent()
    {
        var cut = Render();

        Assert.That(Day(cut).GetAttribute("max"), Is.EqualTo("2026-07-20"));
    }

    [Test]
    public void AChosenDay_IsSavedAsTheCalendarDay()
    {
        var cut = Render();

        Day(cut).Change("2026-07-15");
        cut.Find("[data-save-deadline]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Updates.Single(), Is.EqualTo((CampId, (DateTime?)new DateTime(2026, 7, 15))));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Uzávěrka změn je uložená." }));
            Assert.That(cut.Find("[data-parent-changes-effective]").TextContent, Does.Contain("kterou jste nastavili").And.Contain("15. 7. 2026"));
            Assert.That(cut.Find("[data-reset-deadline]").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public void TheButtonReturningTheDefault_SendsNoDay()
    {
        _apiClient.Current = new ParentEditDeadlineResponse { CampId = CampId, Deadline = new DateTime(2026, 7, 15), EffectiveDeadline = new DateTime(2026, 7, 15), IsDefault = false };
        var cut = Render();

        cut.Find("[data-reset-deadline]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Updates.Single(), Is.EqualTo((CampId, (DateTime?)null)));
            Assert.That(cut.Find("[data-parent-changes-effective]").TextContent, Does.Contain("výchozí"));
        });
    }

    [Test]
    public void ARefusedDay_IsShownInTheTab_AndNothingIsReportedAsSaved()
    {
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(400, "Uzávěrka nemůže být po skončení akce.");
        var cut = Render();

        cut.Find("[data-save-deadline]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-parent-changes-error]").TextContent, Is.EqualTo("Uzávěrka nemůže být po skončení akce.")));
        Assert.That(_notifications.SuccessMessages, Is.Empty);
    }

    [Test]
    public void AFailedLoad_ShowsTheErrorAndNoForm()
    {
        _apiClient.GetException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-parent-changes='error']").TextContent, Does.Contain("Server selhal.")));
        Assert.That(cut.FindAll("[data-save-deadline]"), Is.Empty, "no form to save over an unknown state");
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public ParentEditDeadlineResponse Current { get; set; } = new() { CampId = CampId, Deadline = null, EffectiveDeadline = new DateTime(2026, 7, 12), IsDefault = true };
        // The tab lists the waiting requests for a correction (CampChangeRequestsListTests); none waits here.
        public override Task<PaginatedResponseOfChangeRequestResponse> GetCampChangeRequestsAsync(
            Guid campId, ChangeRequestStatus? status = null, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PaginatedResponseOfChangeRequestResponse { Items = [], Page = 1, PageSize = 20, TotalCount = 0 });

        public Exception? GetException { get; set; }
        public Exception? UpdateException { get; set; }
        public List<(Guid CampId, DateTime? Deadline)> Updates { get; } = new();

        public override Task<ParentEditDeadlineResponse> GetParentEditDeadlineAsync(Guid campId, CancellationToken cancellationToken = default) =>
            GetException is null ? Task.FromResult(Current) : Task.FromException<ParentEditDeadlineResponse>(GetException);

        public override Task<ParentEditDeadlineResponse> UpdateParentEditDeadlineAsync(Guid campId, UpdateParentEditDeadlineRequest body, CancellationToken cancellationToken = default)
        {
            Updates.Add((campId, body.Deadline));
            if (UpdateException is not null)
            {
                return Task.FromException<ParentEditDeadlineResponse>(UpdateException);
            }

            Current = body.Deadline is { } day
                ? new ParentEditDeadlineResponse { CampId = campId, Deadline = day, EffectiveDeadline = day, IsDefault = false }
                : new ParentEditDeadlineResponse { CampId = campId, Deadline = null, EffectiveDeadline = new DateTime(2026, 7, 12), IsDefault = true };
            return Task.FromResult(Current);
        }
    }
}
