using System.Reflection;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The tools of the transport, the handover and the requests for a correction (D-147): what an update lays over what is on file, what a request for a correction is shown as, and the arguments the tools do not
/// have (the consent to independent departure, the birth number and the insurer are never set by a tool, D-146, D-147).
/// </summary>
[TestFixture]
public class LogisticsToolsTests
{
    private static readonly Guid Bus = Guid.NewGuid();

    private static ApplicationLogisticsResponse OnFile() => new()
    {
        ApplicationId = Guid.NewGuid(),
        OutboundOptionId = Bus,
        ReturnOwnTransport = true,
        Note = "Vyzvedne babička",
        AuthorizedPersons = [new AuthorizedPersonDto { Name = "Jana Nováková", Relationship = "babička", Phone = "777123456" }],
        SelfDepartureConsent = true,
        // The version of the organizer's text the parent agreed to; the organizer has reworded it since (version 3 now).
        SelfDepartureConsentVersion = 2,
        SelfDepartureCurrentVersion = 3,
    };

    [Test]
    public void AnUpdateOfTheTransport_KeepsTheNoteThePersonsAndTheConsentWithItsVersion()
    {
        var (request, error) = LogisticsTools.BuildUpdate(OnFile(), isOrganizer: false, outboundOptionId: null, outboundOwnTransport: true, returnOptionId: null, returnOwnTransport: null, note: null, authorizedPersons: null);

        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(request!.OutboundOptionId, Is.Null, "the choice the call names replaces the old one");
            Assert.That(request.OutboundOwnTransport, Is.True);
            Assert.That(request.ReturnOwnTransport, Is.True, "the direction the call does not mention stays");
            Assert.That(request.Note, Is.EqualTo("Vyzvedne babička"));
            Assert.That(request.AuthorizedPersons.Select(p => p.Name), Is.EqualTo(new[] { "Jana Nováková" }));
            Assert.That(request.SelfDepartureConsent, Is.True, "a consent already given is neither withdrawn nor moved to a newer text");
            Assert.That(request.SelfDepartureConsentVersion, Is.EqualTo(2));
        });
    }

    [Test]
    public void AnUpdateOfTheNote_KeepsTheTransportAndTheConsent_AndAnEmptyTextClearsTheNote()
    {
        var current = OnFile();
        current.SelfDepartureConsentVersion = 1;

        var (request, _) = LogisticsTools.BuildUpdate(current, isOrganizer: false, null, null, null, null, note: string.Empty, authorizedPersons: null);

        Assert.Multiple(() =>
        {
            Assert.That(request!.OutboundOptionId, Is.EqualTo(Bus));
            Assert.That(request.ReturnOwnTransport, Is.True);
            Assert.That(request.Note, Is.Empty, "an empty text is a text: it clears the note");
            Assert.That(request.SelfDepartureConsentVersion, Is.EqualTo(1), "the version the parent read, not the present one");
        });
    }

    [Test]
    public void AnEmptyListOfPersons_ClearsThem_AndAListReplacesThem()
    {
        var (cleared, _) = LogisticsTools.BuildUpdate(OnFile(), false, null, null, null, null, null, authorizedPersons: []);
        var (replaced, _) = LogisticsTools.BuildUpdate(OnFile(), false, null, null, null, null, null, [new AuthorizedPersonInput("Karel Novák", "strýc", "777000111")]);

        Assert.Multiple(() =>
        {
            Assert.That(cleared!.AuthorizedPersons, Is.Empty);
            Assert.That(replaced!.AuthorizedPersons.Select(p => p.Name), Is.EqualTo(new[] { "Karel Novák" }));
        });
    }

    [Test]
    public void TheOrganizersRequest_CarriesTheChoiceOnly_SoTheServiceHasNothingElseToRefuse()
    {
        var (request, _) = LogisticsTools.BuildUpdate(OnFile(), isOrganizer: true, outboundOptionId: null, outboundOwnTransport: null, returnOptionId: Bus, returnOwnTransport: null, note: null, authorizedPersons: null);

        Assert.Multiple(() =>
        {
            Assert.That(request!.ReturnOptionId, Is.EqualTo(Bus));
            Assert.That(request.ReturnOwnTransport, Is.False);
            Assert.That(request.OutboundOptionId, Is.EqualTo(Bus), "what the call does not mention stays");
            Assert.That(request.Note, Is.Null);
            Assert.That(request.AuthorizedPersons, Is.Empty);
            Assert.That(request.SelfDepartureConsent, Is.False);
            Assert.That(request.SelfDepartureConsentVersion, Is.Zero);
        });
    }

    [Test]
    public void ForOneDirection_AnOptionAndTheOwnTransportTogether_AreRefused()
    {
        var (request, error) = LogisticsTools.BuildUpdate(OnFile(), false, Bus, outboundOwnTransport: true, null, null, null, null);

        Assert.That(request, Is.Null);
        Assert.That(error, Does.Contain("buď možnost dopravy, nebo vlastní dopravu"));
    }

    [Test]
    public void TheView_SaysOnlyThatTheNoteAndTheReasonExist_WithoutTheAccessToEveryValue()
    {
        var properties = typeof(ApplicationLogisticsView).GetProperties().Select(p => p.Name).Concat(typeof(EarlyPickupView).GetProperties().Select(p => p.Name)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(typeof(ApplicationLogisticsView).GetProperty("UntrustedNote")!.IsDefined(typeof(McpSensitiveAttribute)), Is.True);
            Assert.That(typeof(EarlyPickupView).GetProperty("UntrustedReason")!.IsDefined(typeof(McpSensitiveAttribute)), Is.True);
            Assert.That(properties, Does.Contain("HasNote").And.Contain("HasReason"));
            Assert.That(properties, Does.Not.Contain("SelfDepartureConsentVersion"), "the version of a text is not the business of an assistant");
        });
    }

    [Test]
    public void TheToolOfTheParentsWords_IsForParentsOnly_AndTheToolOfTheChoiceTakesNoWords()
    {
        string[] words = ["note", "authorizedPersons"];
        var logistics = ParametersOf<LogisticsTools>(nameof(LogisticsTools.UpdateApplicationLogistics));
        var handover = ParametersOf<LogisticsTools>(nameof(LogisticsTools.UpdateApplicationHandover));

        Assert.Multiple(() =>
        {
            Assert.That(logistics.Intersect(words), Is.Empty, "an organizer may call it, and he writes no word of the parent");
            Assert.That(handover, Is.SupersetOf(words));
            Assert.That(handover.Intersect(["outboundOptionId", "returnOptionId", "outboundOwnTransport", "returnOwnTransport"]), Is.Empty);
        });
    }

    [Test]
    public void NoToolSetsTheConsentTheBirthNumberOrTheInsurer()
    {
        var parameters = new[] { typeof(LogisticsTools), typeof(ChangeRequestTools), typeof(TransportTools) }
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Where(m => m.GetCustomAttribute<ModelContextProtocol.Server.McpServerToolAttribute>() is not null && !m.GetCustomAttribute<ModelContextProtocol.Server.McpServerToolAttribute>()!.ReadOnly)
            .SelectMany(m => m.GetParameters().Select(p => $"{m.Name}.{p.Name}"))
            .ToList();

        Assert.That(parameters.Where(p => p.Contains("onsent", StringComparison.Ordinal) || p.Contains("birthNumber", StringComparison.OrdinalIgnoreCase) || p.Contains("nsur", StringComparison.OrdinalIgnoreCase)),
            Is.Empty, "the consent is a legal act of the parent and the birth number and the insurer are masked: no tool takes them (D-147)");
    }

    private static IReadOnlyList<string> ParametersOf<T>(string method) =>
        [.. typeof(T).GetMethod(method)!.GetParameters().Select(p => p.Name!)];

    // ---- the requests for a correction ----

    private static ChangeRequestResponse Request(params ChangeRequestFieldResponse[] fields) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = Guid.NewGuid(), CampId = Guid.NewGuid(), CampName = "Tábor", ChildName = "Zdenka Markerová", Status = ChangeRequestStatus.Pending, Fields = [.. fields],
    };

    [Test]
    public void TheBirthNumberAndTheInsurer_AreMaskedWhateverTheServiceSays()
    {
        var view = ChangeRequestTools.Map(SensitiveRequest());

        var fields = view.Fields.ToDictionary(f => f.Key);
        Assert.Multiple(() =>
        {
            Assert.That(view.HasMaskedFields, Is.True);
            Assert.That(fields["firstName"].Masked, Is.False);
            Assert.That(fields["firstName"].UntrustedRequestedValue, Is.EqualTo("Zdenička"));
            foreach (var key in new[] { "birthNumber", "healthInsurance" })
            {
                Assert.That(fields[key].Masked, Is.True, key);
                Assert.That(fields[key].UntrustedCurrentValue, Is.Null, key);
                Assert.That(fields[key].UntrustedRequestedValue, Is.Null, key);
            }
        });
    }

    private static ChangeRequestResponse SensitiveRequest() => Request(
        new ChangeRequestFieldResponse { Key = "firstName", Label = "Jméno", CurrentValue = "Zdenka", RequestedValue = "Zdenička" },
        new ChangeRequestFieldResponse { Key = "birthNumber", Label = "Rodné číslo", CurrentValue = "GENEROVANE-RC-123", RequestedValue = "GENEROVANE-RC-123X", ValuesHidden = false },
        new ChangeRequestFieldResponse { Key = "healthInsurance", Label = "Pojišťovna", CurrentValue = "Pojišťovna A", RequestedValue = "Pojišťovna B", ValuesHidden = false });

    [Test]
    public void WithTheAccessToEveryValue_TheBirthNumberAndTheInsurerAreThere_ButNotAValueTheServiceHides()
    {
        using var access = McpDataAccess.Open(true);
        var view = ChangeRequestTools.Map(SensitiveRequest());
        var decided = ChangeRequestTools.Map(Request(new ChangeRequestFieldResponse { Key = "birthNumber", Label = "Rodné číslo", CurrentValue = "a", RequestedValue = "b", ValuesHidden = true }));

        var fields = view.Fields.ToDictionary(f => f.Key);
        Assert.Multiple(() =>
        {
            Assert.That(view.HasMaskedFields, Is.False, "nothing is masked, so the assistant of the organizer may approve it");
            Assert.That(fields["birthNumber"].UntrustedRequestedValue, Is.EqualTo("GENEROVANE-RC-123X"));
            Assert.That(fields["healthInsurance"].UntrustedCurrentValue, Is.EqualTo("Pojišťovna A"));
            Assert.That(decided.HasMaskedFields, Is.True, "what the service keeps back is kept back in both states");
            Assert.That(decided.Fields.Single().UntrustedRequestedValue, Is.Null);
        });
    }

    [Test]
    public void AFieldTheServiceHides_IsMaskedToo_AndARequestOfOrdinaryFieldsIsNot()
    {
        var hidden = ChangeRequestTools.Map(Request(new ChangeRequestFieldResponse { Key = "somethingNew", Label = "Nové pole", CurrentValue = "a", RequestedValue = "b", ValuesHidden = true }));
        var ordinary = ChangeRequestTools.Map(Request(new ChangeRequestFieldResponse { Key = "lastName", Label = "Příjmení", CurrentValue = "a", RequestedValue = "b" }));

        Assert.Multiple(() =>
        {
            Assert.That(hidden.HasMaskedFields, Is.True);
            Assert.That(hidden.Fields.Single().UntrustedRequestedValue, Is.Null);
            Assert.That(ordinary.HasMaskedFields, Is.False);
        });
    }

    [Test]
    public void TheCorrectionTool_HasNoArgumentForTheBirthNumberOrTheInsurer()
    {
        Assert.That(ParametersOf<ChangeRequestTools>(nameof(ChangeRequestTools.RequestApplicationCorrection)),
            Is.EquivalentTo(new[] { "user", "applicationId", "firstName", "lastName", "dateOfBirth", "note", "cancellationToken" }));
    }
}
