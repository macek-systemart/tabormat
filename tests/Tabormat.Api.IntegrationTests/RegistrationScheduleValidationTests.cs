using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// B-014: the camp form sets "Otevřít registraci od / do". The API takes a schedule whose new or changed times are in the
// future, the opening before the closing and both within the event (Prague calendar day); a time kept as stored may have
// passed, so an edit after the scheduler ran still saves.
public class RegistrationScheduleValidationTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static DateTime Minutes(DateTime instant) =>
        new(instant.Year, instant.Month, instant.Day, instant.Hour, instant.Minute, 0, DateTimeKind.Utc);

    [Test]
    public async Task ValidSchedule_IsStoredAsSent()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var from = Minutes(DateTime.UtcNow.AddDays(1));
        var to = Minutes(DateTime.UtcNow.AddDays(20));

        var campId = await organizer.CreateCampAsync(r => { r.RegistrationOpenFrom = from; r.RegistrationOpenTo = to; });

        var camp = (await organizer.Client.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}"))!;
        Assert.That((camp.RegistrationOpenFrom, camp.RegistrationOpenTo), Is.EqualTo(((DateTime?)from, (DateTime?)to)));
    }

    [TestCase("past opening", "Otevření registrace nesmí být v minulosti.")]
    [TestCase("closing before opening", "Uzavření registrace musí být později než její otevření.")]
    [TestCase("closing after the event", "Registrace se musí uzavřít nejpozději v poslední den akce.")]
    public async Task InvalidSchedule_IsRefusedWithTheCzechReason(string scenario, string expected)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var request = new CreateCampRequest
        {
            Name = $"IT tábor {Guid.NewGuid():N}",
            StartDate = DateTime.UtcNow.Date.AddMonths(3),
            EndDate = DateTime.UtcNow.Date.AddMonths(3).AddDays(7),
            Capacity = 30,
            Price = 3000m,
        };
        switch (scenario)
        {
            case "past opening":
                request.RegistrationOpenFrom = DateTime.UtcNow.AddMinutes(-5);
                break;
            case "closing before opening":
                request.RegistrationOpenFrom = DateTime.UtcNow.AddDays(10);
                request.RegistrationOpenTo = DateTime.UtcNow.AddDays(5);
                break;
            case "closing after the event":
                request.RegistrationOpenTo = request.EndDate.AddDays(1).AddHours(12);
                break;
        }

        var response = await organizer.Client.PostAsJsonAsync("/api/camps", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(expected));
    }

    // The scheduler ran (the opening passed). The edit sends the stored schedule back unchanged and saves; moving the
    // opening to another past time does not.
    [Test]
    public async Task Edit_KeepsAPassedOpening_ButRefusesMovingItIntoThePast()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync(r => r.RegistrationOpenTo = Minutes(DateTime.UtcNow.AddDays(20)));
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == campId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RegistrationOpenFrom, DateTime.UtcNow.AddHours(-2))));
        var camp = (await organizer.Client.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}"))!;
        UpdateCampRequest Edit(DateTime? from) => new()
        {
            Name = camp.Name + " upravený",
            EventType = camp.EventType,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            Capacity = camp.Capacity,
            Price = camp.Price,
            RequireBirthNumber = camp.RequireBirthNumber,
            RegistrationOpenFrom = from,
            RegistrationOpenTo = camp.RegistrationOpenTo,
        };

        var unchanged = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", Edit(camp.RegistrationOpenFrom));
        var moved = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", Edit(camp.RegistrationOpenFrom!.Value.AddMinutes(-30)));

        Assert.That(unchanged.StatusCode, Is.EqualTo(HttpStatusCode.OK), await unchanged.Content.ReadAsStringAsync());
        Assert.That(moved.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await moved.ErrorAsync(), Is.EqualTo("Otevření registrace nesmí být v minulosti."));
        var stored = await _factory.WithDbAsync(db => db.Camps.AsNoTracking().SingleAsync(c => c.Id == campId));
        Assert.That(stored.RegistrationOpenFrom, Is.EqualTo(camp.RegistrationOpenFrom));
    }
}
