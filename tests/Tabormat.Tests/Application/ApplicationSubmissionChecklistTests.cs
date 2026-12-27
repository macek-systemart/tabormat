using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// <see cref="ApplicationSubmissionChecklist"/> (D-120): what <c>submit_application</c> tells a parent who cannot finish the application through an AI assistant. It lists the gaps in the order
/// of the wizard with a stable code each, and it never reads or reveals the value of a birth number, an insurer or a health text, only that one is missing.
/// </summary>
[TestFixture]
public class ApplicationSubmissionChecklistTests
{
    private readonly Guid _parentId = Guid.NewGuid();
    private readonly Guid _applicationId = Guid.NewGuid();

    private Camp _camp = null!;
    private CampApplication _application = null!;
    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private Mock<IPrimaryGuardianRepository> _guardians = null!;
    private Mock<ISecondaryGuardianRepository> _secondGuardians = null!;
    private Mock<IApplicationConsentsRepository> _consents = null!;
    private Mock<IOrganizerPrivacyPolicyRepository> _policies = null!;
    private Mock<IOrganizerConsentTextsRepository> _texts = null!;
    private Mock<ICustomFieldRepository> _fields = null!;
    private Mock<ICustomFieldValueRepository> _values = null!;
    private Mock<ICampRequiredDocumentRepository> _requiredDocuments = null!;
    private Mock<IApplicationDocumentRepository> _documents = null!;
    private ApplicationSubmissionChecklist _checklist = null!;

    [SetUp]
    public void SetUp()
    {
        _camp = TestEntities.Camp(Guid.NewGuid());
        _camp.RequireBirthNumber = true;
        _application = TestEntities.Application(_applicationId, _camp, _parentId);

        _applications = new Mock<IApplicationRepository>();
        _children = new Mock<IChildInfoRepository>();
        _guardians = new Mock<IPrimaryGuardianRepository>();
        _secondGuardians = new Mock<ISecondaryGuardianRepository>();
        _consents = new Mock<IApplicationConsentsRepository>();
        _policies = new Mock<IOrganizerPrivacyPolicyRepository>();
        _texts = new Mock<IOrganizerConsentTextsRepository>();
        ApplicationFixtureDefaults.FillConsentTexts(_texts);
        _fields = new Mock<ICustomFieldRepository>();
        _values = new Mock<ICustomFieldValueRepository>();
        _requiredDocuments = new Mock<ICampRequiredDocumentRepository>();
        _documents = new Mock<IApplicationDocumentRepository>();

        _applications.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _fields.Setup(r => r.GetByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _values.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _requiredDocuments.Setup(r => r.GetByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _documents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        _checklist = new ApplicationSubmissionChecklist(_applications.Object, _children.Object, _guardians.Object, _secondGuardians.Object, _consents.Object, _policies.Object, _texts.Object, _fields.Object, _values.Object,
            _requiredDocuments.Object, _documents.Object);
    }

    private void GiveACompleteApplication()
    {
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ChildInfo
        {
            ApplicationId = _applicationId,
            FirstName = "Tomáš",
            LastName = "Testovací",
            DateOfBirth = new DateTime(2014, 5, 10, 0, 0, 0, DateTimeKind.Utc),
            Gender = Gender.Male,
            Nationality = "CZ",
            BirthNumber = "1405101005",
            HealthInsuranceCompanyId = Guid.NewGuid(),
        });
        _guardians.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(new PrimaryGuardian { ApplicationId = _applicationId, FirstName = "Jana", LastName = "Testovací", Relationship = Relationship.Mother, Phone = "777123456" });
        _policies.Setup(r => r.GetByOrganizerIdAsync(_camp.OrganizerId, It.IsAny<CancellationToken>())).ReturnsAsync(new OrganizerPrivacyPolicy { OrganizerId = _camp.OrganizerId, Version = 3 });
        _consents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ApplicationConsents
        {
            ApplicationId = _applicationId,
            DataProcessingConsent = true,
            DataProcessingConsentVersion = 1,
            DataProcessingConsentText = ApplicationFixtureDefaults.CompleteConsentTexts(_camp.OrganizerId).DataProcessingText,
            OrganizerPrivacyPolicyConsent = true,
            OrganizerPrivacyPolicyVersion = 3,
            OrganizerPrivacyPolicyConsentTextVersion = 1,
            OrganizerPrivacyPolicyConsentText = ApplicationFixtureDefaults.CompleteConsentTexts(_camp.OrganizerId).PrivacyPolicyConsentText,
        });
    }

    private async Task<IReadOnlyList<SubmissionGap>> GapsAsync()
    {
        var (response, error, statusCode) = await _checklist.GetAsync(_applicationId, _parentId, isAdmin: false);
        Assert.That(error, Is.Null, "the checklist itself did not fail");
        Assert.That(statusCode, Is.EqualTo(200));
        return response!.Gaps;
    }

    [Test]
    public async Task ACompleteApplication_HasNoGaps()
    {
        GiveACompleteApplication();

        Assert.That(await GapsAsync(), Is.Empty);
    }

    [Test]
    public async Task AnEmptyConsentSetNeedsNoConsentRowAndNoDepartureText()
    {
        GiveACompleteApplication();
        _camp.ConsentSettings = new() { DataProcessing = ApplicationFieldMode.Hidden, PrivacyPolicy = ApplicationFieldMode.Hidden, Terms = ApplicationFieldMode.Hidden };
        _texts.Setup(r => r.GetByOrganizerIdAsync(_camp.OrganizerId, It.IsAny<CancellationToken>())).ReturnsAsync((OrganizerConsentTexts?)null);
        _consents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync((ApplicationConsents?)null);
        Assert.That(await GapsAsync(), Is.Empty);
    }

    [TestCase(ApplicationFieldMode.Optional, false)]
    [TestCase(ApplicationFieldMode.Required, true)]
    public async Task ARefusedCustomConsentIsMissingOnlyWhenRequired(ApplicationFieldMode mode, bool required)
    {
        GiveACompleteApplication();
        var revision = new OrganizerConsentRevision
        {
            Id = Guid.NewGuid(), OrganizerId = _camp.OrganizerId, Version = 1,
            Name = "Storno", Description = "Ukázkový souhlas", Text = "Ukázkový obsah.",
        };
        _camp.ConsentSettings = new() { DataProcessing = ApplicationFieldMode.Hidden, PrivacyPolicy = ApplicationFieldMode.Hidden,
            Terms = ApplicationFieldMode.Hidden, Custom = [new(revision.Id, mode)] };
        _texts.Setup(r => r.GetRevisionsAsync(_camp.OrganizerId, It.IsAny<Guid[]>(), It.IsAny<CancellationToken>())).ReturnsAsync([revision]);
        _consents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ApplicationConsents
        {
            Evidence = new([new(new(revision.Id.ToString(), mode, revision.Name, revision.Description, revision.Text, 1), false, null)], []),
        });
        Assert.That((await GapsAsync()).Any(g => g.Code == "consents"), Is.EqualTo(required));
        _camp.ConsentSettings.Custom = [new(revision.Id, mode == ApplicationFieldMode.Optional ? ApplicationFieldMode.Required : ApplicationFieldMode.Optional)];
        Assert.That((await GapsAsync()).Single().Code, Is.EqualTo("consents"), "changed mode requires a fresh answer");
    }

    [Test]
    public async Task AnEmptyApplication_ListsEveryStepOfTheWizard_InItsOrder()
    {
        var gaps = await GapsAsync();

        Assert.That(gaps.Select(g => g.Code), Is.EqualTo(new[] { "child", "guardian", "consents" }));
    }

    [Test]
    public async Task AChildWithoutABirthNumberAndAnInsurer_IsReportedAsMissing_WithoutTheValuesBeingNamed()
    {
        GiveACompleteApplication();
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ChildInfo
        {
            ApplicationId = _applicationId,
            FirstName = "Tomáš",
            LastName = "Testovací",
            DateOfBirth = new DateTime(2014, 5, 10, 0, 0, 0, DateTimeKind.Utc),
            Gender = Gender.Male,
            Nationality = "CZ",
        });

        var gaps = await GapsAsync();

        Assert.That(gaps.Select(g => g.Code), Is.EqualTo(new[] { "child_birth_number", "child_health_insurance" }));
        Assert.That(gaps.All(g => g.Items.Count == 0), Is.True, "no item of the child's data is listed");
    }

    [Test]
    public async Task AForeignChild_DoesNotNeedABirthNumber()
    {
        GiveACompleteApplication();
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ChildInfo
        {
            ApplicationId = _applicationId,
            FirstName = "Jan",
            LastName = "Novak",
            Nationality = "SK",
            DateOfBirth = new DateTime(2014, 5, 10, 0, 0, 0, DateTimeKind.Utc),
            Gender = Gender.Male,
            HealthInsuranceCompanyOther = "Union",
        });

        Assert.That(await GapsAsync(), Is.Empty);
    }

    [Test]
    public async Task ConsentsGivenToAnOlderVersionOfThePolicy_AreMissingAgain()
    {
        GiveACompleteApplication();
        _policies.Setup(r => r.GetByOrganizerIdAsync(_camp.OrganizerId, It.IsAny<CancellationToken>())).ReturnsAsync(new OrganizerPrivacyPolicy { OrganizerId = _camp.OrganizerId, Version = 4 });

        Assert.That((await GapsAsync()).Select(g => g.Code), Is.EqualTo(new[] { "consents" }));
    }

    // The same check as the submission: a consent given to an older consent text of the organizer, or no texts at all, is missing again.
    [TestCase(true, Description = "the organizer changed its text of the consent to the processing")]
    [TestCase(false, Description = "the organizer has no consent texts")]
    public async Task ConsentsThatDoNotCoverTheCurrentConsentTexts_AreMissingAgain(bool changed)
    {
        GiveACompleteApplication();
        var texts = changed ? ApplicationFixtureDefaults.CompleteConsentTexts(_camp.OrganizerId) : null;
        if (texts is not null)
        {
            texts.DataProcessingVersion = 2;
        }
        _texts.Setup(r => r.GetByOrganizerIdAsync(_camp.OrganizerId, It.IsAny<CancellationToken>())).ReturnsAsync(texts);

        Assert.That((await GapsAsync()).Select(g => g.Code), Is.EqualTo(new[] { "consents" }));
    }

    // Without the organizer's texts the gap says it is the organizer's step: the parent cannot give a consent to a text that does not exist.
    [TestCase(true, Description = "no privacy policy")]
    [TestCase(false, Description = "no consent texts")]
    public async Task WithoutTheOrganizersTexts_TheConsentGapNamesTheOrganizer(bool noPolicy)
    {
        GiveACompleteApplication();
        if (noPolicy)
        {
            _policies.Setup(r => r.GetByOrganizerIdAsync(_camp.OrganizerId, It.IsAny<CancellationToken>())).ReturnsAsync((OrganizerPrivacyPolicy?)null);
        }
        else
        {
            _texts.Setup(r => r.GetByOrganizerIdAsync(_camp.OrganizerId, It.IsAny<CancellationToken>())).ReturnsAsync((OrganizerConsentTexts?)null);
        }

        var gap = (await GapsAsync()).Single();
        Assert.Multiple(() =>
        {
            Assert.That(gap.Code, Is.EqualTo("consents"));
            Assert.That(gap.Summary, Does.StartWith(noPolicy ? ConsentsService.OrganizerPolicyMissingError : ConsentsService.ConsentTextsMissingError));
            Assert.That(gap.Summary, Does.Contain("Doplní je pořadatel"));
        });
    }

    [Test]
    public async Task ARequiredQuestionWithoutAnAnswer_IsNamedByItsLabel_AndAnOptionalOneIsNot()
    {
        GiveACompleteApplication();
        var required = new CustomField { Id = Guid.NewGuid(), CampId = _camp.Id, FieldType = CustomFieldType.ShortText, Label = "Alergie na potraviny", IsRequired = true, SortOrder = 1 };
        var optional = new CustomField { Id = Guid.NewGuid(), CampId = _camp.Id, FieldType = CustomFieldType.ShortText, Label = "Poznámka", IsRequired = false, SortOrder = 2 };
        _fields.Setup(r => r.GetByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync([required, optional]);

        var gaps = await GapsAsync();

        var gap = gaps.Single();
        Assert.That(gap.Code, Is.EqualTo("custom_fields"));
        Assert.That(gap.Items, Is.EqualTo(new[] { "Alergie na potraviny" }));
    }

    [Test]
    public async Task ARequiredDocument_CountsOnlyWhenAFileThatWasNotRejectedIsThere()
    {
        GiveACompleteApplication();
        var needed = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _camp.Id, Name = "Potvrzení o bezinfekčnosti", SubmissionRequired = true };
        var later = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _camp.Id, Name = "Posudek", SubmissionRequired = false };
        _requiredDocuments.Setup(r => r.GetByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync([needed, later]);
        _documents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ApplicationDocument { RequiredDocumentId = needed.Id, Status = ApplicationDocumentStatus.Rejected }]);

        var gap = (await GapsAsync()).Single();

        Assert.That(gap.Code, Is.EqualTo("documents"));
        Assert.That(gap.Items, Is.EqualTo(new[] { "Potvrzení o bezinfekčnosti" }), "a rejected file does not count, a document due later is not asked for");

        _documents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ApplicationDocument { RequiredDocumentId = needed.Id, Status = ApplicationDocumentStatus.PendingReview }]);

        Assert.That(await GapsAsync(), Is.Empty);
    }

    [Test]
    public async Task ASubmittedApplication_SaysSoAndAsksForNothingElse()
    {
        _application.Status = ApplicationStatus.Approved;
        _application.SubmittedAt = TestEntities.Anchor;

        var gap = (await GapsAsync()).Single();

        Assert.That(gap.Code, Is.EqualTo("already_submitted"));
    }

    [Test]
    public async Task ClosedRegistration_IsReported_ButNotForAnApplicationThatWasSentBackForCompletion()
    {
        GiveACompleteApplication();
        _camp.IsRegistrationOpen = false;

        Assert.That((await GapsAsync()).Select(g => g.Code), Is.EqualTo(new[] { "registration_closed" }));

        _application.Status = ApplicationStatus.PendingCompletion;
        _application.SubmittedAt = TestEntities.Anchor;

        Assert.That(await GapsAsync(), Is.Empty, "the organizer asked for the completion, the closed registration does not stop it");
    }

    [Test]
    public async Task TheChecklist_SaysWhetherTheOrganizerAskedForACompletion_SoTheLinkOpensTheRightWizard()
    {
        var (draft, _, _) = await _checklist.GetAsync(_applicationId, _parentId, isAdmin: false);

        Assert.That(draft!.IsResubmission, Is.False, "a draft is continued with ?draft=");

        _application.Status = ApplicationStatus.PendingCompletion;
        _application.SubmittedAt = TestEntities.Anchor;
        var (completion, _, _) = await _checklist.GetAsync(_applicationId, _parentId, isAdmin: false);

        Assert.That(completion!.IsResubmission, Is.True, "a completion is continued with ?completion=");
    }

    [Test]
    public async Task AnApplicationOfSomebodyElse_IsRefused_AndNothingIsRead()
    {
        var (response, error, statusCode) = await _checklist.GetAsync(_applicationId, Guid.NewGuid(), isAdmin: false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(403));
        _children.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task AMissingApplication_IsNotFound()
    {
        var (response, _, statusCode) = await _checklist.GetAsync(Guid.NewGuid(), _parentId, isAdmin: false);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(404));
    }
}
