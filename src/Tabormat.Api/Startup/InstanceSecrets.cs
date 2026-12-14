using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Serilog;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Startup;

/// <summary>
/// The signing key of the JWT (<c>JwtSettings:SecretKey</c>, compose variable <c>JWT_SECRET</c>) and the key of the passwords of the organizers' mail
/// servers (<c>MailSecrets:Key</c>, <c>MAIL_SECRETS_KEY</c>) of an instance that is not given them: the first start makes them and keeps them in
/// <c>&lt;DataPath&gt;/secrets.json</c> (mode 0600), the next ones read them from there. What the environment sets always wins and is never written to
/// the file.
/// <para>
/// Only outside the local environments (<see cref="StrictConfiguration"/>): Development, E2E and IntegrationTests carry their own throw-away keys, and a
/// blank key there stays a configuration error (a host that wants the mail feature off says so with a blank <c>MailSecrets:Key</c>).
/// </para>
/// <para>
/// The folder is touched only when a value is missing. A key that cannot be saved stops the start: a mail key that is lost with the next restart would make
/// every stored password unreadable, so an instance without a writable folder must be given the keys by its environment. A file that cannot be read is an
/// error too and is never replaced: new keys would silently invalidate what the old ones protect.
/// </para>
/// </summary>
public static class InstanceSecrets
{
    public const string FileName = InstanceSecretsFile.FileName;

    private const string JwtKeyName = "JwtSettings:SecretKey";
    private const string MailKeyName = "MailSecrets:Key";

    /// <summary>
    /// The configuration gets the missing values as the last source; nothing is added where the environment already has a value. Returns where the keys
    /// come from: <see cref="InstanceSecretsSource.File"/> only when both are the file's.
    /// </summary>
    public static InstanceSecretsSource Apply(ConfigurationManager configuration, IHostEnvironment environment)
    {
        if (!StrictConfiguration.Applies(environment.EnvironmentName))
        {
            return InstanceSecretsSource.Environment;
        }

        var jwtMissing = string.IsNullOrWhiteSpace(configuration[JwtKeyName]);
        var mailMissing = string.IsNullOrWhiteSpace(configuration[MailKeyName]);
        if (!jwtMissing && !mailMissing)
        {
            return InstanceSecretsSource.Environment;
        }

        var folder = InstanceSettings.ResolveDataPath(configuration[$"{InstanceSettings.SectionName}:{nameof(InstanceSettings.DataPath)}"], environment.ContentRootPath);
        var path = Path.Combine(folder, FileName);
        var stored = Read(path);
        var changed = false;
        var values = new Dictionary<string, string?>();

        if (jwtMissing)
        {
            if (string.IsNullOrWhiteSpace(stored.JwtSecret))
            {
                // 48 random bytes as text: 64 characters, well over the 32 bytes HS256 needs.
                stored.JwtSecret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(48));
                changed = true;
                Log.Information("{Setting} is not set: a new key was made and is kept in {Path}", JwtKeyName, path);
            }

            values[JwtKeyName] = stored.JwtSecret;
        }

        if (mailMissing)
        {
            if (string.IsNullOrWhiteSpace(stored.MailSecretsKey))
            {
                stored.MailSecretsKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                changed = true;
                Log.Information("{Setting} is not set: a new key was made and is kept in {Path}", MailKeyName, path);
            }

            values[MailKeyName] = stored.MailSecretsKey;
        }

        if (changed)
        {
            Write(path, stored);
        }

        configuration.AddInMemoryCollection(values);
        return jwtMissing && mailMissing ? InstanceSecretsSource.File : InstanceSecretsSource.Environment;
    }

    /// <summary>The effective keys of the host and their <paramref name="source"/> (<see cref="IInstanceSecrets"/>), which a backup of the instance carries.</summary>
    public static IServiceCollection AddInstanceSecrets(this IServiceCollection services, InstanceSecretsSource source) =>
        services.AddSingleton<IInstanceSecrets>(sp => new EffectiveSecrets(
            source,
            sp.GetRequiredService<IOptions<JwtSettings>>().Value.SecretKey,
            sp.GetRequiredService<IOptions<MailSecretsSettings>>().Value.Key));

    private static StoredSecrets Read(string path)
    {
        try
        {
            return InstanceSecretsFile.Read(path);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Soubor {path} s tajnými klíči instance nejde přečíst ({ex.GetType().Name}). Nový by zneplatnil, co staré klíče chrání, proto ho aplikace nenahradí. " +
                "Opravte ho nebo obnovte ze zálohy, případně klíče zadejte proměnnými JWT_SECRET a MAIL_SECRETS_KEY.", ex);
        }
    }

    private static void Write(string path, StoredSecrets secrets)
    {
        try
        {
            InstanceSecretsFile.Write(path, secrets);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Vygenerované tajné klíče nejdou uložit do {path} ({ex.GetType().Name}). Klíč, který by zmizel s restartem, by zneplatnil uložená hesla. " +
                "Připojte zapisovatelný svazek na datovou složku (Instance__DataPath, v kontejneru /data) nebo zadejte JWT_SECRET a MAIL_SECRETS_KEY.", ex);
        }
    }

    private sealed class EffectiveSecrets(InstanceSecretsSource source, string? jwtSecret, string? mailSecretsKey) : IInstanceSecrets
    {
        public InstanceSecretsSource Source => source;

        public string? JwtSecret { get; } = string.IsNullOrWhiteSpace(jwtSecret) ? null : jwtSecret;

        public string? MailSecretsKey { get; } = string.IsNullOrWhiteSpace(mailSecretsKey) ? null : mailSecretsKey;
    }
}
