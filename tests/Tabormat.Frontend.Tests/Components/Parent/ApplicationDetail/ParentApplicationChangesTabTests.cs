using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>
/// The tab "Změny" of a parent's application (D-143, D-144): while the deadline of the event has not passed he changes the contacts of the
/// guardians and the answers the organizer marked "měnit po odeslání"; after it the tab says why he cannot; the name, the date of birth,
/// the birth number and the insurance company are not in the form at all. Below it the history of the changes.
/// </summary>
[TestFixture]
public class ParentApplicationChangesTabTests
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly Guid MarkedFieldId = Guid.NewGuid();
    private static readonly Guid UnmarkedFieldId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private int _saved;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _saved = 0;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<TimeProvider>(TestClock.InPrague());
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ParentApplicationChangesTab> Render(params (string Key, ApplicationFieldMode Mode)[] fields)
    {
        var cut = _ctx.Render<ParentApplicationChangesTab>(p => p
            .Add(x => x.ApplicationId, ApplicationId)
            .Add(x => x.CampId, CampId)
            .Add(x => x.Fields, ApplicationFieldModes.FromResponse(ApplicationWizardTestData.Modes(fields)))
            .Add(x => x.OnSaved, EventCallback.Factory.Create(this, () => _saved++)));
        cut.WaitForState(() => cut.FindAll("[data-changes-open], [data-changes-nothing], [data-changes-closed]").Count == 1, TimeSpan.FromSeconds(5));
        return cut;
    }

    private static IElement Field(IRenderedComponent<ParentApplicationChangesTab> cut, string scope, string label)
    {
        var labelElement = cut.Find(scope).QuerySelectorAll("label").First(l => l.TextContent.Replace("*", string.Empty).Trim() == label);
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    [Test]
    public void BeforeTheDeadline_TheContactsAreEditable_AndTheDeadlineIsSaid()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-changes-open]").TextContent, Does.Contain("12. 7. 2026").And.Contain("včetně"));
            Assert.That(Field(cut, "[data-primary-guardian]", "Telefon").GetAttribute("value"), Is.EqualTo("111222333"));
            Assert.That(cut.FindAll("[data-changes-closed]"), Is.Empty);
            Assert.That(cut.Find("[data-save-changes]").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public void TheCoreOfTheChild_IsNotInTheForm_AndTheTabSaysItGoesThroughTheOrganizer()
    {
        var cut = Render();

        var form = cut.Find("[data-tab-content='changes']").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(form, Does.Contain("přes pořadatele"));
            Assert.That(cut.FindAll("[data-tab-content='changes'] label").Select(l => l.TextContent.Trim()),
                Has.None.Contains("Rodné číslo").And.None.Contains("Pojišťovna").And.None.Contains("Datum narození"));
        });
    }

    [Test]
    public void OnlyTheMarkedQuestions_AreInTheForm()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll($"[data-custom-field-id='{MarkedFieldId}']"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll($"[data-custom-field-id='{UnmarkedFieldId}']"), Is.Empty);
            Assert.That(_apiClient.RequestedFieldDefinitions, Is.EqualTo(1));
        });
    }

    [Test]
    public void SavingAChangedPhone_SendsTheGuardiansWithTheNameAndTheEmailUnchanged_AndNoAnswers()
    {
        var cut = Render();

        Field(cut, "[data-primary-guardian]", "Telefon").Input("777888999");
        cut.Find("[data-save-changes]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.GuardianRequests, Has.Count.EqualTo(1)));
        var request = _apiClient.GuardianRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.PrimaryGuardian!.Phone, Is.EqualTo("777888999"));
            Assert.That(request.PrimaryGuardian!.FirstName, Is.EqualTo("Jana"));
            Assert.That(request.PrimaryGuardian!.LastName, Is.EqualTo("Nováková"));
            Assert.That(request.PrimaryGuardian!.Email, Is.EqualTo("jana@example.test"));
            Assert.That(_apiClient.ValueRequests, Is.Empty, "no answer changed, so no answer is sent");
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Změny jsou uložené. Pořadatel se o nich dozví." }));
            Assert.That(_saved, Is.EqualTo(1), "the page is told, so it reloads what depends on the change");
        });
    }

    // The request replaces the second guardian whole: without the address the save would wipe it.
    [Test]
    public void Saving_KeepsTheAddressOfTheSecondGuardian()
    {
        _apiClient.SecondaryGuardian = new SecondaryGuardianResponse { FirstName = "Petr", LastName = "Novák", Address = "Lipová 2, Tábor" };
        var cut = Render();

        Field(cut, "[data-primary-guardian]", "Telefon").Input("777888999");
        cut.Find("[data-save-changes]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.GuardianRequests, Has.Count.EqualTo(1)));
        Assert.That(_apiClient.GuardianRequests.Single().SecondaryGuardian!.Address, Is.EqualTo("Lipová 2, Tábor"));
    }

    [Test]
    public void SavingAChangedAnswer_SendsOnlyTheChangedOne()
    {
        var cut = Render();

        Field(cut, $"[data-custom-field-id='{MarkedFieldId}']", "Alergie").Input("ořechy");
        cut.Find("[data-save-changes]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.ValueRequests, Has.Count.EqualTo(1)));
        var item = _apiClient.ValueRequests.Single().Values.Single();
        Assert.Multiple(() =>
        {
            Assert.That(item.CustomFieldId, Is.EqualTo(MarkedFieldId));
            Assert.That(item.Value, Is.EqualTo("ořechy"));
        });
    }

    [Test]
    public void AnEmptyPhone_IsRefusedBeforeAnythingIsSent()
    {
        var cut = Render();

        Field(cut, "[data-primary-guardian]", "Telefon").Input(string.Empty);
        cut.Find("[data-save-changes]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Telefon je povinný."));
            Assert.That(_apiClient.GuardianRequests, Is.Empty);
        });
    }

    [Test]
    public void ARefusedSave_IsShownInTheTab_AndTheOrganizerIsNotToldAnythingWasSaved()
    {
        _apiClient.GuardianException = ApiErrorResponses.ServiceError(400, "Uzávěrka změn pro rodiče už uplynula. Změnu napište pořadateli.");
        var cut = Render();

        Field(cut, "[data-primary-guardian]", "Telefon").Input("777888999");
        cut.Find("[data-save-changes]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-changes-error]").TextContent, Does.Contain("Uzávěrka změn pro rodiče už uplynula.")));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.SuccessMessages, Is.Empty);
            Assert.That(_saved, Is.EqualTo(0));
        });
    }

    [Test]
    public void AfterTheDeadline_TheTabSaysWhy_AndOffersNoForm()
    {
        _apiClient.State = new ApplicationEditStateResponse
        {
            ApplicationId = ApplicationId,
            Mode = ApplicationEditMode.Closed,
            Deadline = new DateTime(2026, 7, 12),
            ClosedReason = "Uzávěrka změn pro rodiče už uplynula. Změnu napište pořadateli."
        };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-changes-closed]").TextContent, Does.Contain("Uzávěrka změn pro rodiče už uplynula."));
            Assert.That(cut.FindAll("[data-save-changes]"), Is.Empty);
            Assert.That(cut.FindAll("[data-primary-guardian]"), Is.Empty);
            Assert.That(_apiClient.GuardianLoads, Is.EqualTo(0), "a closed application loads no form");
        });
    }

    [Test]
    public void TheHistory_ListsTheChanges_AndShowsNoValueOfASensitiveField()
    {
        const string leaked = "hodnota-citliveho-pole";
        _apiClient.History =
        [
            new ApplicationChangeLogItemResponse { Id = Guid.NewGuid(), ChangedAt = new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc), Actor = ChangeActor.Parent, FieldLabel = "Telefon", OldValue = "111222333", NewValue = "777888999" },
            new ApplicationChangeLogItemResponse { Id = Guid.NewGuid(), ChangedAt = new DateTime(2026, 7, 2, 10, 0, 0, DateTimeKind.Utc), Actor = ChangeActor.Correction, FieldLabel = "Rodné číslo", OldValue = leaked, NewValue = leaked, ValuesHidden = true }
        ];

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-change-history-item]"), Has.Count.EqualTo(2));
            Assert.That(cut.Find("[data-change-hidden]").TextContent, Is.EqualTo("změněno"));
            Assert.That(cut.Markup, Does.Not.Contain(leaked));
            Assert.That(cut.FindAll("[data-changes-no-history]"), Is.Empty);
        });
    }

    [Test]
    public void WithoutAnyChange_TheHistorySaysSo()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-changes-no-history]").TextContent, Does.Contain("zatím nic nezměnilo"));
    }

    [Test]
    public void AFailedLoad_ShowsTheError_AndNoForm()
    {
        _apiClient.StateException = ApiErrorResponses.ServiceError(500, "Server selhal.");

        var cut = _ctx.Render<ParentApplicationChangesTab>(p => p.Add(x => x.ApplicationId, ApplicationId).Add(x => x.CampId, CampId));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Server selhal.")));
        Assert.That(cut.FindAll("[data-save-changes]"), Is.Empty);
    }

    private static List<string> Labels(IRenderedComponent<ParentApplicationChangesTab> cut) =>
        cut.FindAll("[data-changes-guardians] label").Select(l => l.TextContent.Trim()).ToList();

    // An event without a first guardian: the tab used to end the save silently, so a changed answer was never sent.
    [Test]
    public void WithoutTheFirstGuardian_TheChangesAreStillSaved_AndHeIsNotMadeUp()
    {
        _apiClient.HasPrimaryGuardian = false;
        var cut = Render((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Optional));

        Assert.That(cut.FindAll("[data-primary-guardian]"), Is.Empty);
        Assert.That(cut.Find("[data-no-primary-guardian]").TextContent, Does.Contain("napište pořadateli"));
        Field(cut, $"[data-custom-field-id='{MarkedFieldId}']", "Alergie").Input("ořechy");
        cut.Find("[data-save-changes]").Click();

        cut.WaitForAssertion(() => Assert.That(_saved, Is.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.GuardianRequests.Single().PrimaryGuardian, Is.Null);
            Assert.That(_apiClient.ValueRequests.Single().Values.Single().Value, Is.EqualTo("ořechy"));
        });
    }

    [Test]
    public void AnEventWithoutGuardians_HasNoCardOfThem_AndSendsOnlyTheAnswers()
    {
        _apiClient.HasPrimaryGuardian = false;
        var cut = Render((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden));

        Assert.That(cut.FindAll("[data-changes-guardians]"), Is.Empty);
        Assert.That(cut.Find("[data-changes-open]").TextContent, Does.Contain("Vybrané odpovědi můžete měnit").And.Not.Contain("zástupců"));
        Field(cut, $"[data-custom-field-id='{MarkedFieldId}']", "Alergie").Input("ořechy");
        cut.Find("[data-save-changes]").Click();

        cut.WaitForAssertion(() => Assert.That(_saved, Is.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.GuardianRequests, Is.Empty);
            Assert.That(_apiClient.ValueRequests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void NothingToChange_SaysSo_WithoutAnEmptyFormAndAButton()
    {
        _apiClient.HasPrimaryGuardian = false;
        _apiClient.State.EditableCustomFieldIds = [];
        var cut = Render((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-changes-nothing]").TextContent, Does.Contain("sami nezměníte"));
            Assert.That(cut.FindAll("[data-changes-guardians], [data-changes-fields], [data-save-changes]"), Is.Empty);
        });
    }

    [Test]
    public void FieldsTheEventHides_AreNotInTheForm_AndTheSentenceLeavesThemOut()
    {
        var cut = Render(
            (ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.ChildInsurance, ApplicationFieldMode.Hidden));

        Assert.Multiple(() =>
        {
            Assert.That(Labels(cut), Is.EqualTo(new[] { "Adresa" }));
            Assert.That(cut.FindAll("[data-secondary-guardian]"), Is.Empty);
            Assert.That(cut.Find("[data-changes-guardians] p").TextContent, Is.EqualTo("Jméno, příjmení a datum narození dítěte po odeslání měníte přes pořadatele."));
        });
    }

    // The rule of the server (GuardianService): only a required value that was there must stay.
    [Test]
    public void AnOptionalPhone_MayBeEmptied_AndCarriesNoAsterisk()
    {
        var cut = Render((ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Optional));

        Assert.That(Labels(cut), Does.Contain("Telefon").And.None.EqualTo("Telefon*"));
        Field(cut, "[data-primary-guardian]", "Telefon").Input(string.Empty);
        cut.Find("[data-save-changes]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.GuardianRequests, Has.Count.EqualTo(1)));
        Assert.That(_apiClient.GuardianRequests.Single().PrimaryGuardian!.Phone, Is.Empty);
    }

    [Test]
    public void ARequiredSecondGuardianOnFile_CannotBeTakenOut_AndHisAddressIsInTheForm()
    {
        _apiClient.SecondaryGuardian = new SecondaryGuardianResponse { FirstName = "Petr", LastName = "Novák", Address = "Lipová 2, Tábor" };
        var cut = Render((ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Required), (ApplicationFieldCatalog.SecondaryGuardianEmail, ApplicationFieldMode.Optional));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-secondary-guardian] input[type='checkbox']"), Is.Empty);
            Assert.That(Field(cut, "[data-secondary-guardian]", "Adresa").GetAttribute("value"), Is.EqualTo("Lipová 2, Tábor"));
            Assert.That(cut.FindAll("[data-secondary-guardian] label").Select(l => l.TextContent.Trim()), Does.Contain("E-mail").And.Contain("Telefon*"));
        });
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public ApplicationEditStateResponse State { get; set; } = new()
        {
            ApplicationId = ApplicationId,
            Mode = ApplicationEditMode.AfterSubmit,
            Deadline = new DateTime(2026, 7, 12),
            EditableCustomFieldIds = [MarkedFieldId],
            ChildIsMinor = true
        };

        // The tab embeds the card of the requests for a correction (ParentChangeRequestCardTests); here none was filed.
        public override Task<ICollection<ChangeRequestResponse>> GetApplicationChangeRequestsAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<ChangeRequestResponse>>([]);

        // The tab also embeds the card of the transport and the handover (ApplicationLogisticsCardTests); here the event offers none.
        public override Task<ApplicationLogisticsResponse> GetApplicationLogisticsAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationLogisticsResponse { ApplicationId = ApplicationId, CanEdit = true });

        public override Task<ICollection<TransportOptionResponse>> GetTransportOptionsAsync(Guid campId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<TransportOptionResponse>>([]);

        public Exception? StateException { get; set; }
        public Exception? GuardianException { get; set; }
        public List<ApplicationChangeLogItemResponse> History { get; set; } = [];
        public List<UpsertGuardiansRequest> GuardianRequests { get; } = new();
        public bool HasPrimaryGuardian { get; set; } = true;
        public SecondaryGuardianResponse? SecondaryGuardian { get; set; }
        public List<UpdateCustomFieldValuesRequest> ValueRequests { get; } = new();
        public int GuardianLoads { get; private set; }
        public int RequestedFieldDefinitions { get; private set; }

        public override Task<ApplicationEditStateResponse> GetApplicationEditStateAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            StateException is null ? Task.FromResult(State) : Task.FromException<ApplicationEditStateResponse>(StateException);

        public override Task<ICollection<ApplicationChangeLogItemResponse>> GetApplicationChangeLogAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<ApplicationChangeLogItemResponse>>(History);

        public override Task<GetGuardiansResponse> GetGuardiansAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            GuardianLoads++;
            return Task.FromResult(new GetGuardiansResponse
            {
                PrimaryGuardian = !HasPrimaryGuardian
                    ? null
                    : new PrimaryGuardianResponse
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = applicationId,
                        FirstName = "Jana",
                        LastName = "Nováková",
                        Relationship = Relationship.Mother,
                        Email = "jana@example.test",
                        Phone = "111222333",
                        Address = "Dlouhá 1, Praha"
                    },
                SecondaryGuardian = SecondaryGuardian,
            });
        }

        public override Task<UpsertGuardiansResponse> UpsertGuardiansAsync(Guid applicationId, UpsertGuardiansRequest body, CancellationToken cancellationToken = default)
        {
            if (GuardianException is not null)
            {
                return Task.FromException<UpsertGuardiansResponse>(GuardianException);
            }

            GuardianRequests.Add(body);
            return Task.FromResult(new UpsertGuardiansResponse());
        }

        public override Task<ICollection<CustomFieldResponse>> GetCustomFieldsAsync(Guid campId, CancellationToken cancellationToken = default)
        {
            RequestedFieldDefinitions++;
            ICollection<CustomFieldResponse> fields =
            [
                new CustomFieldResponse { Id = MarkedFieldId, CampId = campId, FieldType = CustomFieldType.ShortText, Label = "Alergie", EditableAfterSubmit = true, SortOrder = 1 },
                new CustomFieldResponse { Id = UnmarkedFieldId, CampId = campId, FieldType = CustomFieldType.ShortText, Label = "Přezdívka", SortOrder = 2 }
            ];
            return Task.FromResult(fields);
        }

        public override Task<GetApplicationCustomFieldValuesResponse> GetCustomFieldValuesAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GetApplicationCustomFieldValuesResponse
            {
                ApplicationId = applicationId,
                Values = [new ApplicationCustomFieldValueItem { CustomFieldId = MarkedFieldId, FieldType = CustomFieldType.ShortText, StringValue = "pyl" }]
            });

        public override Task<UpdateCustomFieldValuesResponse> UpdateCustomFieldValuesAsync(Guid applicationId, UpdateCustomFieldValuesRequest body, CancellationToken cancellationToken = default)
        {
            ValueRequests.Add(body);
            return Task.FromResult(new UpdateCustomFieldValuesResponse { ApplicationId = applicationId });
        }
    }
}
