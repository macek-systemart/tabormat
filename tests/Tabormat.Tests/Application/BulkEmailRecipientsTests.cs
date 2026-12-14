using Moq;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>Who a selection of a bulk e-mail reaches (D-126): the applications of the event among the selected ones, named for the preview, and one e-mail per parent address.</summary>
[TestFixture]
public class BulkEmailRecipientsTests
{
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private BulkEmailFixture _fixture = null!;
    private Camp _camp = null!;

    [SetUp]
    public void SetUp()
    {
        _fixture = new BulkEmailFixture();
        _camp = TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId), name: "Letní tábor");
        _fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
    }

    private CampApplication Application(string? parentEmail, string childFirst, string guardian, Guid? parentId = null)
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, parentId ?? Guid.NewGuid(), ApplicationStatus.Approved, withParent: true);
        application.Parent.Email = parentEmail!;
        _fixture.ChildInfos[application.Id] = new ChildInfo { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = childFirst, LastName = "Testová" };
        var parts = guardian.Split(' ', 2);
        _fixture.Guardians[application.Id] = new PrimaryGuardian { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = parts[0], LastName = parts[1] };
        return application;
    }

    private void Stores(params CampApplication[] applications) =>
        _fixture.ApplicationRepository.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>())).ReturnsAsync([.. applications]);

    [Test]
    public async Task TheSelection_IsNamedForThePreview_AndSiblingsOfOneParentAreOneEmail()
    {
        var parent = Guid.NewGuid();
        var one = Application("rodic@example.com", "Eliška", "Jana Testová", parent);
        var two = Application(" RODIC@example.com ", "Tomáš", "Jana Testová", parent);
        var three = Application("jiny@example.com", "Adam", "Petr Novák");
        Stores(one, two, three);

        var (response, error, status) = await _fixture.Service.ListRecipientsAsync(_campId, _organizerUserId, false, [one.Id, two.Id, three.Id]);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Items.Select(i => i.ChildName), Is.EqualTo(new[] { "Adam Testová", "Eliška Testová", "Tomáš Testová" }), "by the name of the child");
            Assert.That(response.Items.Single(i => i.ApplicationId == three.Id).GuardianName, Is.EqualTo("Petr Novák"));
            Assert.That(response.ParentCount, Is.EqualTo(2), "two siblings of one parent are one e-mail, whatever the case and the spaces of the address");
        });
    }

    [Test]
    public async Task AnApplicationWithoutAParentAddress_IsListed_ButMakesNoEmail()
    {
        var withAddress = Application("rodic@example.com", "Eliška", "Jana Testová");
        var without = Application(null, "Tomáš", "Petr Testů");
        Stores(withAddress, without);

        var (response, _, _) = await _fixture.Service.ListRecipientsAsync(_campId, _organizerUserId, false, [withAddress.Id, without.Id]);

        Assert.Multiple(() =>
        {
            Assert.That(response!.Items.Single(i => i.ApplicationId == without.Id).HasParentEmail, Is.False);
            Assert.That(response.Items.Single(i => i.ApplicationId == withAddress.Id).HasParentEmail, Is.True);
            Assert.That(response.ParentCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AnotherOrganizer_IsRefused_AndAMissingEventIsNotFound()
    {
        var application = Application("rodic@example.com", "Eliška", "Jana Testová");
        Stores(application);

        var (stranger, _, strangerStatus) = await _fixture.Service.ListRecipientsAsync(_campId, Guid.NewGuid(), false, [application.Id]);
        var (missing, _, missingStatus) = await _fixture.Service.ListRecipientsAsync(Guid.NewGuid(), _organizerUserId, false, [application.Id]);

        Assert.Multiple(() =>
        {
            Assert.That(stranger, Is.Null);
            Assert.That(strangerStatus, Is.EqualTo(403));
            Assert.That(missing, Is.Null);
            Assert.That(missingStatus, Is.EqualTo(404));
        });
    }

    [Test]
    public async Task TheListReadsNothingForTheOpenItems()
    {
        var application = Application("rodic@example.com", "Eliška", "Jana Testová");
        Stores(application);

        await _fixture.Service.ListRecipientsAsync(_campId, _organizerUserId, false, [application.Id]);

        _fixture.Readiness.Verify(x => x.GetItemsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), It.IsAny<ReadinessAudience>(), It.IsAny<CancellationToken>()), Times.Never,
            "the list names the applications only; the open items cost a read of every application");
    }
}
