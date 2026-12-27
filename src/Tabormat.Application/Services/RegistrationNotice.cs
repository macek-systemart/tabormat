using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

public static class RegistrationNotice
{
    public const string ConfirmationRequired = "Načtěte registraci znovu a potvrďte seznámení s aktuálními zásadami pořadatele.";

    public static bool Matches(OrganizerPrivacyPolicy? policy, RegistrationConfirmation? confirmation) =>
        policy?.RegistrationNotice is null ||
        (confirmation is not null && confirmation.NoticeVersion == policy.RegistrationNoticeVersion && confirmation.PolicyVersion == policy.Version);

    public static void Record(User user, OrganizerPrivacyPolicy? policy, DateTime now)
    {
        if (policy?.RegistrationNotice is null)
            policy = null;
        user.RegistrationNotice = policy?.RegistrationNotice;
        user.RegistrationNoticeVersion = policy?.RegistrationNoticeVersion;
        user.RegistrationPolicyVersion = policy?.Version;
        user.RegistrationOrganizerId = policy?.OrganizerId;
        user.RegistrationConfirmedAt = policy is null ? null : now;
    }
}
