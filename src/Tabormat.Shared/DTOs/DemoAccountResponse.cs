using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>One fictional account of the public demo: who it is (<see cref="Label"/>), its role and its sign-in, which the demo publishes on purpose.</summary>
public class DemoAccountResponse
{
    public string Label { get; set; } = string.Empty;

    public UserRole Role { get; set; }

    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}
