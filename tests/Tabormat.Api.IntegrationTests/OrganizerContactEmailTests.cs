using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Regrese I7a-backend#4: kontaktní e-mail pořadatele prošel atributem [EmailAddress] (jeden zavináč uprostřed), i když
/// ho e-mailový worker (MimeKit) nepřijme — Reply-To pak tiše vypadl. Registrace a úprava profilu
/// odmítnou novou nebo změněnou hodnotu, která není jedna prostá adresa; dřívější hodnota úpravu jiných polí neblokuje.
/// </summary>
public class OrganizerContactEmailTests
{
    private const string InvalidContactEmail = "Kontaktní e-mail musí být jedna platná e-mailová adresa, například info@tabor.cz.";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // Dvě adresy (dva zavináče) odmítne už [EmailAddress] na DTO jako chybu modelu; ostatní hodnoty služba.
    [TestCase("a@b", InvalidContactEmail)]
    [TestCase("jan novak@x.cz", InvalidContactEmail)]
    [TestCase("<a@b.cz>", InvalidContactEmail)]
    [TestCase("x@y.cz, z@w.cz", "Neplatný formát kontaktního e-mailu")]
    public async Task Register_InvalidContactEmail_Returns400AndCreatesNoAccount(string contactEmail, string expectedError)
    {
        var email = Sessions.UniqueEmail("organizer");

        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Password = Sessions.Password,
            Role = UserRole.Organizer,
            OrganizationName = "IT Tábory z.s.",
            ContactEmail = contactEmail,
            BillingName = "IT Tábory z.s.",
            Street = "Testovací 1",
            City = "Praha",
            PostalCode = "110 00",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ContactEmailErrorAsync(response), Is.EqualTo(expectedError));
        Assert.That(await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == email)), Is.False);
    }

    [TestCase("a@b", InvalidContactEmail)]
    [TestCase("jan novak@x.cz", InvalidContactEmail)]
    [TestCase("<a@b.cz>", InvalidContactEmail)]
    [TestCase("x@y.cz, z@w.cz", "Neplatný formát kontaktního e-mailu")]
    public async Task OrganizerProfileUpdate_InvalidContactEmail_Returns400AndKeepsProfile(string contactEmail, string expectedError)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var organizerId = organizer.OrganizerId!.Value;

        var response = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizerId}", new UpdateOrganizerRequest
        {
            OrganizationName = "Nový název",
            ContactEmail = contactEmail,
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ContactEmailErrorAsync(response), Is.EqualTo(expectedError));
        var stored = await _factory.WithDbAsync(db => db.Organizers.AsNoTracking().SingleAsync(o => o.Id == organizerId));
        Assert.That(stored.ContactEmail, Is.EqualTo(organizer.Email));
        Assert.That(stored.OrganizationName, Is.EqualTo("IT Tábory z.s."));
    }

    // Dřívější neplatná hodnota (uložená před kontrolou) nebrání úpravě ostatních polí; kontroluje se jen nová hodnota.
    [Test]
    public async Task LegacyInvalidContactEmail_SentBackUnchanged_OtherFieldsCanBeEdited()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var organizerId = organizer.OrganizerId!.Value;
        await _factory.WithDbAsync(db => db.Organizers.Where(o => o.Id == organizerId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.ContactEmail, "jan novak@x.cz")));

        var profile = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizerId}", new UpdateOrganizerRequest
        {
            OrganizationName = "Název od pořadatele",
            ContactEmail = "jan novak@x.cz",
        });
        Assert.That(profile.StatusCode, Is.EqualTo(HttpStatusCode.OK), await profile.Content.ReadAsStringAsync());

        var stored = await _factory.WithDbAsync(db => db.Organizers.AsNoTracking().SingleAsync(o => o.Id == organizerId));
        Assert.That(stored.OrganizationName, Is.EqualTo("Název od pořadatele"));
        Assert.That(stored.ContactEmail, Is.EqualTo("jan novak@x.cz"));

        // Oprava na platnou adresu projde.
        var fixedEmail = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizerId}", new UpdateOrganizerRequest
        {
            OrganizationName = "Název od pořadatele",
            ContactEmail = "jan.novak@x.cz",
        });
        Assert.That(fixedEmail.StatusCode, Is.EqualTo(HttpStatusCode.OK), await fixedEmail.Content.ReadAsStringAsync());
        var updated = await fixedEmail.Content.ReadFromJsonAsync<UpdateOrganizerResponse>();
        Assert.That(updated!.ContactEmail, Is.EqualTo("jan.novak@x.cz"));
    }

    /// <summary>Chyba služby (<c>{ "error": … }</c>), nebo chyba modelu pole ContactEmail (ValidationProblemDetails).</summary>
    private static async Task<string?> ContactEmailErrorAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        foreach (var property in json.RootElement.EnumerateObject())
        {
            if (property.NameEquals("error"))
            {
                return property.Value.GetString();
            }

            if (property.NameEquals("errors"))
            {
                return property.Value.EnumerateObject()
                    .Single(e => string.Equals(e.Name, "ContactEmail", StringComparison.OrdinalIgnoreCase))
                    .Value[0].GetString();
            }
        }

        return null;
    }
}
