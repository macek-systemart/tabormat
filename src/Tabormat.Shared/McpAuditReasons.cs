namespace Tabormat.Shared;

/// <summary>
/// The reasons an audit entry of an AI call carries (<c>McpAuditEntry.Reason</c>, D-120): why a call was refused before it ran, or what a call that succeeded was instead of
/// what was asked. One list for the backend that writes them and the tab of the AI assistant that words them, so a reason cannot be added on one side only (a test walks
/// <see cref="All"/> against the wording of the page).
/// </summary>
public static class McpAuditReasons
{
    // --- refused before the tool ran (outcome Rejected) -----------------------------------------------------------------------------

    /// <summary>The connection only reads and the tool writes.</summary>
    public const string Scope = "scope";

    /// <summary>The role of the account does not have the tool.</summary>
    public const string Role = "role";

    /// <summary>The connection ended while the call was on its way.</summary>
    public const string NoGrant = "no_grant";

    /// <summary>The write budget of the connection for this minute is used up.</summary>
    public const string Budget = "budget";

    /// <summary>The e-mails the tools of the user may cause in an hour would be exceeded.</summary>
    public const string EmailBudget = "email_budget";

    /// <summary>One call may not touch that many things.</summary>
    public const string BulkCap = "bulk_cap";

    /// <summary>A bulk call without a single thing to act on.</summary>
    public const string EmptyList = "empty_list";

    /// <summary>A text holds a birth number, which only the application takes (R6).</summary>
    public const string BirthNumber = "birth_number";

    /// <summary>A text holds a bank account or an IBAN that is not the organizer's (R3).</summary>
    public const string ForeignAccount = "foreign_account";

    /// <summary>A text holds a link or an address of another site than the organizer's or the platform's (R3).</summary>
    public const string ForeignLink = "foreign_link";

    /// <summary>A text holds a character the reader does not see (a direction mark, a zero-width character, a variation selector), which a text of an assistant may not hold (D-120, third correction round).</summary>
    public const string HiddenCharacter = "hidden_character";

    /// <summary>The call would approve a document, which only a person who has seen it may do (R2).</summary>
    public const string ApprovalForbidden = "approval_forbidden";

    /// <summary>The call would put an attachment of a sender who is not the verified parent or guardian of the application in front of the family: only a person does that, in the app (D-120, fourth correction round).</summary>
    public const string ForeignSender = "foreign_sender";

    /// <summary>A bulk action without the token of a preview, or with one that is not valid (R4).</summary>
    public const string PreviewRequired = "preview_required";

    /// <summary>A bulk action whose state changed since its preview (R4).</summary>
    public const string PreviewChanged = "preview_changed";

    /// <summary>A bulk action with the token of a preview that was already used: one preview is one real call (S6).</summary>
    public const string PreviewUsed = "preview_used";

    /// <summary>A tool that writes and that the list of the tools of the server does not know, so the texts of its call cannot be judged: not run (fail closed).</summary>
    public const string UnknownTool = "unknown_tool";

    /// <summary>The owner of the instance turned the tool off on the page "AI asistent → Nástroje".</summary>
    public const string ToolDisabled = "tool_disabled";

    // --- what a call that succeeded was (outcome Ok) -----------------------------------------------------------------------------------

    /// <summary>A preview: nothing was changed.</summary>
    public const string DryRun = "dry_run";

    /// <summary>A reply saved as a draft: the one thing the reply tool does, since a text an assistant wrote reaches a parent only through a click of a person (D-120).</summary>
    public const string Draft = "draft";

    /// <summary>A proposal saved for the user to use or throw away (D-123): the change itself is made only by a click of a person in the app.</summary>
    public const string Proposal = "proposal";

    /// <summary>A proposal applied at once, with no click: the owner turned the automatic use of proposals on and the proposal had no warning (exception 6 of phase 6).</summary>
    public const string AutoApplied = "auto_applied";

    /// <summary>The reasons of a call that was refused (outcome Rejected): each has a sentence on the tab of the AI assistant.</summary>
    public static IReadOnlyList<string> Refused { get; } =
    [
        Scope, Role, NoGrant, Budget, EmailBudget, BulkCap, EmptyList, BirthNumber, ForeignAccount, ForeignLink, HiddenCharacter, ApprovalForbidden, ForeignSender, PreviewRequired, PreviewChanged, PreviewUsed,
        UnknownTool, ToolDisabled,
    ];

    /// <summary>The reasons that say what a call that succeeded was (outcome Ok): each has a sentence on the tab of the AI assistant.</summary>
    public static IReadOnlyList<string> Done { get; } = [DryRun, Draft, Proposal, AutoApplied];

    /// <summary>Every reason, so that a test can hold the wording of the page to the list.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Refused, .. Done];
}
