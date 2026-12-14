using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Tabormat.Api.Mcp.Proposals.Kinds;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Proposals;

/// <summary>What became of a saved proposal: used at once (the automatic use of proposals, exception 6 of phase 6) or waiting, and then why it was not used at once.</summary>
public sealed record ProposeOutcome(McpProposal Proposal, bool Applied, string? Link, IReadOnlyList<string> PendingReasons);

/// <summary>
/// The proposals of AI assistants (D-123, B-413): a tool of the MCP server saves one with <see cref="ProposeAsync"/> and <b>changes nothing</b>; the user reads it in the app and uses it with
/// <see cref="ApplyAsync"/> (a JWT of the user, the service and the validation of the REST call) or throws it away with <see cref="DiscardAsync"/>. Nothing an assistant wrote reaches a parent
/// or the public before that step, in any sequence of calls (D-120, fourth correction round, and D-121 for numbers and dates). A proposal is immutable and holds only the <b>delta</b>; the delta is
/// laid over the state of the target at the time of the click, and the hash of the values it replaces says whether the target changed since.
/// <para>
/// The one exception is the choice of the owner of the instance "Návrhy AI použít automaticky" (off by default): then a proposal is used at once, as the user would use it, when its kind may be
/// (<see cref="IMcpProposalKind.AutoApplicable"/>: never money, invoices, the draft of a message, a new event, the date of a document, the profile of the organization or the questions and
/// required documents of the application), it sets only texts
/// (<see cref="McpProposalField.IsAutoApplicable"/>: exception 6 lifts the rule of the texts, numbers and dates stay with D-121), it empties nothing, the guard of the texts warns of nothing and
/// the target did not change.
/// Any of these failing, the proposal waits as it would without the choice, and the result says why.
/// </para>
/// </summary>
public sealed partial class McpProposalService(
    IEnumerable<IMcpProposalKind> kinds, IMcpProposalRepository proposals, IMcpProposalNotificationService notifier, McpProposalTextChecker checker,
    McpTextAllowanceProvider allowances, TimeProvider time, ILogger<McpProposalService> logger)
{
    public const string NotFoundText = "Návrh nenalezen.";
    public const string DecidedText = "Návrh už je rozhodnutý (použitý nebo zahozený).";
    public const string ChangedText = "Od návrhu se změnilo to, čeho se týká. Prohlédněte si rozdíl a potvrďte, že ho chcete použít i tak.";
    public const string TooManyText = "Čeká příliš mnoho návrhů (nejvýše 50). Pořadatel je nejdřív použije nebo zahodí.";
    public const string TooLongText = "Návrh je příliš dlouhý.";
    public const string EmptyText = "Návrh nic nenastavuje: pošlete aspoň jednu hodnotu.";
    public const string UnknownVariable = "unknown_variable";
    public const string HtmlInTextMode = "html_in_text_mode";

    // Why a proposal was not used at once with the automatic use on (besides the codes of the warnings of the texts).
    public const string ManualKind = "manual_kind";
    public const string ManualField = "manual_field";
    public const string ClearsValue = "clears_value";
    public const string ChangedSinceProposal = "changed_since_proposal";
    public const string ApplyFailed = "apply_failed";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex(@"<\s*/?\s*[a-zA-Z][^>]*>", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex HtmlTag();

    private readonly Dictionary<string, IMcpProposalKind> _kinds = kinds.ToDictionary(k => k.Kind, StringComparer.Ordinal);

    public IMcpProposalKind? KindOf(string kind) => _kinds.GetValueOrDefault(kind);

    // ---- the assistant: saves a proposal -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Saves a proposal of kind <paramref name="kindCode"/> for <paramref name="targetId"/>: the target is read as the caller (so a target of another user is a 404 and its existence is not
    /// told), the delta is checked against the fields of the kind and the request of the REST call (the assistant learns at once what is wrong), and only then stored. Nothing is changed,
    /// unless <paramref name="autoApply"/> (the choice of the owner of the instance) and the proposal passes every condition of the automatic use: then it is used as the user would use it
    /// and nobody is notified, because there is nothing to decide.
    /// </summary>
    public async Task<(ProposeOutcome? Outcome, string? Error, int StatusCode)> ProposeAsync(
        McpCaller caller, string clientName, string kindCode, Guid? targetId, JsonObject delta, bool autoApply = false, CancellationToken cancellationToken = default)
    {
        if (!_kinds.TryGetValue(kindCode, out var kind))
        {
            return (null, "Neznámý druh návrhu.", 400);
        }

        if (delta.Count == 0)
        {
            return (null, EmptyText, 400);
        }

        var names = kind.Fields.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var normalized = new JsonObject();
        foreach (var (name, value) in delta)
        {
            if (!names.TryGetValue(name, out var field))
            {
                return (null, $"Pole „{name}“ návrh tohoto druhu nenastavuje.", 400);
            }

            normalized[field.Name] = value?.DeepClone();
        }

        var payload = normalized.ToJsonString(Json);
        if (payload.Length > McpProposal.PayloadMaxLength)
        {
            return (null, TooLongText, 400);
        }

        if (await proposals.CountPendingAsync(caller.UserId, cancellationToken) >= McpProposal.MaxPendingPerUser)
        {
            return (null, TooManyText, 429);
        }

        var callerOf = new Caller(caller.UserId, caller.IsAdmin);
        var (state, error, status) = await kind.LoadAsync(targetId, normalized, callerOf, cancellationToken);
        if (state is null)
        {
            return (null, error, status);
        }

        var merged = Overlay(state.Values, normalized);
        if (kind.Validate(merged) is { } invalid)
        {
            return (null, invalid, 400);
        }

        var proposal = new McpProposal
        {
            Id = Guid.NewGuid(),
            UserId = caller.UserId,
            GrantId = caller.GrantId,
            ClientName = clientName,
            Kind = kind.Kind,
            TargetType = kind.TargetType,
            TargetId = targetId,
            Payload = payload,
            TargetFingerprint = Fingerprint(state.Values, normalized),
            Status = McpProposalStatus.Pending,
            CreatedAt = time.GetUtcNow().UtcDateTime,
        };
        await proposals.AddAsync(proposal, cancellationToken);

        IReadOnlyList<string> pendingReasons = [];
        if (autoApply)
        {
            pendingReasons = await AutoApplyBlockersAsync(kind, proposal, normalized, callerOf, cancellationToken);
            if (pendingReasons.Count == 0)
            {
                var (applied, applyError) = await AutoApplyAsync(proposal, caller, cancellationToken);
                if (applied is not null)
                {
                    return (new ProposeOutcome(proposal, true, applied.Link, []), null, 200);
                }

                logger.LogWarning("An AI proposal {ProposalId} of kind {Kind} was not used automatically: {Error}. It waits for the user.", proposal.Id, kind.Kind, applyError);
                pendingReasons = [ApplyFailed];
            }
        }

        // A courtesy that must not fail the call: the proposal is saved, the user finds it in the app either way.
        try
        {
            await notifier.NotifyAsync(proposal, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The notification of a proposal of an AI assistant failed; the proposal is saved.");
        }

        return (new ProposeOutcome(proposal, false, kind.LinkOf(targetId, null), pendingReasons), null, 200);
    }

    /// <summary>
    /// Why the proposal just saved may not be used at once, or nothing when it may: a kind a person always decides, a field that is no text (money, a number, a date, a switch, a fixed choice),
    /// a value it empties (a <c>clear</c>), a warning of the guard of the texts (any, as the user would see it in the app, with the strings inside lists too) and a target that changed since. The rule
    /// is "any warning", not a list of chosen ones (risk 2 of the plan of phase 6).
    /// </summary>
    private async Task<IReadOnlyList<string>> AutoApplyBlockersAsync(IMcpProposalKind kind, McpProposal proposal, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        if (!kind.AutoApplicable)
        {
            return [ManualKind];
        }

        var reasons = new List<string>();
        var fields = kind.Fields.ToDictionary(field => field.Name, StringComparer.Ordinal);
        if (delta.Any(pair => fields[pair.Key] is { IsSelector: false, IsAutoApplicable: false }))
        {
            reasons.Add(ManualField);
        }

        if (HasNull(delta))
        {
            reasons.Add(ClearsValue);
        }

        var view = await ViewAsync(proposal, caller, await AllowanceAsync(caller.UserId, caller.IsAdmin, cancellationToken), cancellationToken);
        if (view.ChangedSinceProposal)
        {
            reasons.Add(ChangedSinceProposal);
        }

        reasons.AddRange(view.Warnings.Select(warning => warning.Code).Distinct(StringComparer.Ordinal));
        return reasons;
    }

    private static bool HasNull(JsonNode? node) => node switch
    {
        null => true,
        JsonObject values => values.Any(pair => HasNull(pair.Value)),
        JsonArray items => items.Any(HasNull),
        _ => false,
    };

    /// <summary>Uses the proposal just saved as its author would click it; a refusal or a failure of the service leaves it waiting (released) and is only logged, never an error of the tool.</summary>
    private async Task<(ApplyMcpProposalResponse? Applied, string? Error)> AutoApplyAsync(McpProposal proposal, McpCaller caller, CancellationToken cancellationToken)
    {
        try
        {
            var (applied, error, _) = await ApplyCoreAsync(proposal.Id, caller.UserId, caller.IsAdmin, confirmChanged: false, automatic: true, cancellationToken);
            return (applied, error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The automatic use of an AI proposal {ProposalId} failed; it waits for the user.", proposal.Id);
            return (null, ex.GetType().Name);
        }
    }

    // ---- the user: reads, uses, throws away -----------------------------------------------------------------------------------------------

    public async Task<List<McpProposalResponse>> ListAsync(
        Guid userId, bool isAdmin, McpProposalStatus? status, string? kind, Guid? targetId, CancellationToken cancellationToken = default)
    {
        var rows = await proposals.ListOwnAsync(userId, status, kind, targetId, 100, cancellationToken);
        var result = new List<McpProposalResponse>(rows.Count);
        var allowance = await AllowanceAsync(userId, isAdmin, cancellationToken);
        foreach (var row in rows)
        {
            result.Add(await ViewAsync(row, new Caller(userId, isAdmin), allowance, cancellationToken));
        }

        return result;
    }

    public async Task<(McpProposalResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid id, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var row = await proposals.GetOwnAsync(id, userId, cancellationToken);
        if (row is null)
        {
            return (null, NotFoundText, 404);
        }

        return (await ViewAsync(row, new Caller(userId, isAdmin), await AllowanceAsync(userId, isAdmin, cancellationToken), cancellationToken), null, 200);
    }

    /// <summary>
    /// Uses a proposal: the change is made by the service of the REST call as the user. The proposal is taken atomically first (two clicks make one change), a target that changed since the
    /// proposal needs the confirmation of the user, and a change the service refuses leaves the proposal waiting.
    /// </summary>
    public Task<(ApplyMcpProposalResponse? Response, string? Error, int StatusCode)> ApplyAsync(
        Guid id, Guid userId, bool isAdmin, bool confirmChanged, CancellationToken cancellationToken = default) =>
        ApplyCoreAsync(id, userId, isAdmin, confirmChanged, automatic: false, cancellationToken);

    /// <summary>The use of a proposal by the click of the user or, with <paramref name="automatic"/>, by the automatic use of proposals (marked on the proposal).</summary>
    private async Task<(ApplyMcpProposalResponse? Response, string? Error, int StatusCode)> ApplyCoreAsync(
        Guid id, Guid userId, bool isAdmin, bool confirmChanged, bool automatic, CancellationToken cancellationToken)
    {
        var row = await proposals.GetOwnAsync(id, userId, cancellationToken);
        if (row is null)
        {
            return (null, NotFoundText, 404);
        }

        if (row.Status != McpProposalStatus.Pending)
        {
            return (null, DecidedText, 409);
        }

        if (!_kinds.TryGetValue(row.Kind, out var kind))
        {
            return (null, "Tento druh návrhu už aplikace nezná.", 410);
        }

        if (kind.ApplyRefusal is { } refusal)
        {
            return (null, refusal, 409);
        }

        var caller = new Caller(userId, isAdmin);
        var delta = JsonNode.Parse(row.Payload)!.AsObject();
        var (state, error, status) = await kind.LoadAsync(row.TargetId, delta, caller, cancellationToken);
        if (state is null)
        {
            return (null, error, status);
        }

        if (!confirmChanged && !string.Equals(Fingerprint(state.Values, delta), row.TargetFingerprint, StringComparison.Ordinal))
        {
            return (null, ChangedText, 409);
        }

        var merged = Overlay(state.Values, delta);
        if (kind.Validate(merged) is { } invalid)
        {
            return (null, invalid, 400);
        }

        if (!await proposals.TryClaimAsync(id, userId, time.GetUtcNow().UtcDateTime, automatic, cancellationToken))
        {
            return (null, DecidedText, 409);
        }

        try
        {
            var (createdId, applyError, applyStatus) = await kind.ApplyAsync(row.TargetId, merged, caller, cancellationToken);
            if (applyError is not null)
            {
                await proposals.ReleaseAsync(id, CancellationToken.None);
                return (null, applyError, applyStatus);
            }

            return (new ApplyMcpProposalResponse { Id = id, CreatedId = createdId, Link = kind.LinkOf(row.TargetId, createdId) }, null, 200);
        }
        catch
        {
            await proposals.ReleaseAsync(id, CancellationToken.None);
            throw;
        }
    }

    // ---- the draft of a bulk e-mail: sent by a person (D-126) ---------------------------------------------------------------------------------

    public const string NotADraftText = "Koncept hromadného e-mailu nenalezen.";

    /// <summary>
    /// Takes the draft of a bulk e-mail of an AI assistant for the send a person is about to make from the form of the bulk e-mail: the proposal must be the caller's, pending and a draft of a bulk e-mail
    /// of this event, and it is taken atomically (a second click sends nothing). The caller gives it back with <see cref="ReleaseBulkEmailDraftAsync"/> when the send fails. Nothing is sent here: the
    /// text reaches a parent only through the send of a person, and this is what closes the draft afterwards (D-126).
    /// </summary>
    public async Task<(string? Error, int StatusCode)> ClaimBulkEmailDraftAsync(Guid id, Guid campId, Guid userId, CancellationToken cancellationToken = default)
    {
        var row = await proposals.GetOwnAsync(id, userId, cancellationToken);
        if (row is null || row.Kind != BulkEmailProposalKind.Code || row.TargetId != campId)
        {
            return (NotADraftText, 404);
        }

        if (row.Status != McpProposalStatus.Pending)
        {
            return (DecidedText, 409);
        }

        return await proposals.TryClaimAsync(id, userId, time.GetUtcNow().UtcDateTime, cancellationToken: cancellationToken) ? (null, 200) : (DecidedText, 409);
    }

    /// <summary>Gives the draft back after a send that did not happen, so the person can try again.</summary>
    public Task ReleaseBulkEmailDraftAsync(Guid id, CancellationToken cancellationToken = default) => proposals.ReleaseAsync(id, cancellationToken);

    public async Task<(string? Error, int StatusCode)> DiscardAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        if (await proposals.TryDiscardAsync(id, userId, time.GetUtcNow().UtcDateTime, cancellationToken))
        {
            return (null, 204);
        }

        return await proposals.GetOwnAsync(id, userId, cancellationToken) is null ? (NotFoundText, 404) : (DecidedText, 409);
    }

    // ---- the preview -----------------------------------------------------------------------------------------------------------------------

    private async Task<McpTextAllowance> AllowanceAsync(Guid userId, bool isAdmin, CancellationToken cancellationToken) =>
        await allowances.ForOrganizerAsync(null, userId, cancellationToken);

    private async Task<McpProposalResponse> ViewAsync(McpProposal row, Caller caller, McpTextAllowance allowance, CancellationToken cancellationToken)
    {
        var response = new McpProposalResponse
        {
            Id = row.Id,
            Kind = row.Kind,
            Title = row.Kind,
            ClientName = row.ClientName,
            TargetType = row.TargetType,
            TargetId = row.TargetId,
            Status = row.Status,
            CreatedAt = row.CreatedAt,
            DecidedAt = row.DecidedAt,
            AppliedAutomatically = row.AppliedAutomatically,
        };
        if (!_kinds.TryGetValue(row.Kind, out var kind))
        {
            return response;
        }

        response.Title = kind.Title;
        response.Link = kind.LinkOf(row.TargetId, null);
        var delta = JsonNode.Parse(row.Payload)!.AsObject();
        var (state, _, _) = await kind.LoadAsync(row.TargetId, delta, caller, cancellationToken);
        response.TargetName = state?.TargetName;

        // A target that cannot be read any more (deleted, no longer the user's) is a change since the proposal; the fields then have no present value.
        response.ChangedSinceProposal = state is null || !string.Equals(Fingerprint(state.Values, delta), row.TargetFingerprint, StringComparison.Ordinal);
        var apiHosts = allowances.ApiHosts();
        // What the recipient reads depends on the mode a field is in once the proposal is laid over the present state (a template is a page or a plain text), so the mode is read from that state.
        var merged = Overlay(state?.Values ?? [], delta);
        foreach (var field in kind.Fields.Where(f => delta.ContainsKey(f.Name) && !f.IsSelector))
        {
            var after = delta[field.Name];
            var before = kind.Creates ? null : state?.Values[field.Name];
            var afterText = field.IsCount ? CountOf(after) : Labelled(field, Display(after));
            var beforeText = field.IsCount ? CountOf(before) : Labelled(field, Display(before));
            var afterIsHtml = field.IsHtml && IsInHtmlMode(field, merged);
            var beforeIsHtml = field.IsHtml && IsInHtmlMode(field, state?.Values ?? merged);
            response.Changes.Add(new McpProposalChange
            {
                Field = field.Name,
                Label = field.Label,
                Before = afterIsHtml ? EmptyToNull(beforeIsHtml ? EmailHtml.Sanitize(beforeText) : EmailHtml.TextToHtml(beforeText ?? string.Empty)) : beforeText,
                After = afterIsHtml ? EmptyToNull(EmailHtml.Sanitize(afterText)) : afterText,
                IsHtml = afterIsHtml,
                Ids = field.IsCount && after is JsonArray listed ? [.. listed.Select(i => Guid.TryParse(i?.GetValue<string>(), out var id) ? id : (Guid?)null).OfType<Guid>()] : null,
            });

            // A list or a record (the options of a question, the allowed file types) is read as the texts it holds, against what it holds today, so a link, a foreign account or a
            // hidden character inside one is warned of as in a text, once per field. A list of ids (a count field) holds no text.
            if (row.Status == McpProposalStatus.Pending && !field.IsCount && after is JsonArray or JsonObject)
            {
                response.Warnings.AddRange(checker.Check(field.Name, TextsOf(after), TextsOf(before), false, allowance, apiHosts));
            }

            if (row.Status == McpProposalStatus.Pending && after is JsonValue value && value.TryGetValue<string>(out var text))
            {
                response.Warnings.AddRange(checker.Check(field.Name, text, beforeText, afterIsHtml, allowance, apiHosts));
                if (field.IsHtml && !afterIsHtml && HtmlTag().IsMatch(text))
                {
                    response.Warnings.Add(new McpProposalWarning
                    {
                        Code = HtmlInTextMode,
                        Message = "Text obsahuje značky HTML, ale tato šablona je v textovém režimu: rodič je přečte jako text. Zapněte režim HTML, nebo značky vynechte.",
                        Field = field.Name,
                    });
                }

                if (field.HasVariables && ReplyVariables.Unknown(text) is { Count: > 0 } unknown)
                {
                    response.Warnings.Add(new McpProposalWarning
                    {
                        Code = UnknownVariable,
                        Message = $"Text obsahuje {string.Join(", ", unknown.Select(n => "{{" + n + "}}"))}, co nikdo nevyplní: příjemce to přečte tak, jak to je napsané.",
                        Field = field.Name,
                    });
                }
            }
        }

        if (state is not null && row.Status == McpProposalStatus.Pending)
        {
            response.RecipientCount = await kind.RecipientCountAsync(row.TargetId, delta, caller, cancellationToken);
        }

        return response;
    }

    /// <summary>Whether an HTML field is HTML in <paramref name="values"/>: always for a field with no mode, otherwise when the field of its mode is true.</summary>
    private static bool IsInHtmlMode(McpProposalField field, JsonObject values) =>
        field.HtmlModeField is not { } mode || (values[mode] is JsonValue flag && flag.TryGetValue<bool>(out var on) && on);

    /// <summary>The strings a list or a record holds, one per line, in order; null for none.</summary>
    private static string? TextsOf(JsonNode? node)
    {
        var texts = Strings(node).ToList();
        return texts.Count == 0 ? null : string.Join("\n", texts);

        static IEnumerable<string> Strings(JsonNode? item) => item switch
        {
            JsonValue value when value.TryGetValue<string>(out var text) => [text],
            JsonArray items => items.SelectMany(Strings),
            JsonObject values => values.SelectMany(pair => Strings(pair.Value)),
            _ => [],
        };
    }

    private static string? CountOf(JsonNode? node) => node is JsonArray items ? items.Count.ToString(Czech) : null;

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>A fixed choice in the words of the form (<see cref="McpProposalField.ValueLabels"/>); any other value as it is.</summary>
    private static string? Labelled(McpProposalField field, string? text) => text is not null && field.ValueLabels is { } labels && labels.TryGetValue(text, out var label) ? label : text;

    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    /// <summary>A value as the user reads it: a text as it is, a date as a Czech date, a number with a Czech decimal comma, a yes or no, a list of those joined by commas; null for nothing.</summary>
    internal static string? Display(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text))
            {
                return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) && text.Length >= 10 && char.IsDigit(text[0]) && text[4] == '-'
                    ? (date.TimeOfDay == TimeSpan.Zero ? date.ToString("d. M. yyyy", Czech) : date.ToString("d. M. yyyy H:mm", Czech))
                    : text;
            }

            if (value.TryGetValue<bool>(out var flag))
            {
                return flag ? "ano" : "ne";
            }

            if (value.TryGetValue<decimal>(out var number))
            {
                return number.ToString("0.##", Czech);
            }
        }

        if (node is JsonArray items && items.All(i => i is JsonValue))
        {
            return string.Join(", ", items.Select(Display));
        }

        return node.ToJsonString(Json);
    }

    // ---- the delta over the state -------------------------------------------------------------------------------------------------------

    /// <summary>The state with the fields of the delta replaced; a field the state lacks is added.</summary>
    internal static JsonObject Overlay(JsonObject state, JsonObject delta)
    {
        var merged = (JsonObject)state.DeepClone();
        foreach (var (name, value) in delta)
        {
            merged[name] = value?.DeepClone();
        }

        return merged;
    }

    /// <summary>The hash of the values the delta replaces, as the state holds them now (a field the state lacks counts as null): when it differs from the stored one the target changed since the proposal.</summary>
    internal static string Fingerprint(JsonObject state, JsonObject delta)
    {
        var values = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, _) in delta)
        {
            values[name] = state[name]?.ToJsonString(Json);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values, Json)))).ToLowerInvariant();
    }
}
