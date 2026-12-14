namespace Tabormat.Application.Services;

/// <summary>
/// Přihlašovací e-mail účtu (D-044): porovnává se bez ohledu na velikost písmen a okrajové mezery, uložený je vždy
/// v normalizované podobě (<see cref="Normalize"/>). Jiný zápis téže adresy je tentýž účet.
/// </summary>
public static class AccountEmail
{
    public static string Normalize(string email) => email.Trim().ToLowerInvariant();
}
