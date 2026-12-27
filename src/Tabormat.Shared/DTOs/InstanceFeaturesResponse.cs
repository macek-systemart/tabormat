namespace Tabormat.Shared.DTOs;

/// <summary>
/// What this instance offers, read before sign-in (<c>GET api/system/features</c>): whether an AI application can be connected (MCP), whether it then reads every value, whether parents can sign in with Google or a passkey and, on the public
/// demo, the accounts to sign in with. Nothing in it is about a user or an organization.
/// </summary>
public class InstanceFeaturesResponse
{
    /// <summary>Whether the MCP server is on (the operator has not turned it off and the instance is not a demo).</summary>
    public bool McpAvailable { get; set; }

    /// <summary>
    /// Whether the organizer gave connected AI applications access to every value (birth numbers, health data, files): the page of the consent says it to a parent before he connects his own.
    /// </summary>
    public bool AiReadsAllData { get; set; }

    /// <summary>Whether parents can sign in and sign up with Google: the owner set it up, the instance can read its secret and it is not the public demo.</summary>
    public bool GoogleSignIn { get; set; }

    /// <summary>Whether parents can sign in with a passkey (and add one to the account): on every instance but the public demo, nothing to set up.</summary>
    public bool Passkeys { get; set; }

    public bool RegistrationNoticeRequired { get; set; }

    /// <summary>The public demo, or null on every other instance.</summary>
    public DemoInfoResponse? Demo { get; set; }
}
