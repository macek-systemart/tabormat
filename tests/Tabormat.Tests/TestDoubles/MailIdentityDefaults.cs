using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// The sender identity for service tests that do not test it: a real <see cref="OrganizerMailIdentityService"/> over an organizer that saved
/// no mail settings, so the replies go to the organizer's contact e-mail (D-097).
/// </summary>
public static class MailIdentityDefaults
{
    /// <summary>The repository of an organizer that never saved mail settings: replies go where they always went (D-097).</summary>
    public static IOrganizerMailSettingsRepository NoSettings() => Mock.Of<IOrganizerMailSettingsRepository>();

    public static IOrganizerMailIdentityService ContactEmail() => new OrganizerMailIdentityService(NoSettings());
}
