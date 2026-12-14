using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The effective keys of the running instance (after the start made or read the missing ones, <c>InstanceSecrets</c> of the API) and where they come from.
/// A backup carries them in <c>secrets.json</c> whatever their source, so a restored instance reads the stored mail passwords; the source tells the owner
/// whether the new instance needs the same variables of the environment too.
/// </summary>
public interface IInstanceSecrets
{
    InstanceSecretsSource Source { get; }

    /// <summary><c>JwtSettings:SecretKey</c>; null when it is blank.</summary>
    string? JwtSecret { get; }

    /// <summary><c>MailSecrets:Key</c>; null when it is blank (the own mail servers of the organizers are off).</summary>
    string? MailSecretsKey { get; }
}
