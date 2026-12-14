using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Audit P7: the API checked only "day <= 31", so a birth number with 31. 2. was stored next to an unrelated date of birth.
public class ChildBirthNumberTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static Task<HttpResponseMessage> PutChildAsync(ApiSession parent, Guid applicationId, string birthNumber) =>
        parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = "Tomáš",
            LastName = "Testovací",
            Nationality = "CZ",
            BirthNumber = birthNumber,
            DateOfBirth = new DateTime(2012, 9, 9, 0, 0, 0, DateTimeKind.Utc),
            Gender = Gender.Male,
            HealthInsuranceCompanyOther = "VZP",
        });

    [TestCase("150231/0000", "neplatný den", Description = "31. 2. 2015, the audit's example")]
    [TestCase("900229/0000", "neplatný den", Description = "29. 2. 1990, not a leap year")]
    [TestCase("901301/0016", "neplatný měsíc")]
    public async Task PutChild_BirthNumberWithAnImpossibleDate_Returns400(string birthNumber, string expectedMessage)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);

        var response = await PutChildAsync(parent, applicationId, birthNumber);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Does.Contain(expectedMessage));
    }

    [Test]
    public async Task PutChild_BirthNumberOfALeapDay_IsAccepted()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);

        var response = await PutChildAsync(parent, applicationId, "960229/0005");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }
}
