using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

// One instance, one organization: opening a registration needs the privacy policy and the consent texts of the organizer (Tabormat ships no wording of either).
[TestFixture]
public class RegistrationOpeningGuardTests
{
    private const string MissingPolicyError =
        "Před otevřením registrace musíte vyplnit zásady ochrany osobních údajů. Přejděte do sekce Ochrana osobních údajů.";

    private const string MissingConsentTextsError =
        "Před otevřením registrace musíte vyplnit texty souhlasů. Přejděte do sekce Ochrana osobních údajů.";

    private Mock<IOrganizerRepository> _organizerRepository = null!;
    private RegistrationOpeningGuard _guard = null!;
    private Organizer _organizer = null!;
    private Camp _camp = null!;

    [SetUp]
    public void SetUp()
    {
        _organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            PrivacyPolicy = new OrganizerPrivacyPolicy { Content = "Zásady ochrany osobních údajů" },
            ConsentTexts = CompleteTexts(),
        };
        _camp = new Camp { Id = Guid.NewGuid(), OrganizerId = _organizer.Id, Organizer = _organizer };
        _organizerRepository = new Mock<IOrganizerRepository>();
        _organizerRepository.Setup(x => x.GetByIdWithLegalTextsAsync(_organizer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_organizer);
        _guard = new RegistrationOpeningGuard(_organizerRepository.Object);
    }

    private static OrganizerConsentTexts CompleteTexts() => new()
    {
        DataProcessingText = "Ukázkový text A (test).", DataProcessingVersion = 1,
        PrivacyPolicyConsentText = "Ukázkový text B (test).", PrivacyPolicyConsentVersion = 1,
        SelfDepartureText = "Ukázkový text C (test).", SelfDepartureVersion = 1,
    };

    [Test]
    public async Task EnsureCanOpenAsync_WithAPrivacyPolicyAndConsentTexts_ReturnsNull()
    {
        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.Null);
    }

    [TestCase(false, Description = "no privacy policy")]
    [TestCase(true, Description = "a policy with blank content")]
    public async Task EnsureCanOpenAsync_WithoutPrivacyPolicyText_ReturnsError(bool policyExists)
    {
        _organizer.PrivacyPolicy = policyExists ? new OrganizerPrivacyPolicy { Content = "   " } : null;

        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.EqualTo(MissingPolicyError));
    }

    [TestCase(false, Description = "no consent texts")]
    [TestCase(true, Description = "texts without the policy confirmation")]
    public async Task EnsureCanOpenAsync_WithoutAllConsentTexts_ReturnsError(bool textsExist)
    {
        _organizer.ConsentTexts = textsExist ? new OrganizerConsentTexts { DataProcessingText = "Ukázkový text A (test).", SelfDepartureText = "Ukázkový text C (test)." } : null;

        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.EqualTo(MissingConsentTextsError));
    }

    [Test]
    public async Task SelfDepartureIsIndependentAndOnlyActiveWordingBlocksOpening()
    {
        _organizer.ConsentTexts!.SelfDepartureText = string.Empty;
        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.Null);
        _organizer.ConsentTexts = null;
        _camp.ConsentSettings = new() { DataProcessing = ApplicationFieldMode.Hidden, PrivacyPolicy = ApplicationFieldMode.Hidden };
        Assert.That((await _guard.GetReadinessAsync(_organizer.Id, _camp)).CanOpen, Is.True);
        _camp.ConsentSettings.Terms = ApplicationFieldMode.Optional;
        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.Not.Null);
        _camp.TermsText = "Ukázkové podmínky akce.";
        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.Null);
        _camp.ConsentSettings.PrivacyPolicy = ApplicationFieldMode.Optional;
        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.EqualTo(MissingConsentTextsError));
        _camp.ConsentSettings.PrivacyPolicy = ApplicationFieldMode.Hidden;
        _organizer.PrivacyPolicy = null;
        Assert.That(await _guard.EnsureCanOpenAsync(_camp), Is.EqualTo(MissingPolicyError));
    }

    // ===== GetReadinessAsync (B-027) =====

    [Test]
    public async Task GetReadinessAsync_WithAPolicyAndConsentTexts_CanOpenAndListsBoth()
    {
        var readiness = await _guard.GetReadinessAsync(_organizer.Id, _camp);

        Assert.Multiple(() =>
        {
            Assert.That(readiness.CanOpen, Is.True);
            Assert.That(readiness.Conditions.Select(c => (c.Condition, c.IsMet, c.Message)), Is.EqualTo(new[]
            {
                (RegistrationCondition.PrivacyPolicy, true, "Zásady ochrany osobních údajů jsou vyplněné."),
                (RegistrationCondition.ConsentTexts, true, "Texty souhlasů jsou vyplněné."),
            }));
        });
    }

    [Test]
    public async Task GetReadinessAsync_WithoutAPrivacyPolicyAndConsentTexts_CannotOpen()
    {
        _organizer.PrivacyPolicy = null;
        _organizer.ConsentTexts = null;

        var readiness = await _guard.GetReadinessAsync(_organizer.Id, _camp);

        Assert.That(readiness.CanOpen, Is.False);
        Assert.That(readiness.Conditions.Select(c => (c.Condition, c.IsMet, c.Message)), Is.EqualTo(new[]
        {
            (RegistrationCondition.PrivacyPolicy, false, "Vyplňte zásady ochrany osobních údajů pořadatele."),
            (RegistrationCondition.ConsentTexts, false, "Vyplňte znění všech zapnutých souhlasů v přihlášce."),
        }));
    }

    // A camp the organizer is still creating has no open registration.
    [Test]
    public async Task GetReadinessAsync_NewCamp_IsNotOpen()
    {
        var readiness = await _guard.GetReadinessAsync(_organizer.Id, camp: null);

        Assert.That(readiness.IsRegistrationOpen, Is.False);
        Assert.That(readiness.CanOpen, Is.True);
    }

    [Test]
    public async Task GetReadinessAsync_ReportsWhetherTheRegistrationIsOpen()
    {
        _camp.IsRegistrationOpen = true;

        Assert.That((await _guard.GetReadinessAsync(_organizer.Id, _camp)).IsRegistrationOpen, Is.True);
    }

    // The box lists exactly what the opening would refuse: the guard refuses ⇔ the readiness has an unmet condition.
    [Test]
    public async Task GuardRefuses_ExactlyWhenTheReadinessHasAnUnmetCondition([Values] bool hasPolicy, [Values] bool hasTexts)
    {
        _organizer.PrivacyPolicy = hasPolicy ? new OrganizerPrivacyPolicy { Content = "Zásady" } : null;
        _organizer.ConsentTexts = hasTexts ? CompleteTexts() : null;

        var readiness = await _guard.GetReadinessAsync(_organizer.Id, _camp);
        var refusal = await _guard.EnsureCanOpenAsync(_camp);

        Assert.That(refusal is not null, Is.EqualTo(!readiness.CanOpen), $"refusal: {refusal}");
        Assert.That(readiness.CanOpen, Is.EqualTo(hasPolicy && hasTexts));
    }
}
