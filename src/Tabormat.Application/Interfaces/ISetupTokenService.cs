namespace Tabormat.Application.Interfaces;

/// <summary>
/// The setup token that opens the first-run setup: it proves that whoever uses <c>/setup</c> on a public address is the one who installed the
/// instance (the operator reads it from the environment, the log or the data folder).
/// </summary>
public interface ISetupTokenService
{
    /// <summary>Whether <paramref name="candidate"/> is the token. Compared in constant time; false for a missing one and while the instance has no token.</summary>
    bool Matches(string? candidate);

    /// <summary>
    /// A keyed hash of <paramref name="data"/> that only this token (so only this setup) can produce: the code of the wizard is bound to the token and the
    /// e-mail with it without the token being kept. Null while the instance has no token.
    /// </summary>
    byte[]? Sign(string data);

    /// <summary>The setup is over: the token stops working and its file is deleted.</summary>
    void Retire();
}
