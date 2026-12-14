namespace Tabormat.Application.Interfaces;

/// <summary>
/// A new account got an e-mail that a concurrent registration stored first: the unique e-mail index refused the insert
/// (D-044). The registration answers the same as for any other e-mail (D-059), so the loser does not surface an error.
/// </summary>
public sealed class DuplicateAccountEmailException : Exception
{
    public DuplicateAccountEmailException(Exception innerException)
        : base("E-mail mezitím zaregistroval souběžný požadavek.", innerException)
    {
    }
}
