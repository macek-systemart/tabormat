using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#3): ruční otevření registrace po uplynulém plánovaném uzavření (RegistrationOpenTo) nechalo plán
// beze změny, takže plánovač ručně otevřenou registraci při dalším běhu znovu zavřel.
public class RegistrationManualOverrideTests
{
    // Hodiny API (TimeProvider z DI) i plánovače řídí test; termíny plánu se počítají od tohoto pevného okamžiku.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(timeProvider: _clock);

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task RunSchedulerAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IRegistrationScheduleService>().ProcessRegistrationSchedulesAsync();
    }

    private Task<Camp> LoadCampAsync(Guid campId) =>
        _factory.WithDbAsync(db => db.Camps.AsNoTracking().SingleAsync(c => c.Id == campId));

    [Test]
    public async Task ManuallyOpenedRegistration_IsNotClosedByScheduler()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var scheduledClosing = _clock.GetUtcNow().UtcDateTime.AddHours(1);
        var campId = await organizer.CreateCampAsync(r => r.RegistrationOpenTo = scheduledClosing);
        Assert.That((await organizer.SetRegistrationAsync(campId, true)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Plánované uzavření proběhne podle plánu
        _clock.Advance(TimeSpan.FromHours(2));
        await RunSchedulerAsync();
        Assert.That((await LoadCampAsync(campId)).IsRegistrationOpen, Is.False);

        var reopen = await organizer.SetRegistrationAsync(campId, true);
        Assert.That(reopen.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reopen.Content.ReadAsStringAsync());
        await RunSchedulerAsync();

        var camp = await LoadCampAsync(campId);
        Assert.That(camp.IsRegistrationOpen, Is.True);
        Assert.That(camp.RegistrationOpenTo, Is.Null);
    }
}
