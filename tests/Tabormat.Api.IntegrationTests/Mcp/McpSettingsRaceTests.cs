using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A save of the settings of the AI assistant that races another one, over PostgreSQL. The service decides from the row it read (the password only for turning the automatic use of
/// proposals on), so it writes only while the automatic use is still what it read: otherwise 409, nothing saved, nothing audited, nobody e-mailed. A save of the main switch alone does not
/// touch the automatic use at all. The other save is a repository that writes the row through a scope of its own right after the service read it.
/// </summary>
[TestFixture]
public class McpSettingsRaceTests
{
    private readonly WriteAfterRead _race = new();
    private IsolatedDatabase _database = null!;
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("mcp_settings_race");
        _world = await McpReadWorld.BuildAsync(
            new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value },
            services =>
            {
                services.AddScoped<McpInstanceSettingsRepository>();
                services.AddScoped<IMcpInstanceSettingsRepository>(provider => new RacedRepository(provider.GetRequiredService<McpInstanceSettingsRepository>(), _race));
            });
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _world.Dispose();
        await _database.DisposeAsync();
    }

    /// <summary>Every test starts from the defaults: the row there, the AI assistant on, the automatic use off.</summary>
    [SetUp]
    public Task ResetAsync()
    {
        _race.Disarm();
        return WriteRowAsync(mcpEnabled: true, autoApply: false);
    }

    private ApiSession Organizer => _world.SessionOf(Actor.OrganizerA);

    private Task<HttpResponseMessage> PutAsync(UpdateMcpSettingsRequest request)
    {
        // The clock of the host stands still: each save gets a moment of its own.
        _world.Host.Time.Advance(TimeSpan.FromMilliseconds(1));
        return Organizer.Client.PutAsJsonAsync("/api/mcp/settings", request);
    }

    private async Task TurnOnAsync()
    {
        var response = await PutAsync(new UpdateMcpSettingsRequest { AutoApplyProposals = true, ConfirmAutoApplyRisk = true, Password = Organizer.Password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    /// <summary>What another save leaves in the row: written straight, in a scope of its own (it is not the service under test).</summary>
    private Task WriteRowAsync(bool mcpEnabled, bool autoApply) => _world.WithDbAsync(async db =>
    {
        var row = await db.InstanceAiSettings.SingleOrDefaultAsync();
        if (row is null)
        {
            db.InstanceAiSettings.Add(new InstanceAiSettings { McpEnabled = mcpEnabled, AutoApplyProposals = autoApply, UpdatedAt = DateTime.UtcNow });
        }
        else
        {
            row.McpEnabled = mcpEnabled;
            row.AutoApplyProposals = autoApply;
            row.AutoApplyChangedAt = null;
            row.AutoApplyChangedByUserId = null;
        }

        return await db.SaveChangesAsync();
    });

    private Task<InstanceAiSettings?> RowAsync() => _world.WithDbAsync(db => db.InstanceAiSettings.AsNoTracking().SingleOrDefaultAsync());

    private Task<int> AuditCountAsync() => _world.WithDbAsync(db => db.InstanceAuditEntries.CountAsync());

    private int EnabledEmails() => _world.Host.Factory.EmailQueue.EmailsTo(Organizer.Email).Count(e => e.TemplateCode == AiAutoApplyNotificationService.TemplateCode);

    private static async Task AssertChangedMeanwhileAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await response.Content.ReadAsStringAsync());
        Assert.That((await response.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>(), Is.EqualTo(McpInstanceSettingsService.ChangedMeanwhileText));
    }

    // The page still shows the automatic use on and sends it on again (no password: it is not turned on); another save turned it off between the read and the write of this one.
    // A stale "already on" must not turn it back on without the password.
    [Test]
    public async Task KeepingItOn_AfterItWasTurnedOffMeanwhile_IsRefused_AndLeavesItOff()
    {
        await TurnOnAsync();
        var auditBefore = await AuditCountAsync();
        _race.Arm(() => WriteRowAsync(mcpEnabled: true, autoApply: false));

        var response = await PutAsync(new UpdateMcpSettingsRequest { AutoApplyProposals = true });

        await AssertChangedMeanwhileAsync(response);
        var settings = await Organizer.Client.GetFromJsonAsync<McpSettingsResponse>("/api/mcp/settings");
        Assert.Multiple(async () =>
        {
            Assert.That((await RowAsync())!.AutoApplyProposals, Is.False, "the automatic use stays off");
            Assert.That(await AuditCountAsync(), Is.EqualTo(auditBefore), "nothing goes to the audit");
            Assert.That(settings!.AutoApplyProposals, Is.False, "the page loaded again says what is stored");
        });
    }

    // The main switch alone names no automatic use: its save keeps whatever the automatic use is now, never the stale value it read.
    [Test]
    public async Task TheMainSwitchAlone_DoesNotTurnTheAutomaticUseBackOn()
    {
        await TurnOnAsync();
        _race.Arm(() => WriteRowAsync(mcpEnabled: true, autoApply: false));

        var response = await PutAsync(new UpdateMcpSettingsRequest { Enabled = false });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var row = (await RowAsync())!;
        Assert.That((row.McpEnabled, row.AutoApplyProposals), Is.EqualTo((false, false)));
    }

    // Two organizers turn it on at once: the password of the later one is right, but the row it decided from is gone; it saves nothing, says so, and the audit and the e-mail stay with the
    // save that turned it on.
    [Test]
    public async Task TurningItOn_AfterSomeoneTurnedItOnMeanwhile_IsRefused_WithoutAuditOrEmail()
    {
        var auditBefore = await AuditCountAsync();
        var emailsBefore = EnabledEmails();
        _race.Arm(() => WriteRowAsync(mcpEnabled: true, autoApply: true));

        var response = await PutAsync(new UpdateMcpSettingsRequest { AutoApplyProposals = true, ConfirmAutoApplyRisk = true, Password = Organizer.Password });

        await AssertChangedMeanwhileAsync(response);
        Assert.Multiple(async () =>
        {
            Assert.That(await AuditCountAsync(), Is.EqualTo(auditBefore), "no entry: this save switched nothing");
            Assert.That(EnabledEmails(), Is.EqualTo(emailsBefore), "no e-mail: this save switched nothing");
            Assert.That((await RowAsync())!.AutoApplyChangedByUserId, Is.Null, "the row keeps what the other save wrote");
        });
    }

    // Without the row (it reads as the defaults) the first save adds it; a first save that raced another first save is refused when the other one switched the automatic use, and adds no
    // second row nor fails on the key when it did not.
    [Test]
    public async Task TheFirstSave_AddsTheRow_AndRacesAnotherFirstSaveSafely()
    {
        await _world.WithDbAsync(db => db.InstanceAiSettings.ExecuteDeleteAsync());
        var first = await PutAsync(new UpdateMcpSettingsRequest { Enabled = false });
        var afterFirst = await RowAsync();

        await _world.WithDbAsync(db => db.InstanceAiSettings.ExecuteDeleteAsync());
        _race.Arm(() => WriteRowAsync(mcpEnabled: true, autoApply: false));
        var plain = await PutAsync(new UpdateMcpSettingsRequest { Enabled = false });
        var afterPlain = await RowAsync();

        await _world.WithDbAsync(db => db.InstanceAiSettings.ExecuteDeleteAsync());
        _race.Arm(() => WriteRowAsync(mcpEnabled: true, autoApply: true));
        var keptOff = await PutAsync(new UpdateMcpSettingsRequest { AutoApplyProposals = false });

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK), await first.Content.ReadAsStringAsync());
        Assert.That((afterFirst!.McpEnabled, afterFirst.AutoApplyProposals), Is.EqualTo((false, false)), "the first save adds the row with the defaults and its switch");
        Assert.That(plain.StatusCode, Is.EqualTo(HttpStatusCode.OK), await plain.Content.ReadAsStringAsync());
        Assert.That((afterPlain!.McpEnabled, afterPlain.AutoApplyProposals), Is.EqualTo((false, false)), "the row of the other first save gets the main switch");
        await AssertChangedMeanwhileAsync(keptOff);
        Assert.That((await RowAsync())!.AutoApplyProposals, Is.True, "the automatic use the other first save turned on stays");
    }

    /// <summary>One write of "another save", run once, right after the next read of the row.</summary>
    private sealed class WriteAfterRead
    {
        private Func<Task>? _write;

        public void Arm(Func<Task> write) => _write = write;

        public void Disarm() => _write = null;

        public Task RunOnceAsync() => Interlocked.Exchange(ref _write, null)?.Invoke() ?? Task.CompletedTask;
    }

    private sealed class RacedRepository(McpInstanceSettingsRepository inner, WriteAfterRead race) : IMcpInstanceSettingsRepository
    {
        public async Task<InstanceAiSettings?> GetSettingsAsync(CancellationToken cancellationToken = default)
        {
            var read = await inner.GetSettingsAsync(cancellationToken);
            await race.RunOnceAsync();
            return read;
        }

        public Task<List<McpToolSetting>> ListToolsAsync(CancellationToken cancellationToken = default) => inner.ListToolsAsync(cancellationToken);

        public Task<bool> SaveSettingsAsync(InstanceAiSettingsUpdate update, CancellationToken cancellationToken = default) => inner.SaveSettingsAsync(update, cancellationToken);

        public Task SaveToolsAsync(IReadOnlyCollection<(string Name, bool Enabled)> tools, Guid userId, DateTime now, CancellationToken cancellationToken = default) =>
            inner.SaveToolsAsync(tools, userId, now, cancellationToken);
    }
}
