using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>The information for parents of an event (D-123): who writes it, who reads it, how it is cleaned and how long it may be.</summary>
[TestFixture]
public class CampParentInfoServiceTests
{
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _parentId = Guid.NewGuid();

    private Mock<ICampRepository> _camps = null!;
    private Mock<IApplicationRepository> _applications = null!;
    private Camp _camp = null!;
    private CampParentInfoService _service = null!;

    [SetUp]
    public void Setup()
    {
        _camps = new Mock<ICampRepository>();
        _applications = new Mock<IApplicationRepository>();
        _camp = TestEntities.CampWithOrganizer(_campId, _ownerId);
        _camps.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        _service = new CampParentInfoService(_camps.Object, _applications.Object, new FakeTimeProvider());
    }

    [Test]
    public async Task Update_StoresTheCleanedHtml_AndTheOrganizerReadsItBack()
    {
        var (response, error, status) = await _service.UpdateAsync(_campId, _ownerId, false,
            new UpdateCampParentInfoRequest { Html = "<p>Sraz v 8:00</p><script>alert(1)</script>" });

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Html, Does.Contain("Sraz v 8:00").And.Not.Contain("script"));
        Assert.That(_camp.ParentInfoHtml, Is.EqualTo(response.Html));
        _camps.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        var (read, _, readStatus) = await _service.GetAsync(_campId, _ownerId, false);
        Assert.That(readStatus, Is.EqualTo(200));
        Assert.That(read!.Html, Is.EqualTo(response.Html));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("<p> </p>")]
    [TestCase("<p>&nbsp;</p>")]
    [TestCase("<p><br></p>")]
    public async Task Update_AnEmptyText_RemovesTheInformation(string? html)
    {
        _camp.ParentInfoHtml = "<p>Dřív</p>";

        var (response, error, _) = await _service.UpdateAsync(_campId, _ownerId, false, new UpdateCampParentInfoRequest { Html = html });

        Assert.That(error, Is.Null);
        Assert.That(response!.Html, Is.Null);
        Assert.That(_camp.ParentInfoHtml, Is.Null);
    }

    [Test]
    public async Task Update_ATextOverTheLimit_IsRefused_AndNothingIsSaved()
    {
        var html = "<p>" + new string('a', CampParentInfo.MaxLength) + "</p>";

        var (response, error, status) = await _service.UpdateAsync(_campId, _ownerId, false, new UpdateCampParentInfoRequest { Html = html });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(CampParentInfoService.TooLongError));
        Assert.That(status, Is.EqualTo(400));
        _camps.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Update_ATextExactlyAtTheLimit_IsStored()
    {
        // Plain text of exactly the limit has nothing to clean, so it passes both limits.
        var html = new string('a', CampParentInfo.MaxLength);

        var (response, error, _) = await _service.UpdateAsync(_campId, _ownerId, false, new UpdateCampParentInfoRequest { Html = html });

        Assert.That(error, Is.Null);
        Assert.That(response!.Html, Has.Length.LessThanOrEqualTo(CampParentInfo.MaxLength));
    }

    [Test]
    public async Task Update_AnotherOrganizer_IsRefused()
    {
        var (response, error, status) = await _service.UpdateAsync(_campId, Guid.NewGuid(), false, new UpdateCampParentInfoRequest { Html = "<p>x</p>" });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.Not.Null);
        Assert.That(status, Is.EqualTo(403));
        Assert.That(_camp.ParentInfoHtml, Is.Null);
    }

    [Test]
    public async Task Update_TheAdmin_ReadsButDoesNotWrite()
    {
        var (response, _, status) = await _service.UpdateAsync(_campId, Guid.NewGuid(), true, new UpdateCampParentInfoRequest { Html = "<p>x</p>" });

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));

        _camp.ParentInfoHtml = "<p>Info</p>";
        var (read, _, readStatus) = await _service.GetAsync(_campId, Guid.NewGuid(), true);
        Assert.That(readStatus, Is.EqualTo(200));
        Assert.That(read!.Html, Is.EqualTo("<p>Info</p>"));
    }

    [Test]
    public async Task Update_AnUnknownEvent_Is404()
    {
        var (_, _, status) = await _service.UpdateAsync(Guid.NewGuid(), _ownerId, false, new UpdateCampParentInfoRequest { Html = "<p>x</p>" });

        Assert.That(status, Is.EqualTo(404));
    }

    [Test]
    public async Task Get_AParentWithALiveSubmittedApplication_ReadsIt()
    {
        _camp.ParentInfoHtml = "<p>Co s sebou</p>";
        _applications.Setup(x => x.ExistsLiveSubmittedForParentAsync(_campId, _parentId, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (read, error, status) = await _service.GetAsync(_campId, _parentId, false);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(read!.Html, Is.EqualTo("<p>Co s sebou</p>"));
    }

    [Test]
    public async Task Get_AParentWithoutALiveSubmittedApplication_GetsTheSame404AsForAMissingEvent()
    {
        _camp.ParentInfoHtml = "<p>Co s sebou</p>";
        _applications.Setup(x => x.ExistsLiveSubmittedForParentAsync(_campId, _parentId, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var refused = await _service.GetAsync(_campId, _parentId, false);
        var missing = await _service.GetAsync(Guid.NewGuid(), _parentId, false);

        Assert.That(refused.StatusCode, Is.EqualTo(404));
        Assert.That(refused.Response, Is.Null);
        Assert.That(refused.Error, Is.EqualTo(missing.Error));
    }

    [Test]
    public async Task Get_CleansWhatARowHolds_BeforeItIsGivenOut()
    {
        // A row written by something other than the service (an import, a migration) is never trusted to be clean.
        _camp.ParentInfoHtml = "<p>Dobrý den</p><img src=x onerror=alert(1)>";

        var (read, _, _) = await _service.GetAsync(_campId, _ownerId, false);

        Assert.That(read!.Html, Does.Contain("Dobrý den").And.Not.Contain("onerror"));
    }
}
