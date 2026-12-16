namespace Tabormat.Application.Settings;

/// <summary>
/// The public demo of Tabormat (section <c>Demo</c>, environment variable <c>Demo__Enabled</c>). A demo instance holds only the fictional accounts of
/// <see cref="Demo.DemoAccounts"/> and the trial organizations of its visitors, publishes the sign-in of the former on the login page, keeps the AI assistant
/// (MCP) off and refuses what would send anything out of the server or change an account (<c>[DemoBlocked]</c>). Never on an instance with real data.
/// </summary>
public class DemoSettings
{
    public const string SectionName = "Demo";

    /// <summary>Whether this instance is the public demo; default false.</summary>
    public bool Enabled { get; set; }

    /// <summary>How many trial organizations (<see cref="Demo.DemoTrial"/>) the demo holds until the nightly reset deletes them.</summary>
    public int MaxTrialOrganizers { get; set; } = 50;

    /// <summary>How many trial organizations one network of visitors makes in an hour.</summary>
    public int TrialOrganizersPerHour { get; set; } = 5;
}
