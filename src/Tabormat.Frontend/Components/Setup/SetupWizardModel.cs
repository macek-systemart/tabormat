using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Setup;

/// <summary>
/// What the first-run wizard has collected, shared by its steps. Until the code comes back nothing exists on the server, so everything the
/// owner typed lives here; after the account is created (<see cref="Account"/>) the passwords and the token are dropped and the last two steps work
/// with the signed-in owner.
/// </summary>
public sealed class SetupWizardModel
{
    public const string DefaultPort = "587";

    /// <summary>The data of the first server call (the token, the organization, the owner, the own SMTP server).</summary>
    public SetupSendCodeRequest Request { get; } = new() { SmtpPort = 587, SmtpSecurity = OwnSmtpSecurity.StartTls };

    public string PasswordConfirm { get; set; } = string.Empty;

    /// <summary>The port as typed; parsed into <see cref="SetupSendCodeRequest.SmtpPort"/> when the step is left.</summary>
    public string PortText { get; set; } = DefaultPort;

    /// <summary>The code from the e-mail, as typed.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The server took the test message: the code entry is open.</summary>
    public bool CodeSent { get; set; }

    public DateTime? CodeExpiresAt { get; set; }

    /// <summary>The answer of the completed setup: the owner is created and signed in. Null until then.</summary>
    public LoginResponse? Account { get; private set; }

    public Guid? OrganizerId => Account?.OrganizerId;

    /// <summary>The setup of the organization is complete: the passwords and the token have done their work and are dropped.</summary>
    public void Complete(LoginResponse account)
    {
        Account = account;
        Request.SetupToken = string.Empty;
        Request.Password = string.Empty;
        Request.SmtpPassword = null;
        PasswordConfirm = string.Empty;
        Code = string.Empty;
    }
}
