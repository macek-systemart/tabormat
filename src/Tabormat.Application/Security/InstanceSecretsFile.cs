using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tabormat.Application.Security;

/// <summary>
/// The file <c>&lt;DataPath&gt;/secrets.json</c> with the keys of the instance: the signing key of the JWT (<c>JwtSettings:SecretKey</c>) and the key of
/// the passwords of the organizers' mail servers (<c>MailSecrets:Key</c>). The first start writes the keys it made into it, a backup carries the effective
/// keys in the same format and a restore writes them back, so the restored instance reads the stored mail passwords again. The file is written readable by
/// its owner only (<see cref="PrivateFile"/>).
/// </summary>
public static class InstanceSecretsFile
{
    public const string FileName = "secrets.json";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The keys of the file at <paramref name="path"/>; an empty set when there is no file.</summary>
    /// <exception cref="JsonException">The file is not the JSON of <see cref="StoredSecrets"/>.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is not readable by this user.</exception>
    public static StoredSecrets Read(string path) => File.Exists(path) ? Parse(File.ReadAllText(path)) : new StoredSecrets();

    /// <exception cref="JsonException">The text is not the JSON of <see cref="StoredSecrets"/>.</exception>
    public static StoredSecrets Parse(string json) =>
        JsonSerializer.Deserialize<StoredSecrets>(json) ?? throw new JsonException("The file is empty.");

    public static string Serialize(StoredSecrets secrets) => JsonSerializer.Serialize(secrets, WriteOptions);

    /// <summary>Writes the keys readable by the owner only; a key that is null is left out.</summary>
    /// <exception cref="IOException">The folder or the file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder or the file is not writable by this user.</exception>
    public static void Write(string path, StoredSecrets secrets) => PrivateFile.WriteAllText(path, Serialize(secrets));
}

/// <summary>The keys in <c>secrets.json</c>; the names of the properties are the format of the file.</summary>
public sealed class StoredSecrets
{
    public string? JwtSecret { get; set; }

    public string? MailSecretsKey { get; set; }
}
