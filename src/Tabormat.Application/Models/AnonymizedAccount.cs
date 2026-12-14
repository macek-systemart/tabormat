namespace Tabormat.Application.Models;

/// <summary>Jak vypadá smazaný (anonymizovaný) účet. Doména <c>.invalid</c> je rezervovaná (RFC 2606) — nedoručitelná.</summary>
public static class AnonymizedAccount
{
    public const string EmailDomain = "deleted.tabormat.invalid";

    public const string PlaceholderName = "Smazáno";

    public static string EmailFor(Guid userId) => $"deleted-{userId:N}@{EmailDomain}";

    /// <summary>Adresa smazaného účtu (nebo jiná na rezervované doméně .invalid) — e-mail na ni nemá smysl posílat.</summary>
    public static bool IsUndeliverable(string? email) =>
        !string.IsNullOrWhiteSpace(email) &&
        email.Trim().EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
}
