namespace Tabormat.Application.Interfaces;

public interface IPasswordHasher
{
    /// <summary>
    /// Hashes a plain-text password.
    /// </summary>
    /// <param name="password">The plain-text password to hash.</param>
    /// <returns>The hashed password.</returns>
    string HashPassword(string password);

    /// <summary>
    /// Verifies a plain-text password against a hashed password.
    /// </summary>
    /// <param name="password">The plain-text password to verify.</param>
    /// <param name="hashedPassword">The hashed password to verify against.</param>
    /// <returns>True if the password matches, false otherwise.</returns>
    bool VerifyPassword(string password, string hashedPassword);

    /// <summary>
    /// Provede stejně drahé ověření jako <see cref="VerifyPassword"/> proti hashi skutečného účtu, výsledek zahodí.
    /// Volá se, když účet neexistuje nebo pokus nedostal rezervaci (zamčená síť, strop účtu, LoginLockout), aby doba
    /// odpovědi neprozradila existenci účtu ani zámek. Rezervace pokusu proběhne stejně pro existující i neexistující
    /// e-mail, takže obě cesty dělají stejné příkazy do DB a jedno ověření BCryptem; nikde se nečeká.
    /// </summary>
    /// <param name="password">The plain-text password from the request.</param>
    void VerifyAgainstDummyHash(string password);

    /// <summary>
    /// Validates that a password meets the minimum requirements.
    /// </summary>
    /// <param name="password">The password to validate.</param>
    /// <returns>True if the password meets requirements, false otherwise.</returns>
    bool ValidatePasswordRequirements(string password);
}
