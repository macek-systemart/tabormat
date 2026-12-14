using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// A change that an AI assistant proposes and a person has not decided yet (D-108, D-123, B-413): a text that parents or the public read (the description of an event, a template, the
/// signature, the information for parents), a value of a free range (a price, a capacity, a date, the next number of an invoice) or a payment. The tools <c>propose_…</c> and
/// <c>draft_bulk_email</c> save one of these and <b>change nothing</b>; the change is made only when the user clicks "Použít" in the app (a JWT of the user, the same service and the same
/// validation as the REST call), so nothing an assistant wrote reaches a parent or the public until a person does a step in the app, in any sequence of calls (D-120, fourth correction round).
/// <para>
/// A proposal is immutable: a new proposal is a new row, and no tool changes one, so the content the person saw is the content "Použít" applies. <see cref="Payload"/> is the <b>delta</b> the
/// assistant asked for (JSON of the fields it sets, never the whole object), laid over the state of the target at the time of the click, so a proposal made before a concurrent edit cannot
/// wipe it. <see cref="TargetFingerprint"/> is a hash of the current values of the fields the delta sets, at the time of the proposal: when it differs at the time of the click, the app says
/// "mezitím změněno" and asks for a new confirmation. A proposal lives <see cref="RetentionDays"/> days; a deleted user takes the proposals along.
/// </para>
/// </summary>
public class McpProposal
{
    public const int KindMaxLength = 60;

    public const int TargetTypeMaxLength = 40;

    public const int FingerprintMaxLength = 64;

    /// <summary>The size of the JSON of a proposal at most, before and after the cleaning of its texts.</summary>
    public const int PayloadMaxLength = 100_000;

    /// <summary>How many proposals a user may have waiting: a flood of them is refused, not queued.</summary>
    public const int MaxPendingPerUser = 50;

    /// <summary>The days a proposal is kept, counted from its making (waiting, used or thrown away alike).</summary>
    public const int RetentionDays = 30;

    public Guid Id { get; set; }

    /// <summary>The user the connection acts for: the one who sees the proposal and decides about it.</summary>
    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>The grant the proposal was made under (no foreign key: a revoked grant is purged earlier than a proposal).</summary>
    public Guid? GrantId { get; set; }

    /// <summary>The name of the connected application as the user saw it when the proposal was made (<see cref="OAuthClient.NameMaxLength"/> characters at most).</summary>
    public string ClientName { get; set; } = string.Empty;

    /// <summary>What the proposal is for, a code of the kinds the server knows (<c>camp_parent_info</c>, <c>camp_update</c>, <c>bulk_email</c>, …).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>What the proposal is about (<c>Camp</c>, <c>Invoice</c>, <c>Organizer</c>, …); null where it is about nothing that exists yet.</summary>
    public string? TargetType { get; set; }

    public Guid? TargetId { get; set; }

    /// <summary>The JSON of what the assistant asked for (the delta over the target), at most <see cref="PayloadMaxLength"/> characters.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>SHA-256 (hex) of the values of the target the proposal sets, as they were when it was made; empty where there is no target.</summary>
    public string TargetFingerprint { get; set; } = string.Empty;

    public McpProposalStatus Status { get; set; } = McpProposalStatus.Pending;

    public DateTime CreatedAt { get; set; }

    /// <summary>When a person used or discarded it.</summary>
    public DateTime? DecidedAt { get; set; }

    /// <summary>
    /// The proposal was applied when it was made, with no click, because the owner of the instance turned on the automatic use of proposals and it had no warning (phase 6,
    /// exception 6). False for one a person used, discarded or that waits.
    /// </summary>
    public bool AppliedAutomatically { get; set; }

    /// <summary>When the user was told by e-mail that a proposal waits (one e-mail covers the proposals of a quarter of an hour); null where none was sent for this one.</summary>
    public DateTime? NotifiedAt { get; set; }
}
