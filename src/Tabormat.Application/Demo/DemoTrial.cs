namespace Tabormat.Application.Demo;

/// <summary>
/// The addresses of a trial organization of the demo (the organization a visitor makes for himself, gone with the nightly reset). All its accounts carry
/// one random name: the organizer is <c>zkouska-{name}@tabormat.test</c>, its parents <c>zkouska-{name}-rodic1@tabormat.test</c>, so an account tells which
/// organization it belongs to and none of them is an account of the sample organization.
/// </summary>
public static class DemoTrial
{
    public const string Prefix = "zkouska-";

    private const char Separator = '-';

    /// <summary>What stands before the address of a parent or a guardian of the trial organization <paramref name="name"/> (the name has no separator in it).</summary>
    public static string MailPrefix(string name) => $"{Prefix}{name}{Separator}";

    public static string OrganizerEmail(string name) => $"{Prefix}{name}@{DemoAccounts.Domain}";

    /// <summary>The organizer of the trial organization the account <paramref name="email"/> belongs to (the organizer's own address too); null for any other account.</summary>
    public static string? OrganizerEmailOf(string? email)
    {
        if (!DemoAccounts.IsDemoEmail(email) || !email!.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var name = email[Prefix.Length..email.LastIndexOf('@')].Split(Separator)[0];
        return name.Length == 0 ? null : OrganizerEmail(name.ToLowerInvariant());
    }
}
