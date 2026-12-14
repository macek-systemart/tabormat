using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>The transport options of an event (D-145): who reads and who manages them, what they must say, that the direction never changes and that a chosen one is not deleted.</summary>
[TestFixture]
public class CampTransportServiceTests
{
    private Mock<ILogisticsRepository> _logistics = null!;
    private Mock<ICampRepository> _camps = null!;
    private Mock<IApplicationRepository> _applications = null!;
    private CampTransportService _service = null!;
    private List<CampTransportOption> _options = null!;
    private Dictionary<Guid, int> _chosen = null!;
    private Camp _camp = null!;

    private readonly Guid _organizerUserId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _logistics = new Mock<ILogisticsRepository>();
        _camps = new Mock<ICampRepository>();
        _applications = new Mock<IApplicationRepository>();
        _options = [];
        _chosen = [];

        _camp = TestEntities.Camp(Guid.NewGuid(), TestEntities.Organizer(_organizerUserId));
        _camp.IsRegistrationOpen = false;
        _camps.Setup(c => c.GetByIdWithOrganizerAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        _logistics.Setup(l => l.GetOptionsByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _options.ToList());
        _logistics.Setup(l => l.CountOptionsAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _options.Count);
        _logistics.Setup(l => l.CountChosenByOptionAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _chosen);
        _logistics.Setup(l => l.GetOptionByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid id, CancellationToken _) => _options.SingleOrDefault(o => o.Id == id));
        _logistics.Setup(l => l.IsOptionChosenAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid id, CancellationToken _) => _chosen.GetValueOrDefault(id) > 0);
        _logistics.Setup(l => l.AddOptionAsync(It.IsAny<CampTransportOption>(), It.IsAny<CancellationToken>()))
            .Callback<CampTransportOption, CancellationToken>((o, _) => _options.Add(o))
            .Returns(Task.CompletedTask);
        _logistics.Setup(l => l.RemoveOption(It.IsAny<CampTransportOption>())).Callback<CampTransportOption>(o => _options.Remove(o));

        _service = new CampTransportService(_logistics.Object, _camps.Object, _applications.Object, new TextFieldValidator(), new FakeTimeProvider(new DateTimeOffset(ApplicationFixtureDefaults.Now)));
    }

    private static CreateTransportOptionRequest Bus(string name = "Autobus z Prahy", TransportDirection direction = TransportDirection.Outbound) =>
        new() { Direction = direction, Name = name, Place = "  Praha, Florenc  ", Time = new TimeOnly(7, 30) };

    private async Task<TransportOptionResponse> CreateAsync(CreateTransportOptionRequest? request = null)
    {
        var (response, error, status) = await _service.CreateAsync(_camp.Id, _organizerUserId, false, request ?? Bus());
        Assert.That(status, Is.EqualTo(201), error);
        return response!;
    }

    [Test]
    public async Task Create_StoresTheOptionTrimmed()
    {
        var response = await CreateAsync();

        var stored = _options.Single();
        Assert.Multiple(() =>
        {
            Assert.That(stored.CampId, Is.EqualTo(_camp.Id));
            Assert.That(stored.Direction, Is.EqualTo(TransportDirection.Outbound));
            Assert.That(stored.Place, Is.EqualTo("Praha, Florenc"));
            Assert.That(stored.Time, Is.EqualTo(new TimeOnly(7, 30)));
            Assert.That(response.Id, Is.EqualTo(stored.Id));
            Assert.That(response.Chosen, Is.EqualTo(0));
        });
        _logistics.Verify(l => l.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("", "Název")]
    [TestCase("A", "alespoň")]
    public async Task Create_RefusesAMissingOrTooShortName(string name, string messageFragment)
    {
        var (_, error, status) = await _service.CreateAsync(_camp.Id, _organizerUserId, false, Bus(name));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain(messageFragment));
        Assert.That(_options, Is.Empty);
    }

    [Test]
    public async Task Create_RefusesAnUnknownDirection()
    {
        var (_, _, status) = await _service.CreateAsync(_camp.Id, _organizerUserId, false, Bus(direction: (TransportDirection)99));

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task Create_RefusesAFloodOfOptions()
    {
        for (var i = 0; i < CampTransportOption.MaxPerCamp; i++)
        {
            _options.Add(new CampTransportOption { Id = Guid.NewGuid(), CampId = _camp.Id, Name = $"Doprava {i}" });
        }

        var (_, error, status) = await _service.CreateAsync(_camp.Id, _organizerUserId, false, Bus());

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain(CampTransportOption.MaxPerCamp.ToString()));
    }

    [Test]
    public async Task Update_ChangesTheTextAndTheHour_ButNeverTheDirection()
    {
        var created = await CreateAsync();

        var (response, error, status) = await _service.UpdateAsync(
            _camp.Id, created.Id, _organizerUserId, false, new UpdateTransportOptionRequest { Name = "Autobus z Brna", Place = null, Time = new TimeOnly(8, 15) });

        Assert.That(status, Is.EqualTo(200), error);
        var stored = _options.Single();
        Assert.Multiple(() =>
        {
            Assert.That(stored.Name, Is.EqualTo("Autobus z Brna"));
            Assert.That(stored.Place, Is.Null);
            Assert.That(stored.Time, Is.EqualTo(new TimeOnly(8, 15)));
            Assert.That(stored.Direction, Is.EqualTo(TransportDirection.Outbound));
            Assert.That(response!.Name, Is.EqualTo("Autobus z Brna"));
        });
    }

    [Test]
    public async Task Update_OfAnOptionOfAnotherEvent_IsNotFound()
    {
        var foreign = new CampTransportOption { Id = Guid.NewGuid(), CampId = Guid.NewGuid(), Name = "Cizí autobus" };
        _options.Add(foreign);

        var (_, _, status) = await _service.UpdateAsync(_camp.Id, foreign.Id, _organizerUserId, false, new UpdateTransportOptionRequest { Name = "Moje", Time = new TimeOnly(7, 0) });

        Assert.That(status, Is.EqualTo(404));
        Assert.That(foreign.Name, Is.EqualTo("Cizí autobus"));
    }

    [Test]
    public async Task Delete_RemovesAnOptionNobodyChose()
    {
        var created = await CreateAsync();

        var (error, status) = await _service.DeleteAsync(_camp.Id, created.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(204), error);
        Assert.That(_options, Is.Empty);
    }

    [Test]
    public async Task Delete_OfAChosenOption_IsAConflictThatSaysWhatToDo()
    {
        var created = await CreateAsync();
        _chosen[created.Id] = 3;

        var (error, status) = await _service.DeleteAsync(_camp.Id, created.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(CampTransportService.ChosenError));
        Assert.That(_options, Has.Count.EqualTo(1));
        _logistics.Verify(l => l.RemoveOption(It.IsAny<CampTransportOption>()), Times.Never);
    }

    [Test]
    public async Task Get_ForTheOrganizer_CountsHowManyChoseEachOption()
    {
        var created = await CreateAsync();
        _chosen[created.Id] = 4;

        var (items, _, status) = await _service.GetByCampIdAsync(_camp.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(items!.Single().Chosen, Is.EqualTo(4));
    }

    [Test]
    public async Task Get_ForAParentWithAnApplication_ShowsTheOptionsButNotHowManyChoseThem()
    {
        var created = await CreateAsync();
        _chosen[created.Id] = 4;
        var parent = Guid.NewGuid();
        _applications.Setup(a => a.ExistsForParentAsync(_camp.Id, parent, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (items, _, status) = await _service.GetByCampIdAsync(_camp.Id, parent, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(items!.Single().Name, Is.EqualTo("Autobus z Prahy"));
            Assert.That(items!.Single().Chosen, Is.Null);
        });
    }

    [Test]
    public async Task Get_WhileTheRegistrationIsOpen_ShowsTheOptionsToAnybodyWhoIsSignedIn()
    {
        _camp.IsRegistrationOpen = true;
        await CreateAsync();

        var (items, _, status) = await _service.GetByCampIdAsync(_camp.Id, Guid.NewGuid(), false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Get_ForAStrangerWhileTheRegistrationIsClosed_IsTheNotFoundOfAnEventThatDoesNotExist()
    {
        await CreateAsync();

        var (_, _, status) = await _service.GetByCampIdAsync(_camp.Id, Guid.NewGuid(), false);

        Assert.That(status, Is.EqualTo(404));
    }

    [Test]
    public async Task Admin_ReadsTheOptions_ButManagesNone()
    {
        var created = await CreateAsync();
        var admin = Guid.NewGuid();

        var read = await _service.GetByCampIdAsync(_camp.Id, admin, isAdmin: true);
        var create = await _service.CreateAsync(_camp.Id, admin, isAdmin: true, Bus("Admin autobus"));
        var update = await _service.UpdateAsync(_camp.Id, created.Id, admin, true, new UpdateTransportOptionRequest { Name = "Admin", Time = new TimeOnly(7, 0) });
        var delete = await _service.DeleteAsync(_camp.Id, created.Id, admin, true);

        Assert.Multiple(() =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(200));
            Assert.That(read.Response!.Single().Chosen, Is.EqualTo(0));
            Assert.That(create.StatusCode, Is.EqualTo(403));
            Assert.That(update.StatusCode, Is.EqualTo(403));
            Assert.That(delete.StatusCode, Is.EqualTo(403));
            Assert.That(_options, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AForeignOrganizer_ManagesNothing()
    {
        var created = await CreateAsync();
        var stranger = Guid.NewGuid();

        var create = await _service.CreateAsync(_camp.Id, stranger, false, Bus("Cizí"));
        var update = await _service.UpdateAsync(_camp.Id, created.Id, stranger, false, new UpdateTransportOptionRequest { Name = "Cizí", Time = new TimeOnly(7, 0) });
        var delete = await _service.DeleteAsync(_camp.Id, created.Id, stranger, false);

        Assert.Multiple(() =>
        {
            Assert.That(create.StatusCode, Is.EqualTo(403));
            Assert.That(update.StatusCode, Is.EqualTo(403));
            Assert.That(delete.StatusCode, Is.EqualTo(403));
            Assert.That(_options.Single().Name, Is.EqualTo("Autobus z Prahy"));
        });
    }
}
