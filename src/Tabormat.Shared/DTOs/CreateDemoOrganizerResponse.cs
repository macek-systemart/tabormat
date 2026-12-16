namespace Tabormat.Shared.DTOs;

/// <summary>The trial organization of a visitor of the public demo: its organizer is signed in, and the visitor can come back with the e-mail and the password until the nightly reset.</summary>
public class CreateDemoOrganizerResponse
{
    /// <summary>The signed-in organizer, the same answer as a login; its <see cref="LoginResponse.Email"/> is the account to come back with.</summary>
    public LoginResponse Session { get; set; } = new();

    /// <summary>The random password of the organizer and of <see cref="ParentEmail"/>; said only here, the server keeps its hash.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>A parent of the trial organization, to see it with the eyes of a parent.</summary>
    public string ParentEmail { get; set; } = string.Empty;

    /// <summary>The event with the open registration: nobody but who has its link finds it.</summary>
    public Guid CampId { get; set; }

    public string CampName { get; set; } = string.Empty;
}
