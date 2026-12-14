namespace Tabormat.Application.Settings;

/// <summary>
/// The public demo of Tabormat (section <c>Demo</c>, environment variable <c>Demo__Enabled</c>). A demo instance holds only the fictional accounts of
/// <see cref="Demo.DemoAccounts"/>, publishes their sign-in on the login page, keeps the AI assistant (MCP) off and refuses what would send anything out
/// of the server or change an account (<c>[DemoBlocked]</c>). Never on an instance with real data.
/// </summary>
public class DemoSettings
{
    public const string SectionName = "Demo";

    /// <summary>Whether this instance is the public demo; default false.</summary>
    public bool Enabled { get; set; }
}
