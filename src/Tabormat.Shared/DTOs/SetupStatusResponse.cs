namespace Tabormat.Shared.DTOs;

/// <summary>
/// Whether the first-run setup of the instance is open. It says nothing else about the instance: the login page and the home page show the link
/// to the setup when it is open, and the setup page tells a closed instance from an open one.
/// </summary>
public class SetupStatusResponse
{
    public bool Available { get; set; }
}
