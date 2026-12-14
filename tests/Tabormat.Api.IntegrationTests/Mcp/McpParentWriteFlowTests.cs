using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A parent prepares and sends an application through an AI client (D-120): a call changes only what it sends, and what an assistant must not touch (the birth number, the health
/// insurance company, the health text of the child) is never written, read or deleted by the tools; the consents are not theirs either.
/// </summary>
[TestFixture]
public class McpParentWriteFlowTests
{
    private const string HealthText = "Astma, alergie na pyl";

    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;
    private ApiSession _parent = null!;
    private Guid _campId;
    private string _write = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "500", ["Mcp:WritePermitLimit"] = "500" });
        _organizer = await _host.Factory.RegisterReadyOrganizerAsync();
        _campId = await _organizer.CreateOpenCampAsync();
        _parent = await _host.Factory.RegisterParentAsync();
        _write = (await new OAuthClientHelper(_host).ObtainTokensAsync(_parent, "write", "Parent assistant")).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private Task<RawMcp.Reply> CallAsync(string tool, object arguments) => RawMcp.PostAsync(_host.NoRedirect, _write, RawMcp.CallTool(tool, arguments));

    /// <summary>A draft with the child (the birth number, the insurer, the health text), a guardian and the consents, written the way the parent does it in the application.</summary>
    private async Task<Guid> FilledDraftWithHealthDataAsync()
    {
        var applicationId = await _parent.CreateDraftAsync(_campId);
        var child = await _parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = "Tomáš",
            LastName = "Testovací",
            Nationality = "CZ",
            BirthNumber = CampFlow.ValidBirthNumber,
            Gender = Gender.Male,
            HealthInsuranceCompanyOther = "VZP",
            HealthRestrictions = HealthText,
        });
        await CampFlow.EnsureAsync(child, System.Net.HttpStatusCode.OK, "child with health data");
        await _parent.PutGuardianAsync(applicationId);
        await _parent.PutConsentsAsync(applicationId);
        return applicationId;
    }

    private async Task<GetChildInfoResponse> ChildAsync(Guid applicationId) =>
        (await _parent.Client.GetFromJsonAsync<GetChildInfoResponse>($"/api/applications/{applicationId}/child"))!;

    private async Task<GetGuardiansResponse> GuardiansAsync(Guid applicationId) =>
        (await _parent.Client.GetFromJsonAsync<GetGuardiansResponse>($"/api/applications/{applicationId}/guardians"))!;

    [Test]
    public async Task UpdatingTheChild_WithOnlyTheFirstName_ChangesOnlyIt_AndNeverTouchesTheBirthNumberTheInsurerOrTheHealthText()
    {
        var applicationId = await FilledDraftWithHealthDataAsync();
        var before = await ChildAsync(applicationId);

        var reply = await CallAsync("update_application_child", new { applicationId, firstName = "Matyáš" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var after = await ChildAsync(applicationId);
        Assert.Multiple(() =>
        {
            Assert.That(after.FirstName, Is.EqualTo("Matyáš"));
            Assert.That(after.LastName, Is.EqualTo(before.LastName), "an omitted field is never wiped");
            Assert.That(after.DateOfBirth, Is.EqualTo(before.DateOfBirth));
            Assert.That(after.Gender, Is.EqualTo(before.Gender));
            Assert.That(after.Nationality, Is.EqualTo(before.Nationality));
            Assert.That(after.BirthNumber, Is.EqualTo(CampFlow.ValidBirthNumber), "the birth number is the parent's own to write");
            Assert.That(after.HealthInsuranceCompanyOther, Is.EqualTo("VZP"));
            Assert.That(after.HealthRestrictions, Is.EqualTo(HealthText));
        });
    }

    [Test]
    public async Task UpdatingTheChild_WithTheNamesAndTheGender_ChangesThem_AndTheDateAndTheNationalityOfAChildWithABirthNumberAreNotTheirs()
    {
        var applicationId = await FilledDraftWithHealthDataAsync();
        var before = await ChildAsync(applicationId);

        var reply = await CallAsync("update_application_child", new { applicationId, firstName = "Eliška", lastName = "Nová", gender = "Female" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var after = await ChildAsync(applicationId);
        Assert.Multiple(() =>
        {
            Assert.That((after.FirstName, after.LastName, after.Gender), Is.EqualTo(("Eliška", "Nová", Gender.Female)));
            Assert.That((after.Nationality, after.DateOfBirth), Is.EqualTo((before.Nationality, before.DateOfBirth)));
            Assert.That(after.BirthNumber, Is.EqualTo(CampFlow.ValidBirthNumber));
            Assert.That(after.HealthInsuranceCompanyOther, Is.EqualTo("VZP"));
            Assert.That(after.HealthRestrictions, Is.EqualTo(HealthText));
        });

        // The date of a Czech child is the one the birth number gives and the number is not the assistant's to read, so neither the date nor the nationality that decides it is changed here (A6).
        var date = await CallAsync("update_application_child", new { applicationId, dateOfBirth = "2014-05-10" });
        var nationality = await CallAsync("update_application_child", new { applicationId, nationality = "SK" });

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(date), Is.True, date.Body);
            Assert.That(McpReadWorld.IsError(nationality), Is.True, nationality.Body);
        });
        var unchanged = await ChildAsync(applicationId);
        Assert.That((unchanged.Nationality, unchanged.DateOfBirth), Is.EqualTo((before.Nationality, before.DateOfBirth)));
    }

    [Test]
    public async Task TheAnswersOfEveryTool_AParentCallsOnAChildWithHealthData_NeverHoldTheBirthNumberTheInsurerOrTheHealthText()
    {
        var plainId = await CreateFieldAsync("Oblíbená hra", sensitive: false);
        var applicationId = await FilledDraftWithHealthDataAsync();

        var replies = new[]
        {
            await CallAsync("update_application_child", new { applicationId, firstName = "Matyáš" }),
            await CallAsync("update_application_guardians", new { applicationId, phone = "777999111" }),
            await CallAsync("update_application_custom_fields", new { applicationId, values = new[] { new { customFieldId = plainId, value = "schovávaná" } } }),
            await CallAsync("submit_application", new { applicationId }),
        };

        foreach (var reply in replies)
        {
            Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
            // The ids are hex and may hold four digits in a row by chance: they are not what is looked for.
            var answer = System.Text.RegularExpressions.Regex.Replace(McpReadWorld.Searchable(reply), "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", string.Empty);
            Assert.That(answer, Does.Not.Contain("1005").And.Not.Contain("140510").And.Not.Contain("VZP").And.Not.Contain("Astma").And.Not.Contain("pyl"), reply.Body);
        }
    }

    [Test]
    public async Task UpdatingTheGuardians_WithOnlyThePhone_ChangesOnlyIt_AndTheAccountEmailAndTheAddressStay()
    {
        var applicationId = await FilledDraftWithHealthDataAsync();
        var before = (await GuardiansAsync(applicationId)).PrimaryGuardian!;

        var reply = await CallAsync("update_application_guardians", new { applicationId, phone = "777999111" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var after = (await GuardiansAsync(applicationId)).PrimaryGuardian!;
        Assert.Multiple(() =>
        {
            Assert.That(after.Phone, Is.EqualTo("777999111"));
            Assert.That(after.FirstName, Is.EqualTo(before.FirstName));
            Assert.That(after.LastName, Is.EqualTo(before.LastName));
            Assert.That(after.Relationship, Is.EqualTo(before.Relationship));
            Assert.That(after.Email, Is.EqualTo(_parent.Email), "the e-mail of the primary guardian is the one of the account");
            Assert.That(after.Address, Is.EqualTo(before.Address), "the postal address is not the tool's to change");
        });
    }

    [Test]
    public async Task TheSecondGuardian_IsAddedByTheCall_AndRemovedOnlyByRemoveSecondary()
    {
        var applicationId = await FilledDraftWithHealthDataAsync();

        var added = await CallAsync("update_application_guardians", new
        {
            applicationId, secondFirstName = "Petr", secondLastName = "Testovací", secondRelationship = "Father", secondEmail = "otec@rodic.test", secondPhone = "777222333",
        });
        Assert.That(McpReadWorld.IsError(added), Is.False, added.Body);
        Assert.That((await GuardiansAsync(applicationId)).SecondaryGuardian?.FirstName, Is.EqualTo("Petr"));

        var untouched = await CallAsync("update_application_guardians", new { applicationId, phone = "777999111" });
        Assert.That(McpReadWorld.IsError(untouched), Is.False, untouched.Body);
        Assert.That((await GuardiansAsync(applicationId)).SecondaryGuardian?.FirstName, Is.EqualTo("Petr"), "a call that does not mention the second guardian keeps him");

        var removed = await CallAsync("update_application_guardians", new { applicationId, removeSecondary = true });
        Assert.That(McpReadWorld.IsError(removed), Is.False, removed.Body);
        var secondary = (await GuardiansAsync(applicationId)).SecondaryGuardian;
        Assert.That((secondary?.FirstName, secondary?.LastName, secondary?.Email, secondary?.Phone), Is.EqualTo(((string?)null, (string?)null, (string?)null, (string?)null)), "the second guardian is emptied");
    }

    [Test]
    public async Task TheConsents_AreNotWrittenByAnyTool_AndStayAsTheParentGaveThem()
    {
        var applicationId = await FilledDraftWithHealthDataAsync();
        var before = await _parent.Client.GetFromJsonAsync<GetConsentsResponse>($"/api/applications/{applicationId}/consents");

        await CallAsync("update_application_child", new { applicationId, firstName = "Matyáš" });
        await CallAsync("update_application_guardians", new { applicationId, phone = "777999111" });

        var after = await _parent.Client.GetFromJsonAsync<GetConsentsResponse>($"/api/applications/{applicationId}/consents");
        Assert.That(after!.DataProcessingConsent, Is.EqualTo(before!.DataProcessingConsent));
        Assert.That(after.CampTermsConsent, Is.EqualTo(before.CampTermsConsent));
    }

    [Test]
    public async Task Submitting_AnIncompleteApplication_SendsNothing_ListsWhatIsMissing_AndGivesTheLinkToFinishIt()
    {
        var draft = await CallAsync("create_application_draft", new { campId = _campId });
        Assert.That(McpReadWorld.IsError(draft), Is.False, draft.Body);
        var applicationId = Guid.Parse(McpReadWorld.StructuredOf(draft)!["applicationId"]!.GetValue<string>());

        var reply = await CallAsync("submit_application", new { applicationId });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var result = McpReadWorld.StructuredOf(reply)!;
        Assert.Multiple(() =>
        {
            Assert.That(result["submitted"]!.GetValue<bool>(), Is.False);
            Assert.That(result["missing"]!.AsArray(), Is.Not.Empty, "the answer says what the parent still has to do");
            Assert.That(result["continueUrl"]!.GetValue<string>(), Does.EndWith($"/parent/camps/{_campId}/apply?draft={applicationId}"), "the link opens the wizard on this very draft");
        });
        var stored = await _host.Factory.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => a.SubmittedAt).SingleAsync());
        Assert.That(stored, Is.Null, "nothing was sent");
    }

    [Test]
    public async Task Submitting_ACompleteApplication_SendsIt()
    {
        var applicationId = await FilledDraftWithHealthDataAsync();

        var reply = await CallAsync("submit_application", new { applicationId });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var result = McpReadWorld.StructuredOf(reply)!;
        Assert.That(result["submitted"]!.GetValue<bool>(), Is.True, reply.Body);
        var stored = await _host.Factory.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => a.SubmittedAt).SingleAsync());
        Assert.That(stored, Is.Not.Null);
    }

    [Test]
    public async Task AnAnswerToASensitiveQuestion_IsNotWrittenByTheTool_AndTheOrdinaryOneIs()
    {
        var plainId = await CreateFieldAsync("Oblíbená barva", sensitive: false);
        var healthId = await CreateFieldAsync("Zdravotní omezení", sensitive: true);
        var applicationId = await FilledDraftWithHealthDataAsync();

        var plain = await CallAsync("update_application_custom_fields", new { applicationId, values = new[] { new { customFieldId = plainId, value = "modrá" } } });
        var health = await CallAsync("update_application_custom_fields", new { applicationId, values = new[] { new { customFieldId = healthId, value = "lék na astma" } } });

        Assert.That(McpReadWorld.IsError(plain), Is.False, plain.Body);
        Assert.That(McpReadWorld.IsError(health), Is.True, "the answers to a sensitive question are the parent's to give in the application: " + health.Body);
        var stored = (await _parent.Client.GetFromJsonAsync<GetApplicationCustomFieldValuesResponse>($"/api/applications/{applicationId}/custom-fields"))!.Values;
        Assert.That(stored.Single(v => v.CustomFieldId == plainId).StringValue, Is.EqualTo("modrá"));
        Assert.That(stored.Single(v => v.CustomFieldId == healthId).StringValue, Is.Null.Or.Empty, "nothing of the refused call was written");
    }

    private async Task<Guid> CreateFieldAsync(string label, bool sensitive)
    {
        var created = await _organizer.Client.PostAsJsonAsync($"/api/camps/{_campId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = $"{label} {Guid.NewGuid():N}"[..Math.Min(40, label.Length + 7)], IsSensitive = sensitive });
        await CampFlow.EnsureAsync(created, System.Net.HttpStatusCode.Created, $"custom field {label}");
        return (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }
}
