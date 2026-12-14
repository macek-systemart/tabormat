using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#2, gdpr-email#0, domain#3): plánované otevření registrace (RegistrationOpenFrom) obcházelo
// zásady ochrany OÚ a ruční uzavření registrace scheduler znovu otevřel. Jedinou podmínkou otevření jsou zásady pořadatele.
public class RegistrationScheduleTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task RunSchedulerAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IRegistrationScheduleService>().ProcessRegistrationSchedulesAsync();
    }

    private Task<Camp> LoadCampAsync(Guid campId) =>
        _factory.WithDbAsync(db => db.Camps.AsNoTracking().SingleAsync(c => c.Id == campId));

    // The scheduled opening has just passed. The API takes only a future opening (B-014), so the test moves the stored
    // time into the past, as time would (it used to send the past time with the new camp).
    private async Task<Guid> CreateCampOpeningAMinuteAgoAsync(ApiSession organizer)
    {
        var campId = await organizer.CreateCampAsync();
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == campId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RegistrationOpenFrom, DateTime.UtcNow.AddMinutes(-1))));
        return campId;
    }

    [Test]
    public async Task Scheduler_DoesNotOpen_WithoutPrivacyPolicy()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await CreateCampOpeningAMinuteAgoAsync(organizer);

        await RunSchedulerAsync();

        Assert.That((await LoadCampAsync(campId)).IsRegistrationOpen, Is.False);
    }

    [Test]
    public async Task Scheduler_DoesNotOpen_WithAPolicyButNoConsentTexts()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.SetPrivacyPolicyAsync();
        var campId = await CreateCampOpeningAMinuteAgoAsync(organizer);

        await RunSchedulerAsync();

        Assert.That((await LoadCampAsync(campId)).IsRegistrationOpen, Is.False);
    }

    [Test]
    public async Task Scheduler_Opens_WhenThePolicyAndTheConsentTextsAreFilledIn()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.SetPrivacyPolicyAsync();
        await organizer.SetConsentTextsAsync();
        var campId = await CreateCampOpeningAMinuteAgoAsync(organizer);

        await RunSchedulerAsync();

        Assert.That((await LoadCampAsync(campId)).IsRegistrationOpen, Is.True);
    }

    [Test]
    public async Task ManuallyClosedRegistration_IsNotReopenedByScheduler()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await CreateCampOpeningAMinuteAgoAsync(organizer);
        await RunSchedulerAsync();
        Assert.That((await LoadCampAsync(campId)).IsRegistrationOpen, Is.True);

        var close = await organizer.SetRegistrationAsync(campId, false);
        Assert.That(close.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await RunSchedulerAsync();

        Assert.That((await LoadCampAsync(campId)).IsRegistrationOpen, Is.False);
    }
}
