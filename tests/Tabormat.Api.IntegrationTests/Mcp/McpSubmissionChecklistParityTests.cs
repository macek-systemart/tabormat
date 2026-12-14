using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The checklist of <c>submit_application</c> against the submission of the application (D-120, T7): the tool lists what is missing from a second copy of the rules, so a rule that
/// the submission gains or loses must show up here and not as an assistant that tells a parent that all is well and then fails, or that holds back an application the form would send.
/// Every state is built twice, one application is sent through the REST submission and the other through the tool; the checklist may be stricter than the submission only in the two
/// gaps that the forms demand and an assistant never fills (the birth number of a Czech child and the health insurance company), and in nothing else.
/// </summary>
[TestFixture]
public class McpSubmissionChecklistParityTests
{
    private const string BirthNumberGap = "child_birth_number";
    private const string InsuranceGap = "child_health_insurance";

    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;
    private ApiSession _parent = null!;
    private string _write = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "500", ["Mcp:WritePermitLimit"] = "500", ["Mcp:EmailEffectsPerUserPerHour"] = "500" });
        _organizer = await _host.Factory.RegisterReadyOrganizerAsync();
        _parent = await _host.Factory.RegisterParentAsync();
        _write = (await new OAuthClientHelper(_host).ObtainTokensAsync(_parent, "write", "Parity assistant")).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private Task<RawMcp.Reply> CallAsync(string tool, object arguments) => RawMcp.PostAsync(_host.NoRedirect, _write, RawMcp.CallTool(tool, arguments));

    private static string CodeOf(string error) => error switch
    {
        _ when error.Contains("souhlasy", StringComparison.Ordinal) => "consents",
        _ when error.Contains("údaje o dítěti", StringComparison.Ordinal) => "child",
        _ when error.Contains("zákonného zástupce", StringComparison.Ordinal) => "guardian",
        _ when error.Contains("povinná pole", StringComparison.Ordinal) => "custom_fields",
        _ when error.Contains("povinné dokumenty", StringComparison.Ordinal) => "documents",
        _ when error.Contains("již byla odeslána", StringComparison.Ordinal) => "already_submitted",
        _ when error.Contains("není otevřeno", StringComparison.Ordinal) => "registration_closed",
        _ => throw new AssertionException($"The submission refuses with a text the checklist has no code for: {error}"),
    };

    private static List<string> CodesOf(JsonNode result) =>
        [.. result["missing"]!.AsArray().Select(gap => gap!["code"]!.GetValue<string>())];

    /// <summary>One application of the state goes through the REST submission, an identical one through the tool; <paramref name="change"/> runs once both exist.</summary>
    private async Task<(HttpStatusCode RestStatus, string? RestError, JsonNode Tool, Guid ToolApplicationId)> BothAsync(Func<Task<Guid>> make, Func<Task>? change = null)
    {
        var forRest = await make();
        var forTool = await make();
        if (change is not null)
        {
            await change();
        }

        var rest = await _parent.SubmitResponseAsync(forRest);
        var restError = rest.IsSuccessStatusCode ? null : (await rest.Content.ReadFromJsonAsync<JsonNode>())?["error"]?.GetValue<string>();
        var reply = await CallAsync("submit_application", new { applicationId = forTool });
        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        return (rest.StatusCode, restError, McpReadWorld.StructuredOf(reply)!, forTool);
    }

    private async Task<bool> WasSentAsync(Guid applicationId) =>
        await _host.Factory.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => a.SubmittedAt != null).SingleAsync());

    /// <summary>The submission sends and the tool does too, or the submission refuses for a reason the checklist lists (and the tool sends nothing).</summary>
    private async Task AssertAgreeAsync(Func<Task<Guid>> make, string? restRefusal, Func<Task>? change = null)
    {
        var (status, error, tool, toolId) = await BothAsync(make, change);
        var codes = CodesOf(tool);
        if (restRefusal is null)
        {
            Assert.Multiple(() =>
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.OK), error);
                Assert.That(tool["submitted"]!.GetValue<bool>(), Is.True, "the checklist holds back what the submission would send: " + tool.ToJsonString());
                Assert.That(codes, Is.Empty);
            });
            Assert.That(await WasSentAsync(toolId), Is.True);
            return;
        }

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest), "the submission refuses");
            Assert.That(CodeOf(error!), Is.EqualTo(restRefusal), error);
            Assert.That(tool["submitted"]!.GetValue<bool>(), Is.False, "the tool sends what the submission refuses: " + tool.ToJsonString());
            Assert.That(codes, Does.Contain(restRefusal), "the checklist lists the reason the submission refuses for");
        });
        Assert.That(await WasSentAsync(toolId), Is.EqualTo(restRefusal == "already_submitted"), "a refused call sends nothing");
    }

    [Test]
    public async Task ABareDraft_IsRefusedByBoth_AndTheChecklistListsEveryPart()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(() => _parent.CreateDraftAsync(campId), "consents");

        var draft = await CallAsync("create_application_draft", new { campId });
        var tool = await CallAsync("submit_application", new { applicationId = Guid.Parse(McpReadWorld.StructuredOf(draft)!["applicationId"]!.GetValue<string>()) });
        Assert.That(CodesOf(McpReadWorld.StructuredOf(tool)!), Is.SupersetOf(new[] { "child", "guardian", "consents" }));
    }

    [Test]
    public async Task AChildOnly_IsRefusedByBoth()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(async () =>
        {
            var applicationId = await _parent.CreateDraftAsync(campId);
            await _parent.PutChildAsync(applicationId);
            return applicationId;
        }, "consents");
    }

    [Test]
    public async Task AChildAndAGuardianWithoutConsents_IsRefusedByBoth()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(async () =>
        {
            var applicationId = await _parent.CreateDraftAsync(campId);
            await _parent.PutChildAsync(applicationId);
            await _parent.PutGuardianAsync(applicationId);
            return applicationId;
        }, "consents");
    }

    [Test]
    public async Task WithoutTheChild_BothRefuse()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(async () =>
        {
            var applicationId = await _parent.CreateDraftAsync(campId);
            await _parent.PutGuardianAsync(applicationId);
            await _parent.PutConsentsAsync(applicationId);
            return applicationId;
        }, "child");
    }

    [Test]
    public async Task WithoutTheGuardian_BothRefuse()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(async () =>
        {
            var applicationId = await _parent.CreateDraftAsync(campId);
            await _parent.PutChildAsync(applicationId);
            await _parent.PutConsentsAsync(applicationId);
            return applicationId;
        }, "guardian");
    }

    [Test]
    public async Task ACompleteApplication_IsSentByBoth()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(() => _parent.CreateFilledDraftAsync(campId), restRefusal: null);
    }

    [Test]
    public async Task ARequiredQuestionWithoutAnAnswer_IsRefusedByBoth_AndAnAnsweredOneIsSentByBoth()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var fieldId = await CreateRequiredFieldAsync(campId);

        await AssertAgreeAsync(() => _parent.CreateFilledDraftAsync(campId), "custom_fields");
        await AssertAgreeAsync(async () =>
        {
            var applicationId = await _parent.CreateFilledDraftAsync(campId);
            var written = await CallAsync("update_application_custom_fields", new { applicationId, values = new[] { new { customFieldId = fieldId, value = "odpověď" } } });
            Assert.That(McpReadWorld.IsError(written), Is.False, written.Body);
            return applicationId;
        }, restRefusal: null);
    }

    [Test]
    public async Task ARequiredDocumentThatIsNotUploaded_IsRefusedByBoth()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        await _organizer.CreateRequiredDocumentAsync(campId, submissionRequired: true);

        await AssertAgreeAsync(() => _parent.CreateFilledDraftAsync(campId), "documents");
    }

    [Test]
    public async Task ADocumentThatIsNotRequiredBeforeSending_DoesNotHoldItBack()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        await _organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);

        await AssertAgreeAsync(() => _parent.CreateFilledDraftAsync(campId), restRefusal: null);
    }

    [Test]
    public async Task AClosedRegistration_IsRefusedByBoth()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(() => _parent.CreateFilledDraftAsync(campId), "registration_closed",
            change: async () => await CampFlow.EnsureAsync(await _organizer.SetRegistrationAsync(campId, false), HttpStatusCode.OK, "close registration"));
    }

    [Test]
    public async Task AnApplicationThatWasSent_IsRefusedByBoth_AndSaysSo()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(() => _parent.SubmitNewApplicationAsync(campId), "already_submitted");
    }

    // The two gaps only the forms demand: the submission sends a child without the birth number and the insurer (the row exists), the checklist holds the call back.
    [Test]
    public async Task TheBirthNumberOfACzechChildAndTheInsurer_AreGapsOfTheChecklistOnly()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        async Task<Guid> ChildWrittenByTheToolAsync(string nationality)
        {
            var applicationId = await _parent.CreateDraftAsync(campId);
            var child = await CallAsync("update_application_child", new { applicationId, firstName = "Anežka", lastName = "Testovací", dateOfBirth = "2014-05-10", gender = "Female", nationality });
            Assert.That(McpReadWorld.IsError(child), Is.False, child.Body);
            await _parent.PutGuardianAsync(applicationId);
            await _parent.PutConsentsAsync(applicationId);
            return applicationId;
        }

        var (czechStatus, czechError, czech, czechId) = await BothAsync(() => ChildWrittenByTheToolAsync("CZ"));
        var (slovakStatus, slovakError, slovak, slovakId) = await BothAsync(() => ChildWrittenByTheToolAsync("SK"));

        Assert.Multiple(() =>
        {
            Assert.That(czechStatus, Is.EqualTo(HttpStatusCode.OK), czechError);
            Assert.That(czech["submitted"]!.GetValue<bool>(), Is.False);
            Assert.That(CodesOf(czech), Is.EquivalentTo(new[] { BirthNumberGap, InsuranceGap }));
            Assert.That(slovakStatus, Is.EqualTo(HttpStatusCode.OK), slovakError);
            Assert.That(slovak["submitted"]!.GetValue<bool>(), Is.False);
            Assert.That(CodesOf(slovak), Is.EquivalentTo(new[] { InsuranceGap }), "a Slovak child has no birth number to demand");
        });
        Assert.That(await WasSentAsync(czechId), Is.False);
        Assert.That(await WasSentAsync(slovakId), Is.False);
    }

    // An application returned for completion goes the other way round: it is sent again even after the registration closed, and the link of the tool opens the completion, not the draft.
    [Test]
    public async Task AnApplicationReturnedForCompletion_IsSentAgainByBoth_EvenAfterTheRegistrationClosed()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        await AssertAgreeAsync(() => PendingCompletionAsync(campId), restRefusal: null,
            change: async () => await CampFlow.EnsureAsync(await _organizer.SetRegistrationAsync(campId, false), HttpStatusCode.OK, "close registration"));
    }

    [Test]
    public async Task AnApplicationReturnedForCompletion_WithANewRequiredQuestion_IsRefusedByBoth_AndTheLinkOpensTheCompletion()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        var (status, error, tool, toolId) = await BothAsync(() => PendingCompletionAsync(campId), change: () => CreateRequiredFieldAsync(campId));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest), error);
            Assert.That(CodeOf(error!), Is.EqualTo("custom_fields"));
            Assert.That(tool["submitted"]!.GetValue<bool>(), Is.False);
            Assert.That(CodesOf(tool), Does.Contain("custom_fields"));
            Assert.That(tool["continueUrl"]!.GetValue<string>(), Does.EndWith($"/parent/camps/{campId}/apply?completion={toolId}"), "the wizard is opened in the completion mode of this application");
        });
    }

    private async Task<Guid> PendingCompletionAsync(Guid campId)
    {
        var applicationId = await _parent.SubmitNewApplicationAsync(campId);
        var asked = await _organizer.Client.PatchAsJsonAsync($"/api/applications/{applicationId}/status",
            new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion, CompletionMessage = "Doplňte prosím údaje." });
        await CampFlow.EnsureAsync(asked, HttpStatusCode.OK, "request completion");
        return applicationId;
    }

    private async Task<Guid> CreateRequiredFieldAsync(Guid campId)
    {
        var created = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Povinná otázka", IsRequired = true });
        await CampFlow.EnsureAsync(created, HttpStatusCode.Created, "required custom field");
        return (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }
}
