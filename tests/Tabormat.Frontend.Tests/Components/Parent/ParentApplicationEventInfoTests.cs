using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Parent;

/// <summary>
/// "Informace k akci" on the detail of an application of a parent (D-123): shown only for an application that was sent and is alive (the server says 404 to everybody else, so the
/// section does not even ask), as the sanitized HTML of the server in a sandboxed frame in which links open in a new window and nothing runs, and not at all while the organizer wrote nothing.
/// </summary>
[TestFixture]
public class ParentApplicationEventInfoTests
{
    private static readonly Guid CampId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeProposalsApiClient _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeProposalsApiClient { ParentInfo = new CampParentInfoResponse { CampId = CampId, CampName = "Letní tábor", Html = "<p>Sraz v 8:00 u školy.</p>" } };
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ParentApplicationEventInfo> Render(ApplicationStatus status, DateTime? submittedAt) =>
        _ctx.Render<ParentApplicationEventInfo>(p => p.Add(x => x.CampId, CampId).Add(x => x.Status, status).Add(x => x.SubmittedAt, submittedAt));

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Approved)]
    public void AnApplicationThatIsAliveAndSent_ShowsTheText_InASandboxedFrame(ApplicationStatus status)
    {
        var cut = Render(status, DateTime.UtcNow);

        cut.WaitForElement("[data-event-info]");
        var frame = cut.Find("[data-event-info-frame]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-event-info] h2").TextContent, Is.EqualTo("Informace k akci"));
            Assert.That(cut.Find("[data-event-info]").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("[data-event-info] h2").Id));
            Assert.That(frame.GetAttribute("srcdoc"), Does.Contain("<p>Sraz v 8:00 u školy.</p>").And.Contain("default-src 'none'"));
            Assert.That(frame.GetAttribute("sandbox"), Is.EqualTo("allow-popups allow-popups-to-escape-sandbox"), "a link opens in a new window, nothing runs and no same origin");
            Assert.That(frame.GetAttribute("referrerpolicy"), Is.EqualTo("no-referrer"));
            Assert.That(frame.GetAttribute("title"), Is.EqualTo("Informace k akci"));
        });
    }

    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.Rejected)]
    public void AnApplicationThatIsNotAlive_ShowsNothing_AndAsksForNothing(ApplicationStatus status)
    {
        var cut = Render(status, DateTime.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-event-info]"), Is.Empty);
            Assert.That(_api.GetCalls, Is.Zero);
        });
    }

    [Test]
    public void ADraft_ShowsNothing_AndAsksForNothing()
    {
        var cut = Render(ApplicationStatus.New, submittedAt: null);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-event-info]"), Is.Empty);
            Assert.That(_api.GetCalls, Is.Zero);
        });
    }

    [Test]
    public void WhileTheOrganizerWroteNothing_NothingIsShown()
    {
        _api.ParentInfo = new CampParentInfoResponse { CampId = CampId, CampName = "Letní tábor", Html = null };

        var cut = Render(ApplicationStatus.Approved, DateTime.UtcNow);

        cut.WaitForAssertion(() => Assert.That(_api.GetCalls, Is.EqualTo(1)));
        Assert.That(cut.FindAll("[data-event-info]"), Is.Empty);
    }

    [Test]
    public void ALoadThatFails_SaysSo_AndRetryLoadsTheText()
    {
        _api.GetException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = Render(ApplicationStatus.Approved, DateTime.UtcNow);
        cut.WaitForElement("[data-event-info='error']");

        _api.GetException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForElement("[data-event-info-frame]");
        Assert.That(cut.FindAll("[data-event-info='error']"), Is.Empty);
    }

    [Test]
    public void TheStatusesThatRead_AreTheSameAsTheServersList()
    {
        var reading = Enum.GetValues<ApplicationStatus>().Where(s => ParentApplicationEventInfo.Reads(s, DateTime.UtcNow)).ToArray();

        Assert.That(reading, Is.EquivalentTo(new[] { ApplicationStatus.New, ApplicationStatus.PendingCompletion, ApplicationStatus.Approved }),
            "ExistsLiveSubmittedForParentAsync: a new status is a decision about parent info, made there and here");
    }
}
