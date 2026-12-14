using System.Net;
using System.Net.Http.Json;
using System.Text;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The flag "sensitive" of a custom field (D-108, D-114) survives an update that does not mention it: a client that does not know the property (an older SPA, a script)
/// must not turn a field the AI assistants must not read into one they read just by leaving the property out.
/// </summary>
public class CustomFieldSensitiveFlagTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Put_WithoutTheProperty_KeepsTheFieldSensitive_AndAnExplicitFalseClearsIt()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var created = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.ShortText, Label = "Alergie", IsSensitive = true,
        });
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var field = (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!;
        Assert.That(field.IsSensitive, Is.True);

        // A body the way an older client writes it: no isSensitive at all.
        using var withoutFlag = new StringContent("{\"label\":\"Alergie na pyl\",\"isRequired\":false,\"sortOrder\":1}", Encoding.UTF8, "application/json");
        var updated = await organizer.Client.PutAsync($"/api/camps/{campId}/custom-fields/{field.Id}", withoutFlag);

        Assert.That(updated.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await updated.Content.ReadFromJsonAsync<CustomFieldResponse>())!.IsSensitive, Is.True, "the flag is not in the request, so it stays");
        var stored = await organizer.Client.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{campId}/custom-fields");
        Assert.That(stored, Has.Count.EqualTo(1));
        Assert.That(stored![0].IsSensitive, Is.True);
        Assert.That(stored[0].Label, Is.EqualTo("Alergie na pyl"), "the rest of the update did apply");

        using var explicitFalse = new StringContent("{\"label\":\"Alergie na pyl\",\"isRequired\":false,\"sortOrder\":1,\"isSensitive\":false}", Encoding.UTF8, "application/json");
        var cleared = await organizer.Client.PutAsync($"/api/camps/{campId}/custom-fields/{field.Id}", explicitFalse);

        Assert.That(cleared.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await cleared.Content.ReadFromJsonAsync<CustomFieldResponse>())!.IsSensitive, Is.False, "an explicit false is the organizer's decision");
    }
}
