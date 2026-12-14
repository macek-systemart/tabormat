using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// An edit of an existing Select / MultiSelect question through <c>update_camp_custom_field</c> (B-399): the service ended every edit of such a question with a conflict (the options are
/// replaced as a whole and the new ones carried a key of their own), so an AI client could not even make it required: a call sends the current options back to the service, which
/// replaces them in the same way. The options themselves are written in the application only (fourth correction round), so the tool has no argument for them.
/// </summary>
[TestFixture]
public class McpCustomFieldOptionsTests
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
        _write = (await new OAuthClientHelper(_host).ObtainTokensAsync(_organizer, "write", "Options assistant")).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private async Task<CustomFieldResponse> RestQuestionAsync(CustomFieldType type, params (string Value, string Label)[] options)
    {
        var created = await _organizer.Client.PostAsJsonAsync($"/api/camps/{_campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = type, Label = $"Volba {Guid.NewGuid():N}"[..20],
            Options = [.. options.Select((o, i) => new CustomFieldOptionDto { Value = o.Value, Label = o.Label, SortOrder = i })],
        });
        await CampFlow.EnsureAsync(created, System.Net.HttpStatusCode.Created, "create the question");
        return (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!;
    }

    private Task<RawMcp.Reply> CallAsync(string tool, object arguments)
    {
        // The fake clock stands still: two calls would write audit entries with one and the same moment and "the last entry" would be a coin toss.
        _host.Time.Advance(TimeSpan.FromMilliseconds(1));
        return RawMcp.PostAsync(_host.NoRedirect, _write, RawMcp.CallTool(tool, arguments));
    }

    private async Task<CustomFieldResponse> StoredAsync(Guid fieldId) =>
        (await _organizer.Client.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{_campId}/custom-fields"))!.Single(f => f.Id == fieldId);

    private static string[] Described(IEnumerable<CustomFieldOptionResponse> options) => [.. options.OrderBy(o => o.SortOrder).Select(o => $"{o.Value}={o.Label}")];

    [Test]
    public async Task UpdateOfAnotherProperty_KeepsTheOptionsOfTheQuestion()
    {
        var field = await RestQuestionAsync(CustomFieldType.Select, ("s", "S"), ("m", "M"), ("l", "L"));

        var reply = await CallAsync("update_camp_custom_field", new { campId = _campId, fieldId = field.Id, isRequired = true });

        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.TextOf(reply));
        var stored = await StoredAsync(field.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.Label, Is.EqualTo(field.Label), "the name is written in the application only");
            Assert.That((stored.IsRequired, stored.SortOrder), Is.EqualTo((true, field.SortOrder)), "the position is written in the application only (D-121)");
            Assert.That(Described(stored.Options!), Is.EqualTo(new[] { "s=S", "m=M", "l=L" }), "the options are as they were");
        });
    }
}
