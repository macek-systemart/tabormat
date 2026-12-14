using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// Where the keys of the instance (<c>JwtSettings:SecretKey</c> and <c>MailSecrets:Key</c>) come from: <see cref="File"/> = both from
/// <c>&lt;DataPath&gt;/secrets.json</c>, which the first start made; <see cref="Environment"/> = the environment sets at least one of them
/// (<c>JWT_SECRET</c>, <c>MAIL_SECRETS_KEY</c>, written to <c>.env</c> by the installation), so a restored instance needs the same variables.
/// A backup carries the effective keys either way.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<InstanceSecretsSource>))]
public enum InstanceSecretsSource
{
    File,
    Environment
}
