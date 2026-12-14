using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>The "Doprava" tab of an event (D-145): the options there and back, a form that cannot change the direction of an option, and a delete that the server may refuse for a chosen one.</summary>
[TestFixture]
public class CampTransportTabTests
{
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly Guid BusThere = Guid.NewGuid();
    private static readonly Guid BusBack = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<CampTransportTab> Render()
    {
        var cut = _ctx.Render<CampTransportTab>(p => p.Add(x => x.CampId, CampId));
        cut.WaitForState(() => cut.FindAll("[data-transport-option], [role='alert']").Count > 0 || cut.Markup.Contains("Žádná doprava"), TimeSpan.FromSeconds(5));
        return cut;
    }

    private static List<TransportOptionResponse> Both() =>
    [
        new() { Id = BusThere, CampId = CampId, Direction = TransportDirection.Outbound, Name = "Autobus z Prahy", Place = "Florenc, stání 12", Time = new TimeOnly(7, 30), Chosen = 12 },
        new() { Id = BusBack, CampId = CampId, Direction = TransportDirection.Return, Name = "Autobus do Prahy", Time = new TimeOnly(16, 0), Chosen = 0 },
    ];

    private static IElement FieldOf(IRenderedComponent<CampTransportTab> cut, string label)
    {
        var labelElement = cut.Find("[data-transport-form]").QuerySelectorAll("label").First(l => l.TextContent.Replace("*", string.Empty).Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    [Test]
    public void WithoutOptions_SaysThatNoTransportIsOffered()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Žádná doprava"));
            Assert.That(cut.FindAll("[data-transport-option]"), Is.Empty);
        });
    }

    [Test]
    public void TheOptions_AreGroupedByDirection_WithThePlaceTheHourAndHowManyChoseThem()
    {
        _apiClient.Options = Both();

        var cut = Render();

        var there = cut.Find("[data-transport-group='Outbound']");
        var back = cut.Find("[data-transport-group='Return']");
        Assert.Multiple(() =>
        {
            Assert.That(there.TextContent, Does.Contain("Autobus z Prahy").And.Contain("07:30").And.Contain("Florenc, stání 12").And.Contain("Zvolilo ji 12 přihlášek."));
            Assert.That(back.TextContent, Does.Contain("Autobus do Prahy").And.Contain("16:00").And.Contain("Zatím ji nikdo nezvolil."));
        });
    }

    [Test]
    public void AddingAnOption_NeedsANameAndAnHour_AndSendsThemTrimmed()
    {
        var cut = Render();
        cut.Find("[data-add-transport]").Click();

        cut.Find("[data-save-transport]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Název je povinný.").And.Contain("Zadejte čas"));
            Assert.That(_apiClient.Created, Is.Empty);
        });

        FieldOf(cut, "Směr").Change(nameof(TransportDirection.Return));
        FieldOf(cut, "Název").Input("  Autobus do Prahy ");
        FieldOf(cut, "Místo").Input(" Brána tábora ");
        FieldOf(cut, "Čas").Input("16:00");
        cut.Find("[data-save-transport]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Created, Has.Count.EqualTo(1)));
        var body = _apiClient.Created.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(body.Direction, Is.EqualTo(TransportDirection.Return));
            Assert.That(body.Name, Is.EqualTo("Autobus do Prahy"));
            Assert.That(body.Place, Is.EqualTo("Brána tábora"));
            Assert.That(body.Time, Is.EqualTo(new TimeOnly(16, 0)));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Doprava je uložená." }));
            Assert.That(cut.FindAll("[data-transport-form]"), Is.Empty, "the form closes after a save");
            Assert.That(cut.FindAll("[data-transport-option]"), Has.Count.EqualTo(1), "the list is read again");
        });
    }

    [Test]
    public void EditingAnOption_FillsTheForm_AndTheDirectionIsNotAField()
    {
        _apiClient.Options = Both();
        var cut = Render();

        cut.Find($"[data-edit-transport='{BusThere}']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-transport-direction]").TextContent, Does.Contain("Tam").And.Contain("směr se nemění"));
            Assert.That(FieldOf(cut, "Název").GetAttribute("value"), Is.EqualTo("Autobus z Prahy"));
            Assert.That(FieldOf(cut, "Čas").GetAttribute("value"), Is.EqualTo("07:30"));
        });

        FieldOf(cut, "Čas").Input("08:15");
        cut.Find("[data-save-transport]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updated, Has.Count.EqualTo(1)));
        var (optionId, body) = _apiClient.Updated.Single();
        Assert.Multiple(() =>
        {
            Assert.That(optionId, Is.EqualTo(BusThere));
            Assert.That(body.Time, Is.EqualTo(new TimeOnly(8, 15)));
            Assert.That(body.Name, Is.EqualTo("Autobus z Prahy"));
        });
    }

    [Test]
    public void ARefusedSave_ShowsTheServersSentence_AndKeepsTheForm()
    {
        _apiClient.SaveException = ApiErrorResponses.ServiceError(400, "Akce už má nejvýš 30 možností dopravy.");
        var cut = Render();
        cut.Find("[data-add-transport]").Click();
        FieldOf(cut, "Název").Input("Autobus");
        FieldOf(cut, "Čas").Input("07:30");

        cut.Find("[data-save-transport]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-transport-error]").TextContent, Does.Contain("nejvýš 30")));
        Assert.That(cut.FindAll("[data-transport-form]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void Delete_AsksFirst_AndRemovesAnOptionNobodyChose()
    {
        _apiClient.Options = Both();
        var cut = Render();

        cut.Find($"[data-delete-transport='{BusBack}']").Click();
        Assert.That(cut.Markup, Does.Contain("Opravdu chcete smazat možnost „Autobus do Prahy“?"));
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Deleted, Is.EqualTo(new[] { BusBack })));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Doprava je smazaná." }));
            Assert.That(cut.FindAll("[data-transport-option]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Delete_OfAChosenOption_ShowsTheConflictOfTheServer_AndKeepsTheOption()
    {
        _apiClient.Options = Both();
        _apiClient.DeleteException = ApiErrorResponses.ServiceError(409, "Tuto dopravu už někdo zvolil. Upravte ji a dejte vědět těm, kdo ji zvolili.");
        var cut = Render();

        cut.Find($"[data-delete-transport='{BusThere}']").Click();
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-transport-list-error]").TextContent, Does.Contain("už někdo zvolil")));
        Assert.That(cut.FindAll("[data-transport-option]"), Has.Count.EqualTo(2));
    }

    [Test]
    public void AFailedLoad_ShowsTheError()
    {
        _apiClient.LoadException = ApiErrorResponses.ServiceError(500, "Server selhal.");

        var cut = _ctx.Render<CampTransportTab>(p => p.Add(x => x.CampId, CampId));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Server selhal.")));
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public List<TransportOptionResponse> Options { get; set; } = [];
        public Exception? LoadException { get; set; }
        public Exception? SaveException { get; set; }
        public Exception? DeleteException { get; set; }
        public List<(Guid CampId, CreateTransportOptionRequest Body)> Created { get; } = [];
        public List<(Guid OptionId, UpdateTransportOptionRequest Body)> Updated { get; } = [];
        public List<Guid> Deleted { get; } = [];

        public override Task<ICollection<TransportOptionResponse>> GetTransportOptionsAsync(Guid campId, CancellationToken cancellationToken = default) =>
            LoadException is null
                ? Task.FromResult<ICollection<TransportOptionResponse>>(Options.ToList())
                : Task.FromException<ICollection<TransportOptionResponse>>(LoadException);

        public override Task<TransportOptionResponse> CreateTransportOptionAsync(Guid campId, CreateTransportOptionRequest body, CancellationToken cancellationToken = default)
        {
            Created.Add((campId, body));
            if (SaveException is not null)
            {
                return Task.FromException<TransportOptionResponse>(SaveException);
            }

            var created = new TransportOptionResponse { Id = Guid.NewGuid(), CampId = campId, Direction = body.Direction, Name = body.Name, Place = body.Place, Time = body.Time, Chosen = 0 };
            Options.Add(created);
            return Task.FromResult(created);
        }

        public override Task<TransportOptionResponse> UpdateTransportOptionAsync(Guid campId, Guid optionId, UpdateTransportOptionRequest body, CancellationToken cancellationToken = default)
        {
            Updated.Add((optionId, body));
            if (SaveException is not null)
            {
                return Task.FromException<TransportOptionResponse>(SaveException);
            }

            var option = Options.Single(o => o.Id == optionId);
            option.Name = body.Name;
            option.Place = body.Place;
            option.Time = body.Time;
            return Task.FromResult(option);
        }

        public override Task DeleteTransportOptionAsync(Guid campId, Guid optionId, CancellationToken cancellationToken = default)
        {
            if (DeleteException is not null)
            {
                return Task.FromException(DeleteException);
            }

            Deleted.Add(optionId);
            Options.RemoveAll(o => o.Id == optionId);
            return Task.CompletedTask;
        }
    }
}
