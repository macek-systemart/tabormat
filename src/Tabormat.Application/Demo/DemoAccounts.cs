using Tabormat.Shared.Enums;

namespace Tabormat.Application.Demo;

/// <summary>One account of the demo as the login page offers it: who it is, its role and its sign-in.</summary>
public sealed record DemoAccount(string Label, UserRole Role, string Email);

/// <summary>
/// The fictional accounts of the public demo. Every account of a demo is in <see cref="Domain"/> (a reserved domain, RFC 2606 <c>.test</c>), so an account
/// outside it means real data; all of them share <see cref="Password"/>, which the login page of the demo publishes. Nothing here is a secret.
/// </summary>
public static class DemoAccounts
{
    public const string Domain = "tabormat.test";

    public const string Password = "tabormat-demo";

    public static readonly IReadOnlyList<DemoAccount> Accounts =
    [
        new("Pořadatel (Táborníci z Vysočiny)", UserRole.Organizer, $"poradatel@{Domain}"),
        new("Rodič se schválenou a zaplacenou přihláškou", UserRole.Parent, $"rodic1@{Domain}"),
        new("Rodič s přihláškou k doplnění", UserRole.Parent, $"rodic4@{Domain}"),
    ];

    /// <summary>Whether <paramref name="email"/> is an address of the demo domain (any local part, the case of the address ignored).</summary>
    public static bool IsDemoEmail(string? email) =>
        email is not null && email.EndsWith("@" + Domain, StringComparison.OrdinalIgnoreCase);
}
