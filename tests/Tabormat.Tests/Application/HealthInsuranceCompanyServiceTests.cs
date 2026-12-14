using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class HealthInsuranceCompanyServiceTests
{
    private Mock<IHealthInsuranceCompanyRepository> _repositoryMock = null!;
    private HealthInsuranceCompanyService _service = null!;

    private readonly List<HealthInsuranceCompany> _activeCompanies = new()
    {
        new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "111", Name = "VZP", IsActive = true },
        new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "201", Name = "VOZP", IsActive = true },
        new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "205", Name = "ČPZP", IsActive = true }
    };

    private readonly List<HealthInsuranceCompany> _allCompanies = new()
    {
        new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "111", Name = "VZP", IsActive = true },
        new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "201", Name = "VOZP", IsActive = true },
        new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "205", Name = "ČPZP", IsActive = true },
        new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "300", Name = "Inactive Co", IsActive = false }
    };

    [SetUp]
    public void Setup()
    {
        _repositoryMock = new Mock<IHealthInsuranceCompanyRepository>();
        _service = new HealthInsuranceCompanyService(_repositoryMock.Object);

        _repositoryMock.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_activeCompanies);
        _repositoryMock.Setup(r => r.GetAllAsync(true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_allCompanies);
    }

    [Test]
    public async Task GetAllAsync_ActiveOnly_Returns200WithActiveCompanies()
    {
        var (response, error, statusCode) = await _service.GetAllAsync(false, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task GetAllAsync_ActiveOnly_MapsFieldsCorrectly()
    {
        var (response, _, _) = await _service.GetAllAsync(false, false);

        Assert.That(response, Is.Not.Null);
        var first = response![0];
        Assert.That(first.Id, Is.EqualTo(_activeCompanies[0].Id));
        Assert.That(first.Code, Is.EqualTo("111"));
        Assert.That(first.Name, Is.EqualTo("VZP"));
    }

    [Test]
    public async Task GetAllAsync_AdminWithIncludeInactive_ReturnsAllCompanies()
    {
        var (response, error, statusCode) = await _service.GetAllAsync(true, true);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!, Has.Count.EqualTo(4));
        _repositoryMock.Verify(r => r.GetAllAsync(true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetAllAsync_AdminWithoutIncludeInactive_ReturnsOnlyActiveCompanies()
    {
        var (response, error, statusCode) = await _service.GetAllAsync(false, true);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!, Has.Count.EqualTo(3));
        _repositoryMock.Verify(r => r.GetAllAsync(false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetAllAsync_NonAdminWithIncludeInactive_IgnoresParameterReturnsOnlyActive()
    {
        var (response, error, statusCode) = await _service.GetAllAsync(true, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!, Has.Count.EqualTo(3));
        _repositoryMock.Verify(r => r.GetAllAsync(false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetAllAsync_NonAdminWithoutIncludeInactive_ReturnsOnlyActive()
    {
        var (response, error, statusCode) = await _service.GetAllAsync(false, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!, Has.Count.EqualTo(3));
        _repositoryMock.Verify(r => r.GetAllAsync(false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetAllAsync_EmptyList_Returns200WithEmptyList()
    {
        _repositoryMock.Setup(r => r.GetAllAsync(false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<HealthInsuranceCompany>());

        var (response, error, statusCode) = await _service.GetAllAsync(false, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!, Has.Count.EqualTo(0));
    }

}
