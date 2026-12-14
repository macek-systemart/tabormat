using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The SMTP server of an e-mail, decided when it is sent (D-095, D-097, D-103): an organizer's e-mail through his own server, a system e-mail through the
/// own server of the only organizer of a closed instance (when they have one), otherwise the server of the instance, otherwise no route. Never a fallback from an own server to another.
/// </summary>
[TestFixture]
public class MailRouteResolverTests
{
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());

    private TabormatDbContext _db = null!;
    private SecretProtector _secrets = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = Key }));
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    /// <summary>The instance is closed (one organizer made in the setup) unless <paramref name="allowMultipleOrganizers"/> says anybody can register one.</summary>
    private MailRouteResolver Create(SmtpSettings? instance = null, ISecretProtector? secrets = null, bool allowMultipleOrganizers = false) =>
        new(_db, secrets ?? _secrets, Options.Create(instance ?? new SmtpSettings()),
            Options.Create(new InstanceSettings { AllowMultipleOrganizers = allowMultipleOrganizers }));

    private static SmtpSettings Instance() => new() { Enabled = true, Host = "smtp.instance.example" };

    /// <summary>
    /// The row of an organizer who took the own server away: no host (and nothing that belongs to a server). The verification may still be on the
    /// row, so that it is the missing server that keeps the row from being used, not the missing verification.
    /// </summary>
    private static void DropServer(OrganizerMailSettings settings)
    {
        settings.Host = null;
        settings.Port = null;
        settings.Username = null;
        settings.PasswordCipher = null;
    }

    /// <summary>An organizer with the mail settings as <paramref name="configure"/> leaves them; by default a verified own server in use.</summary>
    private async Task<Guid> AddOrganizerAsync(string name = "Orlíci Jihlava z. s.", Action<OrganizerMailSettings>? configure = null)
    {
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), OrganizationName = name, ContactEmail = "info@orlici.example" };
        var settings = new OrganizerMailSettings
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Host = $"smtp.{Guid.NewGuid():N}.example", Port = 587,
            Security = OwnSmtpSecurity.StartTls, Username = "tabor@orlici.example", PasswordCipher = _secrets.Encrypt("Heslo-1!"),
            OwnFromEmail = "tabor@orlici.example", VerifiedAt = new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc), UpdatedAt = DateTime.UtcNow
        };
        configure?.Invoke(settings);
        _db.Organizers.Add(organizer);
        _db.OrganizerMailSettings.Add(settings);
        await _db.SaveChangesAsync();
        return organizer.Id;
    }

    [Test]
    public async Task AnOrganizersEmail_GoesThroughHisOwnServer_WithTheCipherNotThePassword()
    {
        var organizerId = await AddOrganizerAsync();
        var stored = await _db.OrganizerMailSettings.SingleAsync(s => s.OrganizerId == organizerId);

        var route = await Create(Instance()).ResolveAsync(organizerId, CancellationToken.None);

        Assert.That(route, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(route!.Value.Kind, Is.EqualTo(EmailRoute.OwnSmtp));
            Assert.That(route.Value.OrganizerId, Is.EqualTo(organizerId));
            Assert.That(route.Value.Transport!.Host, Is.EqualTo(stored.Host));
            Assert.That(route.Value.Transport.PasswordCipher, Is.EqualTo(stored.PasswordCipher));
            Assert.That(route.Value.Transport.PasswordCipher, Does.Not.Contain("Heslo-1!"));
        });
    }

    [Test]
    public async Task AnOrganizersEmail_WhoseServerIsNotInUse_GoesThroughTheInstance_NotThroughAnotherOrganizer()
    {
        var other = await AddOrganizerAsync();
        var untested = await AddOrganizerAsync(configure: s => s.VerifiedAt = null);

        var route = await Create(Instance()).ResolveAsync(untested, CancellationToken.None);

        Assert.That(route!.Value.Kind, Is.EqualTo(EmailRoute.Instance));
        Assert.That(route.Value.Transport, Is.Null);
        Assert.That(other, Is.Not.EqualTo(untested));
    }

    [Test]
    public async Task AnOrganizersEmail_WithoutAServerAnywhere_HasNoRoute_ItIsNotRedirectedToTheServerOfAnother()
    {
        await AddOrganizerAsync();
        var plain = await AddOrganizerAsync(configure: DropServer);

        var route = await Create().ResolveAsync(plain, CancellationToken.None);

        Assert.That(route, Is.Null);
    }

    [Test]
    public async Task AnOwnServerThatCannotBeUsed_IsNotUsed()
    {
        var withoutPassword = await AddOrganizerAsync(configure: s => s.PasswordCipher = null);
        var withoutServer = await AddOrganizerAsync(configure: DropServer);
        var withoutSender = await AddOrganizerAsync(configure: s => s.OwnFromEmail = null);
        var resolver = Create();

        Assert.Multiple(async () =>
        {
            Assert.That(await resolver.ResolveAsync(withoutPassword, CancellationToken.None), Is.Null, "a login without a stored password");
            Assert.That(await resolver.ResolveAsync(withoutServer, CancellationToken.None), Is.Null, "no server saved");
            Assert.That(await resolver.ResolveAsync(withoutSender, CancellationToken.None), Is.Null, "no sender address on the server");
            Assert.That(await resolver.OrganizersWithOwnSmtpAsync(CancellationToken.None), Is.Empty);
        });
    }

    [Test]
    public async Task WithoutTheKeyForPasswords_NoOwnServerIsUsed()
    {
        var organizerId = await AddOrganizerAsync();
        var noKey = new SecretProtector(Options.Create(new MailSecretsSettings()));

        var resolver = Create(Instance(), noKey);

        Assert.Multiple(async () =>
        {
            Assert.That((await resolver.ResolveAsync(organizerId, CancellationToken.None))!.Value.Kind, Is.EqualTo(EmailRoute.Instance));
            Assert.That(await resolver.OrganizersWithOwnSmtpAsync(CancellationToken.None), Is.Empty);
        });
    }

    [Test]
    public async Task ASystemEmail_GoesThroughTheOwnServerOfTheOnlyOrganizerOfAClosedInstance_EvenWhenTheInstanceHasAServer()
    {
        var organizerId = await AddOrganizerAsync();

        var resolver = Create(Instance());
        var route = await resolver.ResolveAsync(null, CancellationToken.None);

        Assert.Multiple(async () =>
        {
            Assert.That((route!.Value.Kind, route.Value.OrganizerId), Is.EqualTo((EmailRoute.OwnSmtp, (Guid?)organizerId)));
            Assert.That(await resolver.SystemMailOrganizerAsync(CancellationToken.None), Is.EqualTo(organizerId));
        });
    }

    // An instance that lets anybody register an organizer: the only organizer may be the first stranger who came. The reset links and the codes of
    // everybody else would reach a server he controls (a takeover of the accounts), so his server is never taken, verified or not.
    [Test]
    public async Task ASystemEmail_OnAnInstanceOpenToRegistrations_NeverGoesThroughTheServerOfTheOnlyOrganizer()
    {
        await AddOrganizerAsync();

        var withInstance = Create(Instance(), allowMultipleOrganizers: true);
        var without = Create(allowMultipleOrganizers: true);

        Assert.Multiple(async () =>
        {
            Assert.That((await withInstance.ResolveAsync(null, CancellationToken.None))!.Value.Kind, Is.EqualTo(EmailRoute.Instance), "through the server of the instance");
            Assert.That(await without.ResolveAsync(null, CancellationToken.None), Is.Null, "without one it waits for the mail to be set up");
            Assert.That(await without.SystemMailOrganizerAsync(CancellationToken.None), Is.Null);
            Assert.That(await without.OrganizersWithOwnSmtpAsync(CancellationToken.None), Has.Count.EqualTo(1), "his own e-mails still go through his own server");
        });
    }

    [Test]
    public async Task AnOrganizersOwnEmail_StillGoesThroughHisServer_OnAnInstanceOpenToRegistrations()
    {
        var organizerId = await AddOrganizerAsync();

        var route = await Create(Instance(), allowMultipleOrganizers: true).ResolveAsync(organizerId, CancellationToken.None);

        Assert.That((route!.Value.Kind, route.Value.OrganizerId), Is.EqualTo((EmailRoute.OwnSmtp, (Guid?)organizerId)));
    }

    // Several organizers exist only in local environments and tests, but the rule must not send the registration codes and the password resets of
    // strangers through the server of one of them (and under the name of his organization) just because he is the only one who set a server up.
    [Test]
    public async Task ASystemEmail_WithSeveralOrganizers_NeverGoesThroughTheServerOfTheOneWhoHasOne()
    {
        await AddOrganizerAsync();
        await AddOrganizerAsync(configure: DropServer);

        var withInstance = Create(Instance());
        var without = Create();

        Assert.Multiple(async () =>
        {
            Assert.That((await withInstance.ResolveAsync(null, CancellationToken.None))!.Value.Kind, Is.EqualTo(EmailRoute.Instance));
            Assert.That(await without.ResolveAsync(null, CancellationToken.None), Is.Null, "it waits for the mail to be set up");
            Assert.That(await without.SystemMailOrganizerAsync(CancellationToken.None), Is.Null);
        });
    }

    [Test]
    public async Task ASystemEmail_WithSeveralOrganizersThatHaveAServer_IsNotTheBusinessOfAny_ItGoesThroughTheInstance()
    {
        await AddOrganizerAsync();
        await AddOrganizerAsync();

        var withInstance = await Create(Instance()).ResolveAsync(null, CancellationToken.None);
        var without = await Create().ResolveAsync(null, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(withInstance!.Value.Kind, Is.EqualTo(EmailRoute.Instance));
            Assert.That(without, Is.Null, "it waits for the mail to be set up");
        });
    }

    [Test]
    public async Task ASystemEmail_OnAnInstanceWithoutAnyServer_HasNoRoute()
    {
        Assert.That(await Create().ResolveAsync(null, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task TheInstanceIsConfigured_WhenItIsOnAndHasAHost()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Create().InstanceConfigured, Is.False, "the box has none");
            Assert.That(Create(Instance()).InstanceConfigured, Is.True);
            Assert.That(Create(new SmtpSettings { Enabled = false, Host = "smtp.instance.example" }).InstanceConfigured, Is.False);
            Assert.That(Create(new SmtpSettings { Enabled = true, Host = "  " }).InstanceConfigured, Is.False);
        });
        await Task.CompletedTask;
    }

    [Test]
    public async Task OneResolver_ReadsTheSettingsOnce_AndAnotherSeesTheChange()
    {
        var organizerId = await AddOrganizerAsync();
        var resolver = Create(Instance());
        await resolver.ResolveAsync(organizerId, CancellationToken.None);

        _db.OrganizerMailSettings.RemoveRange(await _db.OrganizerMailSettings.ToListAsync());
        await _db.SaveChangesAsync();
        var cached = await resolver.ResolveAsync(organizerId, CancellationToken.None);
        var fresh = await Create(Instance()).ResolveAsync(organizerId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(cached!.Value.Kind, Is.EqualTo(EmailRoute.OwnSmtp), "one round of the dispatcher reads the settings once");
            Assert.That(fresh!.Value.Kind, Is.EqualTo(EmailRoute.Instance), "the next round decides again");
        });
    }
}
