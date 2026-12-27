using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class RegistrationOpeningGuard : IRegistrationOpeningGuard
{
    private const string MissingPrivacyPolicyError =
        "Před otevřením registrace musíte vyplnit zásady ochrany osobních údajů. Přejděte do sekce Ochrana osobních údajů.";

    private const string MissingConsentTextsError =
        "Před otevřením registrace musíte vyplnit texty souhlasů. Přejděte do sekce Ochrana osobních údajů.";

    private readonly IOrganizerRepository _organizerRepository;

    public RegistrationOpeningGuard(IOrganizerRepository organizerRepository)
    {
        _organizerRepository = organizerRepository;
    }

    public async Task<string?> EnsureCanOpenAsync(Camp camp, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdWithLegalTextsAsync(camp.OrganizerId, cancellationToken);

        // The first unmet condition, in the order of the readiness box.
        if (!HasPrivacyPolicy(organizer))
            return MissingPrivacyPolicyError;
        if (CampConsents.Resolve(camp).Terms != ApplicationFieldMode.Hidden && string.IsNullOrWhiteSpace(camp.TermsText))
            return "Před otevřením registrace vyplňte podmínky účasti v nastavení akce.";
        return CampConsents.HasWording(camp, organizer?.ConsentTexts) ? null : MissingConsentTextsError;
    }

    public async Task<RegistrationReadinessResponse> GetReadinessAsync(
        Guid organizerId, Camp? camp, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdWithLegalTextsAsync(organizerId, cancellationToken);

        var hasPolicy = HasPrivacyPolicy(organizer);
        var hasConsentTexts = CampConsents.HasWording(camp, organizer?.ConsentTexts);

        var conditions = new List<RegistrationConditionResponse>
        {
            new()
            {
                Condition = RegistrationCondition.PrivacyPolicy,
                IsMet = hasPolicy,
                Message = hasPolicy
                    ? "Zásady ochrany osobních údajů jsou vyplněné."
                    : "Vyplňte zásady ochrany osobních údajů pořadatele."
            },
            new()
            {
                Condition = RegistrationCondition.ConsentTexts,
                IsMet = hasConsentTexts,
                Message = hasConsentTexts
                    ? "Texty souhlasů jsou vyplněné."
                    : "Vyplňte znění všech zapnutých souhlasů v přihlášce."
            }
        };

        return new RegistrationReadinessResponse
        {
            CanOpen = conditions.All(c => c.IsMet),
            IsRegistrationOpen = camp?.IsRegistrationOpen == true,
            Conditions = conditions
        };
    }

    private static bool HasPrivacyPolicy(Organizer? organizer) =>
        organizer?.PrivacyPolicy is not null && !string.IsNullOrWhiteSpace(organizer.PrivacyPolicy.Content);
}
