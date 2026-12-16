using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>The accounts the public demo publishes (<c>DemoAccounts</c> of the API): an organizer and two parents with one password.</summary>
public static class DemoTestAccounts
{
    public const string Organizer = "poradatel@tabormat.test";
    public const string PaidParent = "rodic1@tabormat.test";
    public const string ParentToComplete = "rodic4@tabormat.test";
    public const string Password = "tabormat-demo";

    public static DemoInfoResponse Info() => new()
    {
        Accounts =
        [
            new DemoAccountResponse { Label = "Pořadatel (Táborníci z Vysočiny)", Role = UserRole.Organizer, Email = Organizer, Password = Password },
            new DemoAccountResponse { Label = "Rodič se schválenou a zaplacenou přihláškou", Role = UserRole.Parent, Email = PaidParent, Password = Password },
            new DemoAccountResponse { Label = "Rodič s přihláškou k doplnění", Role = UserRole.Parent, Email = ParentToComplete, Password = Password },
        ],
    };
}
