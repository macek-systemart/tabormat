using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// Every built-in field in every mode on every path of the server: what a save stores, ignores and refuses, and what the submission and the checklist of the assistant refuse over the saved
/// application. The services run with the real validators over repositories that remember one application.
/// </summary>
[TestFixture]
public class ApplicationFieldEnforcementTests
{
    private static readonly DateTime Now = new(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime Born = new(2016, 5, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime OlderBorn = new(2015, 1, 2, 0, 0, 0, DateTimeKind.Utc);
    private const string ParentEmail = "jana@example.com";

    /// <summary>1605101003 is divisible by 11 and gives 10. 5. 2016.</summary>
    private const string BirthNumberOfBorn = "1605101003";
    private const string OlderText = "z dřívějška";

    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _parentId = Guid.NewGuid();

    private FakeTimeProvider _clock = null!;
    private Camp _camp = null!;
    private CampApplication _application = null!;
    private ChildInfo? _child;
    private PrimaryGuardian? _primary;
    private SecondaryGuardian? _secondary;
    private ApplicationConsents? _consents;

    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private Mock<IPrimaryGuardianRepository> _primaries = null!;
    private Mock<ISecondaryGuardianRepository> _secondaries = null!;
    private Mock<IApplicationConsentsRepository> _consentRows = null!;
    private Mock<ICustomFieldRepository> _customFields = null!;
    private Mock<ICampRequiredDocumentRepository> _requiredDocuments = null!;
    private Mock<IOrganizerPrivacyPolicyRepository> _policies = null!;
    private Mock<IOrganizerConsentTextsRepository> _texts = null!;

    [SetUp]
    public void SetUp()
    {
        _clock = new FakeTimeProvider(new DateTimeOffset(Now));
        _camp = TestEntities.Camp(Guid.NewGuid(), startDate: Now.AddMonths(3));
        _camp.RequireBirthNumber = false;
        _application = TestEntities.Application(_applicationId, _camp, _parentId);
        _application.Status = ApplicationStatus.New;
        _application.SubmittedAt = null;
        (_child, _primary, _secondary, _consents) = (null, null, null, null);

        _applications = new Mock<IApplicationRepository>();
        _applications.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _applications.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _children = new Mock<IChildInfoRepository>();
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _child);
        _children.Setup(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>())).ReturnsAsync((ChildInfo c, CancellationToken _) => _child = c);
        _primaries = new Mock<IPrimaryGuardianRepository>();
        _primaries.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _primary);
        _primaries.Setup(r => r.AddAsync(It.IsAny<PrimaryGuardian>(), It.IsAny<CancellationToken>())).ReturnsAsync((PrimaryGuardian g, CancellationToken _) => _primary = g);
        _secondaries = new Mock<ISecondaryGuardianRepository>();
        _secondaries.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _secondary);
        _secondaries.Setup(r => r.AddAsync(It.IsAny<SecondaryGuardian>(), It.IsAny<CancellationToken>())).ReturnsAsync((SecondaryGuardian g, CancellationToken _) => _secondary = g);
        _consentRows = new Mock<IApplicationConsentsRepository>();
        _consentRows.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _consents);
        _consentRows.Setup(r => r.AddAsync(It.IsAny<ApplicationConsents>(), It.IsAny<CancellationToken>())).ReturnsAsync((ApplicationConsents c, CancellationToken _) => _consents = c);
        _customFields = new Mock<ICustomFieldRepository>();
        _customFields.Setup(r => r.GetByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _requiredDocuments = new Mock<ICampRequiredDocumentRepository>();
        _requiredDocuments.Setup(r => r.GetByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _policies = new Mock<IOrganizerPrivacyPolicyRepository>();
        _texts = new Mock<IOrganizerConsentTextsRepository>();
    }

    // ===== The fields =====

    /// <summary>One field: how it is written into the requests, how the saved application holds it and how a value from before is put there.</summary>
    private sealed record Field(string Key, Action<Requests, bool> Write, Func<ApplicationFieldEnforcementTests, object?> Saved, Action<ApplicationFieldEnforcementTests> KeepOlder)
    {
        public override string ToString() => Key;
    }

    private sealed class Requests
    {
        public UpsertChildInfoRequest Child { get; } = new() { FirstName = "Tomáš", LastName = "Novák", Nationality = "SK" };

        public UpsertGuardiansRequest Guardians { get; } = new()
        {
            PrimaryGuardian = new PrimaryGuardianRequest { FirstName = "Jana", LastName = "Nováková", Email = ParentEmail },
            SecondaryGuardian = new SecondaryGuardianRequest { FirstName = "Petr", LastName = "Novák", Relationship = Relationship.Father },
        };

        public UpsertConsentsRequest Consents { get; } = new();
    }

    private static readonly Field[] Fields =
    [
        new(ApplicationFieldCatalog.ChildDateOfBirth, (r, on) => r.Child.DateOfBirth = on ? Born : null, t => t._child!.DateOfBirth, t => t._child!.DateOfBirth = OlderBorn),
        new(ApplicationFieldCatalog.ChildGender, (r, on) => r.Child.Gender = on ? Gender.Female : null, t => t._child!.Gender, t => t._child!.Gender = Gender.Other),
        new(ApplicationFieldCatalog.ChildInsurance, (r, on) => r.Child.HealthInsuranceCompanyOther = on ? "Union" : null, t => t._child!.HealthInsuranceCompanyOther, t => t._child!.HealthInsuranceCompanyOther = OlderText),
        new(ApplicationFieldCatalog.ChildHealthRestrictions, (r, on) => r.Child.HealthRestrictions = on ? "astma" : null, t => t._child!.HealthRestrictions, t => t._child!.HealthRestrictions = OlderText),
        // With the phone: a guardian without anything is no guardian, and then no name is missing.
        new(ApplicationFieldCatalog.PrimaryGuardianName, (r, on) => (r.Guardians.PrimaryGuardian!.FirstName, r.Guardians.PrimaryGuardian.LastName, r.Guardians.PrimaryGuardian.Phone) = on ? ("Jana", "Nováková", "777111222") : ("", "", "777111222"),
            t => ApplicationContact.NameOf(t._primary), t => (t._primary!.FirstName, t._primary.LastName) = ("Stará", "Jména")),
        new(ApplicationFieldCatalog.PrimaryGuardianRelationship, (r, on) => r.Guardians.PrimaryGuardian!.Relationship = on ? Relationship.Mother : null, t => t._primary?.Relationship, t => t._primary!.Relationship = Relationship.Other),
        new(ApplicationFieldCatalog.PrimaryGuardianPhone, (r, on) => r.Guardians.PrimaryGuardian!.Phone = on ? "777111222" : "", t => FieldChange(t._primary?.Phone), t => t._primary!.Phone = "777000000"),
        new(ApplicationFieldCatalog.PrimaryGuardianAddress, (r, on) => r.Guardians.PrimaryGuardian!.Address = on ? "Ulice 1" : null, t => t._primary?.Address, t => t._primary!.Address = OlderText),
        new(ApplicationFieldCatalog.SecondaryGuardianPhone, (r, on) => r.Guardians.SecondaryGuardian!.Phone = on ? "777333444" : null, t => t._secondary?.Phone, t => t._secondary!.Phone = "777000000"),
        new(ApplicationFieldCatalog.SecondaryGuardianEmail, (r, on) => r.Guardians.SecondaryGuardian!.Email = on ? "petr@example.com" : null, t => t._secondary?.Email, t => t._secondary!.Email = "stary@example.com"),
        new(ApplicationFieldCatalog.SecondaryGuardianAddress, (r, on) => r.Guardians.SecondaryGuardian!.Address = on ? "Ulice 2" : null, t => t._secondary?.Address, t => t._secondary!.Address = OlderText),
        new(ApplicationFieldCatalog.ParentNote, (r, on) => r.Consents.ParentNote = on ? "přijedeme později" : null, t => t._consents!.ParentNote, t => t._consents!.ParentNote = OlderText),
    ];

    private static string? FieldChange(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static IEnumerable<string> Keys => Fields.Select(f => f.Key);

    /// <summary>The fields with a rule of their own (the birth number, the nationality, the two guardians as a whole) have their own tests below.</summary>
    private static readonly string[] TestedApart =
    [
        ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldCatalog.ChildNationality, ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldCatalog.SecondaryGuardian,
    ];

    [Test]
    public void EveryFieldAnEventCanSet_IsTestedHere() =>
        Assert.That(Keys.Concat(TestedApart), Is.EquivalentTo(ApplicationFieldCatalog.All.Where(f => !f.IsLocked).Select(f => f.Key)));

    private static Field FieldOf(string key) => Fields.Single(f => f.Key == key);

    // ===== The paths =====

    /// <summary>The event asks only for what the test sets: every other field is optional, so a refusal is the one of the tested field.</summary>
    private void SetModes(params (string Key, ApplicationFieldMode Mode)[] chosen)
    {
        var modes = ApplicationFieldCatalog.All.Where(f => !f.IsLocked).ToDictionary(f => f.Key, _ => ApplicationFieldMode.Optional);
        foreach (var (key, mode) in chosen)
        {
            modes[key] = mode;
        }

        var (stored, requireBirthNumber, error) = ApplicationFieldModes.Apply(null, _camp.RequireBirthNumber, modes, _camp.RequireBirthNumber);
        Assert.That(error, Is.Null);
        (_camp.FieldSettings, _camp.RequireBirthNumber) = (stored, requireBirthNumber);
    }

    private async Task<(string? Error, int StatusCode)> SaveAsync(Requests requests, string key)
    {
        switch (ApplicationFieldCatalog.Find(key)!.Group)
        {
            case ApplicationFieldGroup.Child:
                var child = await ChildService().UpsertChildInfoAsync(_applicationId, _parentId, requests.Child);
                return (child.Error, child.StatusCode);
            case ApplicationFieldGroup.PrimaryGuardian or ApplicationFieldGroup.SecondaryGuardian:
                var guardians = await new GuardianService(_applications.Object, _primaries.Object, _secondaries.Object, new TextFieldValidator(), new ContactValidator(), new RecordingChangeLog(), _clock)
                    .UpsertGuardiansAsync(_applicationId, _parentId, ParentEmail, requests.Guardians);
                return (guardians.Error, guardians.StatusCode);
            default:
                var consents = await new ConsentsService(_applications.Object, _consentRows.Object, _policies.Object, _texts.Object, _clock, new PassThroughUnitOfWork()).UpsertConsentsAsync(_applicationId, _parentId, requests.Consents);
                return (consents.Error, consents.StatusCode);
        }
    }

    private ChildInfoService ChildService() => new(
        _applications.Object, _children.Object, Mock.Of<IHealthInsuranceCompanyRepository>(), new TextFieldValidator(), new DateOfBirthValidator(_clock), new BirthNumberValidator(), new RecordingChangeLog(), Mock.Of<IChildProfileService>(), _clock);

    private Task<string?> SubmissionRefusalAsync() => new ApplicationSubmissionValidator(
        _children.Object, _primaries.Object, _secondaries.Object, _consentRows.Object, _customFields.Object, Mock.Of<ICustomFieldValueRepository>(), _requiredDocuments.Object, Mock.Of<IApplicationDocumentRepository>())
        .ValidateAsync(_application);

    private async Task<List<string>> ChecklistGapsAsync()
    {
        var (response, error, _) = await new ApplicationSubmissionChecklist(
            _applications.Object, _children.Object, _primaries.Object, _secondaries.Object, _consentRows.Object, _policies.Object, _texts.Object, _customFields.Object,
            Mock.Of<ICustomFieldValueRepository>(), _requiredDocuments.Object, Mock.Of<IApplicationDocumentRepository>()).GetAsync(_applicationId, _parentId, isAdmin: false);
        Assert.That(error, Is.Null);
        // The consents have their own gap, which is not about the fields.
        return [.. response!.Gaps.Select(g => g.Code).Where(c => c is not "consents")];
    }

    /// <summary>An application with everything the tests do not talk about; the second guardian and the note included, so that a hidden field has a row to stay in.</summary>
    private void SavedApplication(bool withValues = false)
    {
        _child = new ChildInfo { Id = Guid.NewGuid(), ApplicationId = _applicationId, FirstName = "Tomáš", LastName = "Novák", Nationality = "SK" };
        _primary = new PrimaryGuardian { Id = Guid.NewGuid(), ApplicationId = _applicationId, FirstName = "Jana", LastName = "Nováková", Email = ParentEmail };
        _secondary = new SecondaryGuardian { Id = Guid.NewGuid(), ApplicationId = _applicationId, FirstName = "Petr", LastName = "Novák", Relationship = Relationship.Father };
        _consents = new ApplicationConsents { Id = Guid.NewGuid(), ApplicationId = _applicationId };
        if (withValues)
        {
            foreach (var field in Fields)
            {
                field.KeepOlder(this);
            }
        }
    }

    // ===== Hidden =====

    [TestCaseSource(nameof(Keys))]
    public async Task Hidden_TheValueOfTheRequest_IsIgnoredWithoutAnError(string key)
    {
        SetModes((key, ApplicationFieldMode.Hidden));
        var requests = new Requests();
        FieldOf(key).Write(requests, true);

        var (error, status) = await SaveAsync(requests, key);

        Assert.That((error, status), Is.EqualTo(((string?)null, 200)));
        Assert.That(FieldOf(key).Saved(this), Is.Null);
    }

    [TestCaseSource(nameof(Keys))]
    public async Task Hidden_AValueFromBefore_StaysWhateverTheRequestSays(string key)
    {
        SavedApplication(withValues: true);
        var before = FieldOf(key).Saved(this);
        SetModes((key, ApplicationFieldMode.Hidden));
        foreach (var sent in new[] { true, false })
        {
            var requests = new Requests();
            FieldOf(key).Write(requests, sent);

            var (error, status) = await SaveAsync(requests, key);

            Assert.That((error, status), Is.EqualTo(((string?)null, 200)));
            Assert.That(FieldOf(key).Saved(this), Is.EqualTo(before).And.Not.Null);
        }
    }

    // ===== Optional =====

    [TestCaseSource(nameof(Keys))]
    public async Task Optional_ABlankFieldIsSaved_AndAValueIsStored_AndABlankOneClearsItAgain(string key)
    {
        SetModes((key, ApplicationFieldMode.Optional));
        foreach (var sent in new[] { false, true, false })
        {
            var requests = new Requests();
            FieldOf(key).Write(requests, sent);

            var (error, status) = await SaveAsync(requests, key);

            Assert.That((error, status), Is.EqualTo(((string?)null, 200)));
            Assert.That(FieldOf(key).Saved(this) is not null, Is.EqualTo(sent));
        }
    }

    // ===== Required =====

    [TestCaseSource(nameof(Keys))]
    public async Task Required_ABlankFieldIsRefusedWithItsSentence_AndAValueIsStored(string key)
    {
        SetModes((key, ApplicationFieldMode.Required));
        var requests = new Requests();
        FieldOf(key).Write(requests, false);

        Assert.That(await SaveAsync(requests, key), Is.EqualTo(((string?)ApplicationFieldRules.MissingMessage(key), 400)));

        FieldOf(key).Write(requests, true);
        Assert.That(await SaveAsync(requests, key), Is.EqualTo(((string?)null, 200)));
        Assert.That(FieldOf(key).Saved(this), Is.Not.Null);
    }

    // ===== The submission and the checklist =====

    [TestCaseSource(nameof(Keys))]
    public async Task Submission_AsksOnlyForARequiredField_AndTheChecklistAgrees(string key)
    {
        foreach (var mode in Enum.GetValues<ApplicationFieldMode>())
        {
            SavedApplication();
            if (key == ApplicationFieldCatalog.PrimaryGuardianName)
            {
                // The rest of him is there, only the name is not.
                (_primary!.FirstName, _primary.LastName, _primary.Phone) = ("", "", "777111222");
            }

            SetModes((key, mode));

            var refusal = await SubmissionRefusalAsync();
            var gaps = await ChecklistGapsAsync();

            Assert.That(refusal, Is.EqualTo(mode == ApplicationFieldMode.Required ? ApplicationFieldRules.MissingMessage(key) : null), $"{key} {mode}");
            Assert.That(gaps, Has.Count.EqualTo(mode == ApplicationFieldMode.Required ? 1 : 0), $"{key} {mode}: {string.Join(", ", gaps)}");
        }

        SavedApplication(withValues: true);
        SetModes((key, ApplicationFieldMode.Required));
        Assert.That(await SubmissionRefusalAsync(), Is.Null);
        Assert.That(await ChecklistGapsAsync(), Is.Empty);
    }

    [Test]
    public async Task Submission_WithSeveralRequiredFieldsMissing_NamesThemAll_InTheOrderOfTheForm()
    {
        SavedApplication();
        SetModes((ApplicationFieldCatalog.ParentNote, ApplicationFieldMode.Required), (ApplicationFieldCatalog.ChildGender, ApplicationFieldMode.Required), (ApplicationFieldCatalog.SecondaryGuardianPhone, ApplicationFieldMode.Required));

        Assert.That(await SubmissionRefusalAsync(), Is.EqualTo("Pohlaví dítěte je povinné. Telefon druhého zákonného zástupce je povinný. Poznámka rodiče je povinná."));
        Assert.That(await ChecklistGapsAsync(), Is.EqualTo(new[] { "child", "second_guardian", "parent_note" }));
    }

    // ===== The birth number =====

    [TestCase(ApplicationFieldMode.Hidden, "CZ", null, null)]
    [TestCase(ApplicationFieldMode.Optional, "CZ", BirthNumberOfBorn, null)]
    [TestCase(ApplicationFieldMode.Required, "CZ", BirthNumberOfBorn, null)]
    [TestCase(ApplicationFieldMode.Hidden, "SK", null, null)]
    [TestCase(ApplicationFieldMode.Optional, "SK", BirthNumberOfBorn, null)]
    [TestCase(ApplicationFieldMode.Required, "SK", BirthNumberOfBorn, null)]
    public async Task BirthNumber_GivenByTheParent(ApplicationFieldMode mode, string nationality, string? stored, string? expectedError)
    {
        SetModes((ApplicationFieldCatalog.ChildBirthNumber, mode));
        var requests = new Requests();
        (requests.Child.Nationality, requests.Child.BirthNumber, requests.Child.DateOfBirth) = (nationality, BirthNumberOfBorn, OlderBorn);

        var (error, _) = await SaveAsync(requests, ApplicationFieldCatalog.ChildBirthNumber);

        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(_child!.BirthNumber, Is.EqualTo(stored));
        // The date of a Czech child whose number the event takes is the one of the number; otherwise it is the one the parent typed.
        Assert.That(_child.DateOfBirth, Is.EqualTo(stored is not null && nationality == "CZ" ? Born : OlderBorn));
    }

    [TestCase(ApplicationFieldMode.Hidden, "CZ", false)]
    [TestCase(ApplicationFieldMode.Optional, "CZ", false)]
    [TestCase(ApplicationFieldMode.Required, "CZ", true)]
    [TestCase(ApplicationFieldMode.Required, "SK", false)]
    [TestCase(ApplicationFieldMode.Required, null, true)]
    public async Task BirthNumber_Missing_IsRefusedOnlyWhereRequired_AndOnlyOfACzechChild(ApplicationFieldMode mode, string? nationality, bool isRefused)
    {
        SetModes((ApplicationFieldCatalog.ChildBirthNumber, mode));
        var requests = new Requests();
        requests.Child.Nationality = nationality!;

        var (error, status) = await SaveAsync(requests, ApplicationFieldCatalog.ChildBirthNumber);
        Assert.That((error, status), Is.EqualTo(isRefused ? ((string?)"Pro české státní občanství je rodné číslo povinné.", 400) : (null, 200)));

        SavedApplication();
        _child!.Nationality = nationality ?? "CZ";
        Assert.That(await SubmissionRefusalAsync() is not null, Is.EqualTo(isRefused));
        Assert.That(await ChecklistGapsAsync(), Is.EqualTo(isRefused ? ["child_birth_number"] : Array.Empty<string>()));
    }

    [TestCase(ApplicationFieldMode.Optional)]
    [TestCase(ApplicationFieldMode.Required)]
    public async Task BirthNumber_OfACzechChild_IsValidatedWhereverTheEventTakesIt(ApplicationFieldMode mode)
    {
        SetModes((ApplicationFieldCatalog.ChildBirthNumber, mode));
        var requests = new Requests();
        (requests.Child.Nationality, requests.Child.BirthNumber) = ("CZ", "1605101004");

        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.ChildBirthNumber)).StatusCode, Is.EqualTo(400));
        Assert.That(_child, Is.Null);
    }

    [Test]
    public async Task BirthNumber_WithAHiddenDateOfBirth_IsStored_ButTheDateIsNot()
    {
        SetModes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required), (ApplicationFieldCatalog.ChildDateOfBirth, ApplicationFieldMode.Hidden));
        var requests = new Requests();
        (requests.Child.Nationality, requests.Child.BirthNumber, requests.Child.DateOfBirth) = ("CZ", BirthNumberOfBorn, Born);

        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.ChildBirthNumber)).Error, Is.Null);
        Assert.That((_child!.BirthNumber, _child.DateOfBirth), Is.EqualTo((BirthNumberOfBorn, (DateTime?)null)));
    }

    // ===== The nationality =====

    [TestCase(ApplicationFieldMode.Hidden, "SK", "CZ", null)]
    [TestCase(ApplicationFieldMode.Hidden, "nesmysl", "CZ", null)]
    [TestCase(ApplicationFieldMode.Optional, "SK", "SK", null)]
    [TestCase(ApplicationFieldMode.Optional, "", "CZ", null)]
    [TestCase(ApplicationFieldMode.Required, "SK", "SK", null)]
    [TestCase(ApplicationFieldMode.Required, null, "CZ", null, Description = "left out of the request it is Czech, as in 1.0.0")]
    [TestCase(ApplicationFieldMode.Required, "", null, "Státní občanství dítěte je povinné.")]
    public async Task Nationality_ByTheModeOfTheEvent(ApplicationFieldMode mode, string? sent, string? stored, string? expectedError)
    {
        SetModes((ApplicationFieldCatalog.ChildNationality, mode));
        var requests = new Requests();
        requests.Child.Nationality = sent!;

        var (error, _) = await SaveAsync(requests, ApplicationFieldCatalog.ChildNationality);

        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(_child?.Nationality, Is.EqualTo(stored));
    }

    // An answer from the time the event asked for the nationality stays and counts: a foreign child is not asked for a Czech birth number it does not have.
    [TestCase("DE", null)]
    [TestCase("CZ", "Pro české státní občanství je rodné číslo povinné.")]
    public async Task HiddenNationality_OnFile_StillDecidesAboutTheBirthNumber(string onFile, string? expectedError)
    {
        SavedApplication();
        _child!.Nationality = onFile;
        SetModes((ApplicationFieldCatalog.ChildNationality, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required));
        var requests = new Requests();
        requests.Child.Nationality = "CZ";

        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.ChildNationality)).Error, Is.EqualTo(expectedError));
        Assert.That(await SubmissionRefusalAsync(), Is.EqualTo(expectedError));
        Assert.That(_child.Nationality, Is.EqualTo(onFile));
    }

    // ===== The guardians as a whole =====

    [Test]
    public async Task HiddenFirstGuardian_MakesNoRow_AndTheApplicationCanBeSent()
    {
        SetModes((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden));

        Assert.That(await SaveAsync(new Requests(), ApplicationFieldCatalog.PrimaryGuardian), Is.EqualTo(((string?)null, 200)));
        Assert.That((_primary, _secondary), Is.EqualTo(((PrimaryGuardian?)null, (SecondaryGuardian?)null)));

        _child = new ChildInfo { ApplicationId = _applicationId, FirstName = "Tomáš", LastName = "Novák", Nationality = "SK" };
        Assert.That(await SubmissionRefusalAsync(), Is.Null);
        Assert.That(await ChecklistGapsAsync(), Is.Empty);
    }

    // Every field of a required guardian can be hidden one by one: the parent is then asked for nothing about him, so nothing may be missing either.
    [TestCase(ApplicationFieldMode.Optional)]
    [TestCase(ApplicationFieldMode.Required)]
    public async Task AFirstGuardianWithEveryFieldHidden_MakesNoRow_AndTheApplicationCanBeSent(ApplicationFieldMode mode)
    {
        SetModes(
            (ApplicationFieldCatalog.PrimaryGuardian, mode), (ApplicationFieldCatalog.PrimaryGuardianName, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianRelationship, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianAddress, ApplicationFieldMode.Hidden));
        foreach (var sent in new PrimaryGuardianRequest?[] { null, new(), new() { Email = ParentEmail } })
        {
            var requests = new Requests();
            (requests.Guardians.PrimaryGuardian, requests.Guardians.SecondaryGuardian) = (sent, null);

            Assert.That(await SaveAsync(requests, ApplicationFieldCatalog.PrimaryGuardian), Is.EqualTo(((string?)null, 200)));
            Assert.That(_primary, Is.Null);
        }

        _child = new ChildInfo { ApplicationId = _applicationId, FirstName = "Tomáš", LastName = "Novák", Nationality = "SK" };
        Assert.That(await SubmissionRefusalAsync(), Is.Null);
        Assert.That(await ChecklistGapsAsync(), Is.Empty);
    }

    [Test]
    public async Task HiddenGuardians_OnFile_AreNeitherChangedNorDeleted()
    {
        SavedApplication(withValues: true);
        var (primaryPhone, secondaryEmail) = (_primary!.Phone, _secondary!.Email);
        SetModes((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden));
        var requests = new Requests();
        requests.Guardians.PrimaryGuardian!.Phone = "777999999";
        requests.Guardians.SecondaryGuardian = null;

        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.PrimaryGuardian)).Error, Is.Null);

        Assert.That((_primary.Phone, _secondary.Email), Is.EqualTo((primaryPhone, secondaryEmail)));
    }

    [TestCase(ApplicationFieldMode.Optional, true)]
    [TestCase(ApplicationFieldMode.Required, false)]
    public async Task AnEmptyFirstGuardian_IsFineOnlyWhereOptional(ApplicationFieldMode mode, bool isFine)
    {
        // The name of a guardian is required in both: an optional guardian may be left out as a whole, not filled in by half.
        SetModes((ApplicationFieldCatalog.PrimaryGuardian, mode), (ApplicationFieldCatalog.PrimaryGuardianName, ApplicationFieldMode.Required));
        foreach (var empty in new PrimaryGuardianRequest?[] { null, new() })
        {
            var requests = new Requests();
            requests.Guardians.PrimaryGuardian = empty;
            var (error, status) = await SaveAsync(requests, ApplicationFieldCatalog.PrimaryGuardian);

            Assert.That(status, Is.EqualTo(isFine ? 200 : 400), error);
            Assert.That(_primary, Is.Null);
        }

        var half = new Requests();
        half.Guardians.PrimaryGuardian = new PrimaryGuardianRequest { Email = ParentEmail, Phone = "777111222" };
        Assert.That(await SaveAsync(half, ApplicationFieldCatalog.PrimaryGuardian), Is.EqualTo(((string?)"Jméno a příjmení zákonného zástupce je povinné.", 400)));
    }

    [TestCase(ApplicationFieldMode.Hidden, true)]
    [TestCase(ApplicationFieldMode.Optional, true)]
    [TestCase(ApplicationFieldMode.Required, false)]
    public async Task WithoutASecondGuardian_OnlyAnEventThatRequiresHimRefuses(ApplicationFieldMode mode, bool isFine)
    {
        SetModes((ApplicationFieldCatalog.SecondaryGuardian, mode));
        var requests = new Requests();
        requests.Guardians.SecondaryGuardian = null;

        var answer = await SaveAsync(requests, ApplicationFieldCatalog.SecondaryGuardian);

        Assert.That(answer, Is.EqualTo(isFine ? ((string?)null, 200) : (ApplicationFieldRules.MissingMessage(ApplicationFieldCatalog.SecondaryGuardian), 400)));
        SavedApplication();
        _secondary = null;
        Assert.That(await SubmissionRefusalAsync() is null, Is.EqualTo(isFine));
        Assert.That(await ChecklistGapsAsync(), Is.EqualTo(isFine ? Array.Empty<string>() : ["second_guardian"]));
    }

    // ===== The defaults =====

    [Test]
    public async Task AnEventWithoutSettings_AsksForWhatTheWizardOfVersion100AskedFor()
    {
        _camp.RequireBirthNumber = true;
        _camp.FieldSettings = null;
        var requests = new Requests();
        (requests.Child.Nationality, requests.Child.BirthNumber, requests.Child.HealthInsuranceCompanyOther) = (null!, BirthNumberOfBorn, "Union");
        requests.Guardians.SecondaryGuardian = new SecondaryGuardianRequest { Phone = "777333444" };

        // The server of 1.0.0 took these without a word, its wizard did not.
        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.ChildGender)).Error, Is.EqualTo("Pohlaví dítěte je povinné."));
        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.PrimaryGuardian)).Error,
            Is.EqualTo("Vztah zákonného zástupce k dítěti je povinný. Telefon zákonného zástupce je povinný. E-mail druhého zákonného zástupce je povinný."));

        // The least a parent could send: no health restrictions, no address, no second guardian, no note.
        requests.Child.Gender = Gender.Female;
        (requests.Guardians.PrimaryGuardian!.Relationship, requests.Guardians.PrimaryGuardian.Phone) = (Relationship.Mother, "777111222");
        requests.Guardians.SecondaryGuardian = null;
        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.ChildGender)).Error, Is.Null);
        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.PrimaryGuardian)).Error, Is.Null);
        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.ParentNote)).Error, Is.Null);
        Assert.That(await SubmissionRefusalAsync(), Is.Null);
        Assert.That(await ChecklistGapsAsync(), Is.Empty);
    }

    // ===== A sent application =====

    [Test]
    public async Task AfterSubmit_AFieldThatBecameRequiredLater_DoesNotBlockTheContacts_ButEmptyingItIsRefused()
    {
        SavedApplication();
        _application.SubmittedAt = Now.AddDays(-1);
        SetModes((ApplicationFieldCatalog.PrimaryGuardianAddress, ApplicationFieldMode.Required));
        var requests = new Requests();
        requests.Guardians.PrimaryGuardian!.Phone = "777111222";

        Assert.That((await SaveAsync(requests, ApplicationFieldCatalog.PrimaryGuardian)).Error, Is.Null, "the address was never asked for, the parent only changes the phone");
        Assert.That(_primary!.Phone, Is.EqualTo("777111222"));

        _primary.Address = "Ulice 1";
        Assert.That(await SaveAsync(requests, ApplicationFieldCatalog.PrimaryGuardian), Is.EqualTo(((string?)"Adresa zákonného zástupce je povinná.", 400)));
    }

    // ===== The basics of the child an assistant writes =====

    [Test]
    public async Task ChildBasics_HiddenFields_AreIgnored_AndTheFirstSaveNeedsOnlyTheNames()
    {
        SetModes((ApplicationFieldCatalog.ChildDateOfBirth, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.ChildGender, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.ChildNationality, ApplicationFieldMode.Hidden));

        var (_, error, _) = await ChildService().UpdateChildBasicsAsync(_applicationId, _parentId, new("Tomáš", "Novák", Born, Gender.Male, "SK"));

        Assert.That(error, Is.Null);
        Assert.That((_child!.FirstName, _child.DateOfBirth, _child.Gender, _child.Nationality), Is.EqualTo(("Tomáš", (DateTime?)null, (Gender?)null, "CZ")));
    }

    [TestCase(ApplicationFieldMode.Optional, null)]
    [TestCase(ApplicationFieldMode.Required, "Pro první uložení údajů o dítěti je potřeba jméno, příjmení a datum narození.")]
    public async Task ChildBasics_TheFirstSave_NeedsTheDateOnlyWhereRequired(ApplicationFieldMode mode, string? expected)
    {
        SetModes((ApplicationFieldCatalog.ChildDateOfBirth, mode));

        var (_, error, _) = await ChildService().UpdateChildBasicsAsync(_applicationId, _parentId, new("Tomáš", "Novák", null, null, null));

        Assert.That(error, Is.EqualTo(expected));
    }
}
