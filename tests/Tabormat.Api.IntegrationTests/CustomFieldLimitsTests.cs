using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Vlastní pole s nesplnitelnými limity (min &gt; max) nebo s nerozlišitelnými možnostmi (průzkum 2026-11, O10 a O20): pole
/// se uložilo a rodič pak nemohl odeslat přihlášku, protože žádná hodnota limity nesplnila.
/// </summary>
public class CustomFieldLimitsTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Create_NumberMinAboveMax_Returns400WithTheReason()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.Number, Label = "Výška dítěte (cm)", IsRequired = true, ValidationMinValue = 200, ValidationMaxValue = 50,
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Minimální hodnota nesmí být větší než maximální."));
        var fields = await organizer.Client.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{campId}/custom-fields");
        Assert.That(fields, Is.Empty, "nothing was stored");
    }

    [Test]
    public async Task Create_SelectWithOptionsDifferingOnlyInCase_Returns400()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.Select, Label = "Velikost trička",
            Options =
            [
                new() { Value = "s", Label = "S", SortOrder = 0 },
                new() { Value = "m", Label = "M", SortOrder = 1 },
                new() { Value = "m", Label = "m", SortOrder = 2 },
            ],
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Možnost „M“ se opakuje (velká a malá písmena se nerozlišují)."));
    }

    [Test]
    public async Task Update_DateFromAfterTo_Returns400_AndKeepsTheStoredField()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var created = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.Date, Label = "Datum nástupu", ValidationMinDate = new DateTime(2020, 1, 1), ValidationMaxDate = new DateTime(2027, 1, 1),
        });
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var field = (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!;

        var response = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/custom-fields/{field.Id}", new UpdateCustomFieldRequest
        {
            Label = field.Label, ValidationMinDate = new DateTime(2027, 1, 1), ValidationMaxDate = new DateTime(2020, 1, 1),
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Datum „Od“ nesmí být po datu „Do“."));
        var stored = (await organizer.Client.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{campId}/custom-fields"))!.Single();
        Assert.That(stored.ValidationMinDate, Is.EqualTo(new DateTime(2020, 1, 1)));
    }
}
