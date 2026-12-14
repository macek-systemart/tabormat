using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The sensitivity of a custom question through the write tool (D-120): an AI client can turn it on, never off. A text in a mail that steers the assistant must not be able to make
/// the answers of the parents readable by the read tools. The organizer himself turns it off in the application (REST), which does not change. The questions are made and renamed in
/// the application only (fourth correction round), so there is no name to judge here.
/// </summary>
[TestFixture]
public class McpCustomFieldSensitivityTests
{
    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;
    private Guid _campId;
    private string _write = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "500", ["Mcp:WritePermitLimit"] = "500" });
        _organizer = await _host.Factory.RegisterReadyOrganizerAsync();
        _campId = await _organizer.CreateCampAsync();
        _write = (await new OAuthClientHelper(_host).ObtainTokensAsync(_organizer, "write", "Sensitivity assistant")).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private async Task<Guid> RestFieldAsync(string label, bool sensitive)
    {
        var created = await _organizer.Client.PostAsJsonAsync($"/api/camps/{_campId}/custom-fields", new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = label, IsSensitive = sensitive });
        await CampFlow.EnsureAsync(created, System.Net.HttpStatusCode.Created, $"custom field {label}");
        return (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    private Task<RawMcp.Reply> CallAsync(string tool, object arguments)
    {
        // The fake clock stands still: two calls would write audit entries with one and the same moment and "the last entry" would be a coin toss.
        _host.Time.Advance(TimeSpan.FromMilliseconds(1));
        return RawMcp.PostAsync(_host.NoRedirect, _write, RawMcp.CallTool(tool, arguments));
    }

    private async Task<(bool Sensitive, string Label)> StoredAsync(Guid fieldId)
    {
        var fields = await _organizer.Client.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{_campId}/custom-fields");
        var field = fields!.Single(f => f.Id == fieldId);
        return (field.IsSensitive, field.Label);
    }

    private async Task<McpAuditEntry> LastAuditAsync(string tool)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().McpAuditEntries.AsNoTracking()
            .Where(e => e.UserId == _organizer.UserId && e.Tool == tool).OrderByDescending(e => e.CreatedAt).FirstAsync();
    }

    [Test]
    public async Task TurningItOff_IsRefused_NothingChanges_AndTheAuditSaysItWasAnError()
    {
        var fieldId = await RestFieldAsync($"Pozn {Guid.NewGuid():N}"[..20], sensitive: true);

        var reply = await CallAsync("update_camp_custom_field", new { campId = _campId, fieldId, isSensitive = false, isRequired = true });

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(CampWriteTools.SensitivityOffText));
        var stored = await StoredAsync(fieldId);
        Assert.That(stored.Sensitive, Is.True, "the question stays sensitive");
        Assert.That(stored.Label, Does.StartWith("Pozn "), "nothing of the refused call was applied");
        var audit = await LastAuditAsync("update_camp_custom_field");
        Assert.That(audit.Outcome, Is.EqualTo(McpAuditOutcome.Error));
        Assert.That(audit.StatusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task TurningItOn_Passes()
    {
        var fieldId = await RestFieldAsync($"Obecné {Guid.NewGuid():N}"[..20], sensitive: false);

        var reply = await CallAsync("update_camp_custom_field", new { campId = _campId, fieldId, isSensitive = true });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(McpReadWorld.StructuredOf(reply)!["isSensitive"]!.GetValue<bool>(), Is.True);
        Assert.That((await StoredAsync(fieldId)).Sensitive, Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AnUpdateThatOmitsIsSensitive_LeavesItAsItWas(bool sensitive)
    {
        var fieldId = await RestFieldAsync($"Pole {Guid.NewGuid():N}"[..20], sensitive);

        var reply = await CallAsync("update_camp_custom_field", new { campId = _campId, fieldId, isRequired = true });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That((await StoredAsync(fieldId)).Sensitive, Is.EqualTo(sensitive));
    }

    [Test]
    public async Task AnExplicitFalseOnAnOrdinaryQuestion_Passes_AndChangesNothing()
    {
        var fieldId = await RestFieldAsync($"Barva {Guid.NewGuid():N}"[..20], sensitive: false);

        var reply = await CallAsync("update_camp_custom_field", new { campId = _campId, fieldId, isSensitive = false, isRequired = true });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That((await StoredAsync(fieldId)).Sensitive, Is.False);
    }

    [Test]
    public async Task TheOrganizerInTheApplication_StillTurnsItOffThroughRest()
    {
        var fieldId = await RestFieldAsync($"Alergie {Guid.NewGuid():N}"[..20], sensitive: true);

        var put = await _organizer.Client.PutAsJsonAsync($"/api/camps/{_campId}/custom-fields/{fieldId}", new UpdateCustomFieldRequest { Label = "Alergie", IsSensitive = false });

        Assert.That(put.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.OK));
        Assert.That((await StoredAsync(fieldId)).Sensitive, Is.False, "the decision of the organizer in the application is his");
    }
}
