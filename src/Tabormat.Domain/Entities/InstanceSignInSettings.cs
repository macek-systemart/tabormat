namespace Tabormat.Domain.Entities;

/// <summary>
/// How parents sign in to the instance besides the e-mail and the password, as its owner sets it (the page "Přihlášení rodičů"): the OAuth client of
/// the organization's own Google project. One row (<see cref="SingleId"/>) for the whole instance. The sign-in with Google is on only with both values; the
/// client secret is kept as the text of <c>ISecretProtector</c> (the key of <c>MailSecrets</c>), never in plain text and never sent back by the API.
/// </summary>
public class InstanceSignInSettings
{
    /// <summary>The id of the one row; the database refuses any other.</summary>
    public const int SingleId = 1;

    public const int ClientIdMaxLength = 200;

    public int Id { get; set; } = SingleId;

    /// <summary>The client ID of the Google project (<c>….apps.googleusercontent.com</c>); null = not set.</summary>
    public string? GoogleClientId { get; set; }

    /// <summary>The client secret as <c>SecretProtector.Encrypt</c> wrote it; null = not set.</summary>
    public string? GoogleClientSecretCipher { get; set; }

    public DateTime UpdatedAt { get; set; }
}
