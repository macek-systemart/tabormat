using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// One instance has one organization: it is made by the first-run setup, so no request makes an organizer, and no
// platform administrator is made either. The factories of the closed and the open instance share the database (the one that
// tests the closed instance leaves Instance:AllowMultipleOrganizers off, the tests of the rest open it, TabormatApiFactory);
// the factory of the empty instance has a database of its own, so "no organization yet" and "no administrator" are real
// states there and not what the shared database happens to hold.
public class SingleOrganizationTests
{
    private const string OrganizerRegistrationClosed =
        "Registrace pořadatele je na této instanci uzavřená. Organizaci zakládá majitel instance při prvním spuštění.";

    private const string SeedPassword = "Seed-Heslo-123!";

    private TabormatApiFactory _closed = null!;
    private TabormatApiFactory _open = null!;
    private TabormatApiFactory _empty = null!;
    private string _emptyDatabase = null!;
    private string _seedEmail = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _closed = new TabormatApiFactory(new Dictionary<string, string?> { ["Instance:AllowMultipleOrganizers"] = "false" });
        _open = new TabormatApiFactory();
        _emptyDatabase = $"single_org_{Guid.NewGuid():N}";
        _seedEmail = Sessions.UniqueEmail("admin");
        _empty = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = new NpgsqlConnectionStringBuilder(PostgresContainer.ConnectionString) { Database = _emptyDatabase }.ConnectionString,
            ["Instance:AllowMultipleOrganizers"] = "false",
            // Both values are given: the application used to seed an administrator from them when there was none.
            ["AdminSeed:Email"] = _seedEmail,
            ["AdminSeed:Password"] = SeedPassword,
        });
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _closed.Dispose();
        _open.Dispose();
        _empty.Dispose();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(PostgresContainer.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_emptyDatabase}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    private static RegisterRequest OrganizerRequest() => new()
    {
        Email = Sessions.UniqueEmail("organizer"),
        Password = Sessions.Password,
        Role = UserRole.Organizer,
        OrganizationName = "IT Tábory z.s.",
        BillingName = "IT Tábory z.s.",
        Street = "Testovací 1",
        City = "Praha",
        PostalCode = "110 00",
    };

    private static Task<bool> UserExistsAsync(TabormatApiFactory factory, string email) =>
        factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == email));

    // The instance has no organization yet (a database of its own): the first-run setup is the way to make one, not the
    // registration, which makes neither the account nor the organizer.
    [Test]
    public async Task RegisterOrganizer_OnAnInstanceWithNoOrganization_IsRefused()
    {
        var request = OrganizerRequest();
        Assert.That(await _empty.WithDbAsync(db => db.Organizers.CountAsync()), Is.Zero, "the instance has no organization");

        var response = await _empty.CreateClient().PostAsJsonAsync("/api/auth/register", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(OrganizerRegistrationClosed));
        Assert.That(await UserExistsAsync(_empty, request.Email), Is.False, "no account is made");
        Assert.That(await _empty.WithDbAsync(db => db.Organizers.CountAsync()), Is.Zero, "no organization is made");
        Assert.That(_empty.EmailQueue.RegistrationEmailsTo(request.Email), Is.Empty, "no verification e-mail is sent");
    }

    // The instance has an organization already: a second one is refused the same way.
    [Test]
    public async Task RegisterOrganizer_OnAnInstanceWithAnOrganization_IsRefused()
    {
        await _open.RegisterOrganizerAsync();
        var request = OrganizerRequest();

        var response = await _closed.CreateClient().PostAsJsonAsync("/api/auth/register", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(OrganizerRegistrationClosed));
        Assert.That(await UserExistsAsync(_closed, request.Email), Is.False, "no account is made");
        Assert.That(_closed.EmailQueue.RegistrationEmailsTo(request.Email), Is.Empty, "no verification e-mail is sent");
    }

    // The refusal is the same for an address that has an account already (it is no way to learn which addresses exist, B-010).
    [Test]
    public async Task RegisterOrganizer_WithAnAddressThatHasAnAccount_IsRefusedTheSameWay()
    {
        var parent = await _open.RegisterParentAsync();
        var request = OrganizerRequest();
        request.Email = parent.Email;

        var response = await _closed.CreateClient().PostAsJsonAsync("/api/auth/register", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(OrganizerRegistrationClosed));
    }

    // Before the first-run setup nobody registers: an unverified account would take the owner's address from the setup (409 there), and the parked
    // e-mails of such registrations would all go out through the owner's own server once the setup verified it.
    [Test]
    public async Task RegisterParent_OnAnInstanceWithNoOrganization_IsRefused()
    {
        var email = Sessions.UniqueEmail("parent");

        var response = await _empty.CreateClient().PostAsJsonAsync("/api/auth/register",
            new RegisterRequest { Email = email, Password = Sessions.Password, Role = UserRole.Parent });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(AuthService.InstanceNotSetUpMessage));
        Assert.That(await UserExistsAsync(_empty, email), Is.False, "no account is made");
        Assert.That(_empty.EmailQueue.RegistrationEmailsTo(email), Is.Empty, "no verification e-mail is sent");
    }

    [Test]
    public async Task RegisterParent_Works_OnTheClosedInstance()
    {
        // The instance has its organization (the factories share the database), so the registration is open.
        await _open.RegisterOrganizerAsync();
        var parent = await _closed.RegisterParentAsync();

        var me = await parent.Client.GetAsync("/api/auth/me");

        Assert.That(me.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await me.Content.ReadFromJsonAsync<CurrentUserResponse>())!.Role, Is.EqualTo(UserRole.Parent));
    }

    // Nobody can make an administrator either: the role has no way in (the registration of an Admin is refused on every
    // instance, the open one included).
    [TestCase(false)]
    [TestCase(true)]
    public async Task RegisterAdmin_IsRefused(bool allowMultipleOrganizers)
    {
        var factory = allowMultipleOrganizers ? _open : _closed;
        var request = OrganizerRequest();
        request.Role = UserRole.Admin;

        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await UserExistsAsync(factory, request.Email), Is.False);
    }

    // The only route that made an organizer without the registration (POST api/organizers, for the administrator) is gone,
    // also where the registration of organizers is open: even the administrator gets no such route.
    [Test]
    public async Task PostOrganizers_DoesNotExist_NotEvenForTheAdministrator()
    {
        var admin = await _open.LoginAdminAsync();
        var email = Sessions.UniqueEmail("organizer");

        var response = await admin.Client.PostAsJsonAsync("/api/organizers", new
        {
            email,
            password = Sessions.Password,
            organizationName = "IT Tábory z.s.",
        });

        Assert.That(response.StatusCode, Is.AnyOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed));
        Assert.That(await UserExistsAsync(_open, email), Is.False);
    }

    // AdminSeed:* is not read any more: a host that is given both values, on a database that has no administrator (the case
    // in which the seeder used to make one), makes none, and nobody signs in with the values.
    [Test]
    public async Task AdminSeedConfiguration_OnAnInstanceWithNoAdministrator_MakesNoAdministrator()
    {
        var client = _empty.CreateClient();
        Assert.That(await _empty.WithDbAsync(db => db.Users.CountAsync(u => u.Role == UserRole.Admin)), Is.Zero, "no administrator after the start");

        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = _seedEmail, Password = SeedPassword });

        Assert.That(await UserExistsAsync(_empty, _seedEmail), Is.False);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
