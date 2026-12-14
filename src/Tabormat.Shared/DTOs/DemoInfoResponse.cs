namespace Tabormat.Shared.DTOs;

/// <summary>The public demo as the login page shows it: the fictional accounts and their published password.</summary>
public class DemoInfoResponse
{
    public List<DemoAccountResponse> Accounts { get; set; } = [];
}
