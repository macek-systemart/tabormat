using Tabormat.Application.Authorization;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// The ownership rules of <see cref="ResourceAccess"/> (audit A5), one table per rule. The services pass the refusal on as
/// it is; their own tests and the authorization matrix (integration tests) check the wiring per endpoint.
/// </summary>
[TestFixture]
public class ResourceAccessTests
{
    public enum Who { Parent, Organizer, ForeignParent, ForeignOrganizer, Admin }

    private const string Forbidden = "Nemáte oprávnění.";
    private const string DraftNotFound = "Přihláška nenalezena.";

    private static readonly Guid ParentId = Guid.NewGuid();
    private static readonly Guid OrganizerUserId = Guid.NewGuid();

    private static Caller CallerOf(Who who) => who switch
    {
        Who.Parent => new Caller(ParentId, IsAdmin: false),
        Who.Organizer => new Caller(OrganizerUserId, IsAdmin: false),
        Who.Admin => new Caller(Guid.NewGuid(), IsAdmin: true),
        _ => new Caller(Guid.NewGuid(), IsAdmin: false),
    };

    private static Camp OwnedCamp() => TestEntities.CampWithOrganizer(Guid.NewGuid(), OrganizerUserId);

    private static CampApplication ApplicationOf(bool submitted) =>
        TestEntities.Application(Guid.NewGuid(), OwnedCamp(), ParentId,
            submittedAt: submitted ? TestEntities.Anchor : null);

    [TestCase(TeamRole.Leader)]
    [TestCase(TeamRole.Viewer)]
    public void TeamAccess_IsBoundToBothActorAndOrganization(TeamRole role)
    {
        var application = ApplicationOf(submitted: true);
        var camp = application.Camp;
        var member = new TeamAccess(Guid.NewGuid(), camp.OrganizerId, role);
        var caller = new Caller(member.UserId, false, member);
        var expected = role == TeamRole.Leader ? Allowed : Refused403;
        Assert.Multiple(() =>
        {
            Assert.That(ResourceAccess.ForCampList(camp.Organizer, caller), Is.EqualTo(Allowed));
            Assert.That(ResourceAccess.ForCampList(OwnedCamp().Organizer, caller).IsDenied, Is.True);
            Assert.That(ResourceAccess.ForCampWork(camp, caller, AccessIntent.Write, Forbidden), Is.EqualTo(expected));
            Assert.That(ResourceAccess.ForCampWork(OwnedCamp(), caller, AccessIntent.Read, Forbidden), Is.EqualTo(Refused403));
            Assert.That(ResourceAccess.ForCampWork(camp, caller with { UserId = Guid.NewGuid() }, AccessIntent.Read, Forbidden), Is.EqualTo(Refused403));
            Assert.That(ResourceAccess.ForApplicationRead(application, caller, Forbidden), Is.EqualTo(expected));
            Assert.That(ResourceAccess.ForApplicationHandover(application, caller, Forbidden), Is.EqualTo(expected));
            Assert.That(ResourceAccess.ForApplicationConversation(application, caller).StatusCode, Is.EqualTo(expected.StatusCode));
            Assert.That(ResourceAccess.ForApplicationConversation(application, caller with { UserId = Guid.NewGuid() }).StatusCode, Is.EqualTo(403));
            Assert.That(ResourceAccess.ForApplicationWrite(application, caller, Forbidden), Is.EqualTo(Refused403));
            Assert.That(ResourceAccess.ForCamp(camp, caller, AccessIntent.Read, Forbidden), Is.EqualTo(Refused403));
            Assert.That(ResourceAccess.ForOrganizer(camp.Organizer, caller, AccessIntent.Read, Forbidden), Is.EqualTo(Refused403));
            Assert.That(ResourceAccess.ForOrganizerMailbox(camp.Organizer, caller, Forbidden), Is.EqualTo(Refused403));
            Assert.That(ResourceAccess.ForInvoiceRead(new Invoice { Application = application }, caller, Forbidden), Is.EqualTo(Refused403));
        });
        application.SubmittedAt = null;
        Assert.That(ResourceAccess.ForApplicationRead(application, caller, Forbidden), Is.EqualTo(role == TeamRole.Leader ? Refused404 : Refused403));
    }

    [TestCase(Who.Parent, 200, 404)]
    [TestCase(Who.Organizer, 200, 404)]
    [TestCase(Who.Admin, 403, 403)]
    [TestCase(Who.ForeignParent, 403, 403)]
    [TestCase(Who.ForeignOrganizer, 403, 403)]
    public void ForApplicationConversation_OnlyTheTwoSidesOfASubmittedApplication(Who who, int submitted, int draft)
    {
        var caller = CallerOf(who);
        Assert.That(ResourceAccess.ForApplicationConversation(ApplicationOf(true), caller).StatusCode, Is.EqualTo(submitted));
        Assert.That(ResourceAccess.ForApplicationConversation(ApplicationOf(false), caller).StatusCode, Is.EqualTo(draft));
        Assert.That(ResourceAccess.ForApplicationConversation(ApplicationOf(true), caller with { IsAdmin = true }).StatusCode, Is.EqualTo(403));
    }

    private static AccessCheck Allowed => AccessCheck.Allowed;
    private static AccessCheck Refused403 => new(Forbidden, 403);
    private static AccessCheck Refused404 => new(DraftNotFound, 404);
    private static AccessCheck AdminRefused => new("Administrátor nemůže jednat za rodiče ani pořadatele.", 403);

    // D-050: the admin reads, but never writes in the name of a parent or an organizer (403 with its own message).
    private const int AdminWrite = 0;

    private static AccessCheck Expected(int status) => status switch
    {
        200 => Allowed,
        403 => Refused403,
        404 => Refused404,
        _ => AdminRefused,
    };

    // ---- organizer side: camp and organizer profile ----------------------------------------------------------------

    [TestCase(Who.Organizer, AccessIntent.Read, 200)]
    [TestCase(Who.Organizer, AccessIntent.Write, 200)]
    [TestCase(Who.Admin, AccessIntent.Read, 200)]
    [TestCase(Who.Admin, AccessIntent.Write, AdminWrite)]
    [TestCase(Who.ForeignOrganizer, AccessIntent.Read, 403)]
    [TestCase(Who.ForeignOrganizer, AccessIntent.Write, 403)]
    [TestCase(Who.Parent, AccessIntent.Read, 403)]
    public void ForCamp_OrganizerOfTheCamp_AdminOnlyReads(Who who, AccessIntent intent, int expected)
    {
        var check = ResourceAccess.ForCamp(OwnedCamp(), CallerOf(who), intent, Forbidden);

        Assert.That(check, Is.EqualTo(Expected(expected)));
    }

    [Test]
    public void ForCamp_DefaultMessage_IsAccessDenied()
    {
        var check = ResourceAccess.ForCamp(OwnedCamp(), CallerOf(Who.ForeignOrganizer), AccessIntent.Read);

        Assert.That(check, Is.EqualTo(new AccessCheck("Přístup odepřen.", 403)));
    }

    // A camp loaded without its organizer (or no camp at all) proves no ownership; only the admin passes.
    [TestCase(Who.Organizer, 403)]
    [TestCase(Who.Admin, 200)]
    public void ForCamp_WithoutLoadedOrganizer_OnlyAdminPasses(Who who, int expected)
    {
        var camp = TestEntities.Camp(Guid.NewGuid());

        Assert.Multiple(() =>
        {
            Assert.That(ResourceAccess.ForCamp(camp, CallerOf(who), AccessIntent.Read, Forbidden).StatusCode, Is.EqualTo(expected));
            Assert.That(ResourceAccess.ForCamp(null, CallerOf(who), AccessIntent.Read, Forbidden).StatusCode, Is.EqualTo(expected));
        });
    }

    [TestCase(Who.Organizer, AccessIntent.Read, 200)]
    [TestCase(Who.Organizer, AccessIntent.Write, 200)]
    [TestCase(Who.Admin, AccessIntent.Read, 200)]
    [TestCase(Who.Admin, AccessIntent.Write, AdminWrite)]
    [TestCase(Who.ForeignOrganizer, AccessIntent.Read, 403)]
    [TestCase(Who.ForeignOrganizer, AccessIntent.Write, 403)]
    public void ForOrganizer_ItsOwnUser_AdminOnlyReads(Who who, AccessIntent intent, int expected)
    {
        var organizer = TestEntities.Organizer(OrganizerUserId);

        var check = ResourceAccess.ForOrganizer(organizer, CallerOf(who), intent, Forbidden);

        Assert.That(check, Is.EqualTo(Expected(expected)));
    }

    // An admin account that owns a profile (created before D-050) is still the admin: ownership does not let it write.
    [Test]
    public void OrganizerSide_AdminWhoOwnsTheResource_StillOnlyReads()
    {
        var admin = new Caller(OrganizerUserId, IsAdmin: true);

        Assert.Multiple(() =>
        {
            Assert.That(ResourceAccess.ForCamp(OwnedCamp(), admin, AccessIntent.Write, Forbidden), Is.EqualTo(AdminRefused));
            Assert.That(ResourceAccess.ForOrganizer(TestEntities.Organizer(OrganizerUserId), admin, AccessIntent.Write, Forbidden),
                Is.EqualTo(AdminRefused));
            Assert.That(ResourceAccess.ForCamp(OwnedCamp(), admin, AccessIntent.Read, Forbidden), Is.EqualTo(Allowed));
        });
    }

    // ---- an application handled by the organizer side ---------------------------------------------------------------

    // Ownership is checked before the draft: a foreign organizer gets 403 for a draft too, the 404 is only the owner's answer.
    [TestCase(Who.Organizer, true, 200, 200)]
    [TestCase(Who.Organizer, false, 404, 404)]
    [TestCase(Who.Admin, true, 200, AdminWrite)]
    [TestCase(Who.Admin, false, 200, AdminWrite)]
    [TestCase(Who.ForeignOrganizer, true, 403, 403)]
    [TestCase(Who.ForeignOrganizer, false, 403, 403)]
    [TestCase(Who.Parent, true, 403, 403)]
    [TestCase(Who.Parent, false, 403, 403)]
    public void ForApplicationAsOrganizer_Organizer_AdminOnlyReads_DraftHiddenFromOrganizer(Who who, bool submitted, int read, int write)
    {
        Assert.Multiple(() =>
        {
            Assert.That(ResourceAccess.ForApplicationAsOrganizer(ApplicationOf(submitted), CallerOf(who), AccessIntent.Read, Forbidden),
                Is.EqualTo(Expected(read)), "read");
            Assert.That(ResourceAccess.ForApplicationAsOrganizer(ApplicationOf(submitted), CallerOf(who), AccessIntent.Write, Forbidden),
                Is.EqualTo(Expected(write)), "write");
        });
    }

    [Test]
    public void ForApplicationAsOrganizer_DraftMessage_IsTheCallersOwn()
    {
        var check = ResourceAccess.ForApplicationAsOrganizer(
            ApplicationOf(submitted: false), CallerOf(Who.Organizer), AccessIntent.Read, Forbidden, "Dokument nenalezen.");

        Assert.That(check, Is.EqualTo(new AccessCheck("Dokument nenalezen.", 404)));
    }

    // ---- reading an application -------------------------------------------------------------------------------------

    [TestCase(Who.Parent, true, 200)]
    [TestCase(Who.Parent, false, 200)]
    [TestCase(Who.Organizer, true, 200)]
    [TestCase(Who.Organizer, false, 404)]
    [TestCase(Who.Admin, true, 200)]
    [TestCase(Who.Admin, false, 200)]
    [TestCase(Who.ForeignParent, true, 403)]
    [TestCase(Who.ForeignParent, false, 403)]
    [TestCase(Who.ForeignOrganizer, true, 403)]
    [TestCase(Who.ForeignOrganizer, false, 403)]
    public void ForApplicationRead_ParentOrganizerOrAdmin_DraftOnlyForParentAndAdmin(Who who, bool submitted, int expected)
    {
        var check = ResourceAccess.ForApplicationRead(ApplicationOf(submitted), CallerOf(who), Forbidden);

        Assert.That(check, Is.EqualTo(expected switch { 200 => Allowed, 403 => Refused403, _ => Refused404 }));
    }

    // Application documents read with the caller's role: an account counts as the owner only on the side of its role.
    [TestCase(Who.Parent, "Parent", true, 200)]
    [TestCase(Who.Parent, "parent", false, 200)]
    [TestCase(Who.Parent, "Organizer", true, 403)]
    [TestCase(Who.Parent, "Accountant", true, 403)]
    [TestCase(Who.Parent, "", true, 403)]
    [TestCase(Who.Organizer, "Organizer", true, 200)]
    [TestCase(Who.Organizer, "Organizer", false, 404)]
    [TestCase(Who.Organizer, "Parent", true, 403)]
    [TestCase(Who.Admin, "Admin", false, 200)]
    [TestCase(Who.ForeignParent, "Parent", true, 403)]
    [TestCase(Who.ForeignOrganizer, "Organizer", true, 403)]
    public void ForApplicationRead_WithActingRole_CountsOnlyTheSideOfTheRole(Who who, string role, bool submitted, int expected)
    {
        var check = ResourceAccess.ForApplicationRead(ApplicationOf(submitted), CallerOf(who), Forbidden, actingRole: role);

        Assert.That(check, Is.EqualTo(expected switch { 200 => Allowed, 403 => Refused403, _ => Refused404 }));
    }

    // ---- writing an application as the parent -----------------------------------------------------------------------

    [TestCase(Who.Parent, 200)]
    [TestCase(Who.ForeignParent, 403)]
    [TestCase(Who.Organizer, 403)]
    [TestCase(Who.Admin, AdminWrite)]
    public void ForApplicationWrite_OnlyItsParent_NoAdminBypass(Who who, int expected)
    {
        var check = ResourceAccess.ForApplicationWrite(ApplicationOf(submitted: false), CallerOf(who), Forbidden);

        Assert.That(check, Is.EqualTo(Expected(expected)));
    }

    // An admin account that started a draft before D-050 cannot go on filling it in as its parent.
    [Test]
    public void ForApplicationWrite_AdminWhoIsTheParent_IsRefused()
    {
        var check = ResourceAccess.ForApplicationWrite(ApplicationOf(submitted: false), new Caller(ParentId, IsAdmin: true), Forbidden);

        Assert.That(check, Is.EqualTo(AdminRefused));
    }

    // ---- a write without a resource to own (creating an application, organizer profile, camp; bulk) ------------------

    [TestCase(Who.Parent, 200)]
    [TestCase(Who.Organizer, 200)]
    [TestCase(Who.Admin, AdminWrite)]
    public void ForOwnWrite_EverybodyButTheAdmin(Who who, int expected)
    {
        Assert.That(ResourceAccess.ForOwnWrite(CallerOf(who)), Is.EqualTo(Expected(expected)));
    }

    // ---- reading an invoice -----------------------------------------------------------------------------------------

    // No draft rule: an invoice exists only for an approved application, the check does not look at SubmittedAt.
    [TestCase(Who.Parent, 200)]
    [TestCase(Who.Organizer, 200)]
    [TestCase(Who.Admin, 200)]
    [TestCase(Who.ForeignParent, 403)]
    [TestCase(Who.ForeignOrganizer, 403)]
    public void ForInvoiceRead_ParentOrganizerOrAdmin(Who who, int expected)
    {
        foreach (var submitted in new[] { true, false })
        {
            var invoice = new Invoice { Id = Guid.NewGuid(), Application = ApplicationOf(submitted) };

            var check = ResourceAccess.ForInvoiceRead(invoice, CallerOf(who), Forbidden);

            Assert.That(check, Is.EqualTo(expected == 200 ? Allowed : Refused403), $"submitted: {submitted}");
        }
    }

    [Test]
    public void AccessCheck_DeconstructsToErrorAndStatus()
    {
        var (error, status) = AccessCheck.Forbidden(Forbidden);

        Assert.Multiple(() =>
        {
            Assert.That((error, status), Is.EqualTo((Forbidden, 403)));
            Assert.That(AccessCheck.Allowed.IsDenied, Is.False);
            Assert.That(AccessCheck.NotFound(DraftNotFound).IsDenied, Is.True);
        });
    }
}
