using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IAuthService
{
    /// <summary>
    /// Registrace s ověřením e-mailu (D-059): pro nový i existující e-mail stejná odpověď 202 a jeden e-mail. Nový účet
    /// (a neověřený účet, jehož registraci nová nahradí) dostane kód, existující ověřený účet upozornění „Už máte účet“.
    /// Odmítne jen to, co se pozná z požadavku samotného (400), dřív než se hledá účet.
    /// </summary>
    Task<(MessageResponse? Response, string? Error, int StatusCode)> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ověří e-mail kódem z registrace spolu s heslem registrace a přihlásí (stejná odpověď jako přihlášení). Kód prokáže
    /// schránku, heslo, že registrace patří tomu, kdo ověřuje. Špatný kód nebo heslo (jedna hláška), prošlý nebo
    /// vyčerpaný kód → 400 s českou hláškou; neznámý e-mail a už ověřený účet odpoví jako špatný kód.
    /// </summary>
    Task<(LoginResponse? Response, string? Error, int StatusCode)> VerifyEmailAsync(
        VerifyEmailRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>„Poslat nový kód“: neověřenému účtu pošle nový kód (v limitu za hodinu); odpověď 202 je pro každý e-mail stejná.</summary>
    Task<(MessageResponse? Response, string? Error, int StatusCode)> ResendVerificationCodeAsync(
        ResendVerificationCodeRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts the session of an account that was just created already verified (the first-run setup): the same answer as a login, the refresh token is
    /// added to the context and saved by the caller with the rest of its change. Not a way to sign in: the caller has proven who the user is.
    /// </summary>
    Task<LoginResponse> StartSessionAsync(Domain.Entities.User user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Přihlášení. Neověřený účet se správným heslem dostane 403 s nabídkou kódu (D-059: prozradí účet jen tomu, kdo zná
    /// heslo); špatné heslo i neznámý e-mail 401.
    /// </summary>
    /// <param name="clientNetwork">Síť klienta (<see cref="Services.ClientNetwork.PartitionKey"/>) pro ochranu přihlášení (<see cref="Services.LoginLockout"/>).</param>
    Task<(LoginResponse? Response, string? Error, int StatusCode)> LoginAsync(
        LoginRequest request,
        string clientNetwork,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Zpracuje uloženou žádost o reset hesla (volá ji zpracování na pozadí, ne endpoint): pro existující účet
    /// zneplatní dřívější tokeny, vytvoří nový a zařadí e-mail s odkazem; pro neexistující e-mail neudělá nic.
    /// </summary>
    Task ForgotPasswordAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Nastaví nové heslo podle tokenu z e-mailu, smaže počítadla neúspěšných přihlášení e-mailu a síť klienta vyjme
    /// na čas ze stropu účtu (<see cref="Services.LoginLockout"/>). Klíče REST API neruší, odpověď říká, kolik jich dál platí.
    /// </summary>
    /// <param name="clientNetwork">Síť klienta (<see cref="Services.ClientNetwork.PartitionKey"/>), ze které reset proběhl.</param>
    Task<(ResetPasswordResponse? Response, string? Error, int StatusCode)> ResetPasswordAsync(
        ResetPasswordRequest request,
        string clientNetwork,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether a reset with this e-mailed token would be accepted (B-030: the reset page checks the link when it opens).
    /// It only reads: the token stays usable. An unknown, used or expired token and a deleted account are all just
    /// <c>false</c>, so the answer does not tell why.
    /// </summary>
    Task<bool> IsPasswordResetTokenValidAsync(string? token, CancellationToken cancellationToken = default);

    Task<(CurrentUserResponse? Response, string? Error, int StatusCode)> GetCurrentUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<(LoginResponse? Response, string? Error, int StatusCode)> RefreshTokenAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> RevokeTokenAsync(
        RevokeTokenRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Změní heslo, odvolá všechny refresh tokeny uživatele a volajícímu vydá nový pár tokenů (jeho session
    /// pokračuje, ostatní sessions končí). Aktuální heslo se ověřuje přes <see cref="IPasswordConfirmationService"/>
    /// (počítadla jako u přihlášení): zamčená síť nebo vyčerpaný strop účtu → 429, nesprávné heslo → 400. Klíče REST API
    /// neruší, odpověď říká, kolik jich dál platí.
    /// </summary>
    Task<(ChangePasswordResponse? Response, string? Error, int StatusCode)> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        string clientNetwork,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// První heslo účtu založeného přes Google (<c>HasPassword</c> false): chce čerstvé přihlášení (<see cref="Security.RecentSignIn"/>, jinak 403), účet
    /// s heslem dostane 409. Jako změna hesla odvolá všechny refresh tokeny a volajícímu vydá nový pár.
    /// </summary>
    Task<(ChangePasswordResponse? Response, string? Error, int StatusCode)> SetPasswordAsync(
        Guid userId,
        SetPasswordRequest request,
        DateTime? authenticatedAt,
        CancellationToken cancellationToken = default);
}
