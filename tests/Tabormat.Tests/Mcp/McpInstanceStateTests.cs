using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.Mcp;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The decision of the server about MCP: on unless the operator turned it off (<c>Mcp:Enabled</c>), and always off on the public demo, which wins as the reason
/// whatever <c>Mcp:Enabled</c> says. The choices of the owner come from the database (the defaults while there is no row) and are kept for a while: a save forgets
/// them at once, another instance of the API reads them again after <see cref="McpInstanceState.Lifetime"/>.
/// </summary>
[TestFixture]
public class McpInstanceStateTests
{
    private sealed class Demo(bool enabled) : IDemoMode
    {
        public bool IsEnabled => enabled;
    }

    /// <summary>The database of the choices of the owner, in memory; <see cref="Reads"/> counts how often it was asked.</summary>
    private sealed class Store : IMcpInstanceSettingsRepository
    {
        public InstanceAiSettings? Settings { get; set; }

        public List<McpToolSetting> Tools { get; } = [];

        public int Reads { get; private set; }

        public Task<InstanceAiSettings?> GetSettingsAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(Settings);
        }

        public Task<List<McpToolSetting>> ListToolsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Tools.ToList());

        public Task<bool> SaveSettingsAsync(InstanceAiSettingsUpdate update, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SaveToolsAsync(IReadOnlyCollection<(string Name, bool Enabled)> tools, Guid userId, DateTime now, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero));

    private McpInstanceState StateOf(Store store, bool mcpEnabled = true, bool demo = false)
    {
        var services = new ServiceCollection().AddScoped<IMcpInstanceSettingsRepository>(_ => store).BuildServiceProvider();
        return new McpInstanceState(Options.Create(new McpSettings { Enabled = mcpEnabled }), new Demo(demo), services.GetRequiredService<IServiceScopeFactory>(), _time);
    }

    [TestCase(true, false, true, null)]
    [TestCase(false, false, false, McpNotConfiguredReasons.Environment)]
    [TestCase(true, true, false, McpNotConfiguredReasons.Demo)]
    [TestCase(false, true, false, McpNotConfiguredReasons.Demo, Description = "the demo is the reason even when the operator turned MCP off too")]
    public async Task TheServer_DecidesWhetherMcpIsConfigured(bool mcpEnabled, bool demo, bool configured, string? reason)
    {
        var snapshot = await StateOf(new Store(), mcpEnabled, demo).GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Configured, Is.EqualTo(configured));
            Assert.That(snapshot.NotConfiguredReason, Is.EqualTo(reason));
            Assert.That(snapshot.Available, Is.EqualTo(configured), "the owner has not turned it off");
            Assert.That(snapshot.EnabledByOwner, Is.True);
            Assert.That(snapshot.AutoApplyProposals, Is.False, "proposals of the AI wait for a click unless the owner says otherwise");
            Assert.That(snapshot.AllowSensitiveData, Is.False, "the sensitive values stay out unless the owner says otherwise");
            Assert.That(snapshot.DisabledTools, Is.Empty);
        });
    }

    [Test]
    public void McpIsOnByDefault()
    {
        Assert.That(new McpSettings().Enabled, Is.True);
    }

    [Test]
    public async Task TheChoicesOfTheOwner_AreReadFromTheDatabase()
    {
        var store = new Store { Settings = new InstanceAiSettings { McpEnabled = false, AutoApplyProposals = true, AllowSensitiveData = true } };
        store.Tools.Add(new McpToolSetting { ToolName = "get_camp", Enabled = false });
        store.Tools.Add(new McpToolSetting { ToolName = "list_organizer_camps", Enabled = true });

        var snapshot = await StateOf(store).GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Configured, Is.True);
            Assert.That(snapshot.EnabledByOwner, Is.False);
            Assert.That(snapshot.Available, Is.False, "the owner turned it off");
            Assert.That(snapshot.AutoApplyProposals, Is.True);
            Assert.That(snapshot.AllowSensitiveData, Is.True);
            Assert.That(snapshot.DisabledTools, Is.EquivalentTo(new[] { "get_camp" }), "a tool switched back on is not off");
            Assert.That(snapshot.IsToolDisabled("get_camp"), Is.True);
            Assert.That(snapshot.IsToolDisabled("list_organizer_camps"), Is.False);
        });
    }

    [Test]
    public async Task TheChoices_AreKeptForTheirLifetime_AndReadAgainAfterIt()
    {
        var store = new Store { Settings = new InstanceAiSettings { McpEnabled = true } };
        var state = StateOf(store);
        await state.GetAsync();

        store.Settings = new InstanceAiSettings { McpEnabled = false };
        _time.Advance(McpInstanceState.Lifetime - TimeSpan.FromSeconds(1));
        var kept = await state.GetAsync();
        _time.Advance(TimeSpan.FromSeconds(1));
        var read = await state.GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(kept.EnabledByOwner, Is.True, "another instance saved it; this one keeps what it read until the lifetime is over");
            Assert.That(read.EnabledByOwner, Is.False);
            Assert.That(store.Reads, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ASave_ForgetsTheKeptChoices_AtOnce()
    {
        var store = new Store { Settings = new InstanceAiSettings { McpEnabled = true } };
        var state = StateOf(store);
        await state.GetAsync();

        store.Settings = new InstanceAiSettings { McpEnabled = false };
        state.Invalidate();

        Assert.That((await state.GetAsync()).EnabledByOwner, Is.False);
    }
}
