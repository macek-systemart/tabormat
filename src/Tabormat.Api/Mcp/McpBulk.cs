using Tabormat.Application.Authorization;

namespace Tabormat.Api.Mcp;

/// <summary>What happened (or would happen) to one thing of a bulk action: <see cref="McpBulk"/> names the results.</summary>
/// <param name="Id">The id the caller sent (an application, an invoice, a message).</param>
/// <param name="Result">One of <c>would_apply</c>, <c>would_skip</c>, <c>would_fail</c> (a preview), <c>applied</c>, <c>skipped</c>, <c>failed</c>.</param>
/// <param name="Problem">Why it was or would be skipped or failed, in words for the person.</param>
/// <param name="Reference">What the action made of it (the number of the invoice that was generated), when it made something.</param>
public sealed record BulkItemOutcome(Guid Id, string Result, string? Problem, [property: McpVerbatim] string? Reference = null);

/// <summary>
/// The answer of a bulk action (D-120). With <c>dryRun</c> nothing was changed or sent and <c>wouldApply</c> says how many things the real call would change, and <c>previewToken</c> is
/// what the real call must bring back (R4); without <c>dryRun</c> <c>applied</c> is what was changed. A thing that cannot be changed is listed with the reason, never silently left out.
/// </summary>
public sealed record BulkActionResult(bool DryRun, int Requested, int WouldApply, int Applied, int Skipped, int Failed, IReadOnlyList<BulkItemOutcome> Items, string Note,
    [property: McpVerbatim] string? PreviewToken = null, DateTimeOffset? PreviewExpiresAt = null);

/// <summary>
/// What the tools of bulk actions share (D-120): the names of the results of a thing, the answer built from them, and the one text for a thing that is missing or not the caller's
/// (a service tells the two apart, and that difference would let a model, or whoever steers it, probe for ids).
/// </summary>
public static class McpBulk
{
    public const string WouldApply = "would_apply";
    public const string WouldSkip = "would_skip";
    public const string WouldFail = "would_fail";
    public const string Applied = "applied";
    public const string Skipped = "skipped";
    public const string Failed = "failed";

    public const string PreviewNote = "Preview only: nothing was changed or sent. Show it to the organizer; when the organizer agrees, call again with the same arguments, dryRun=false and previewToken from this answer (valid for 10 minutes). "
        + "Only the things marked would_apply are done. The rules a thing is judged by when it is really done (consents, capacity, billing details, the numbering of invoices) are applied then.";

    /// <summary>
    /// The problem of an item as text for the model: the text of the service, except that a missing thing and one the caller may not touch are told in the same words
    /// (<see cref="McpToolResult.NotFoundText"/>). The services of the bulk actions answer an item with text only, so the two refusals are recognized by their wording:
    /// "Přístup odepřen.", "Nemáte oprávnění …" and "… nenalezena". The tests of the bulk tools pin it with a foreign id.
    /// </summary>
    public static string? Problem(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return error;
        }

        return error == ResourceAccess.AccessDenied
            || error.StartsWith("Nemáte oprávnění", StringComparison.Ordinal)
            || error.Contains("nenalezen", StringComparison.OrdinalIgnoreCase)
            ? McpToolResult.NotFoundText
            : error;
    }

    /// <summary>The same for an item that failed with a status code, as the tools that call a service once per item get it.</summary>
    public static string? Problem(string? error, int statusCode) =>
        statusCode is StatusCodes.Status403Forbidden or StatusCodes.Status404NotFound ? McpToolResult.NotFoundText : error;

    /// <summary>The answer of a preview: nothing changed, the audit is told it was one, and the token of the real call comes with it.</summary>
    public static BulkActionResult Preview(int requested, IReadOnlyList<BulkItemOutcome> items, (string Token, DateTimeOffset ExpiresAt) issued)
    {
        McpAudit.DryRun();
        return new BulkActionResult(true, requested, items.Count(i => i.Result == WouldApply), 0, items.Count(i => i.Result == WouldSkip), items.Count(i => i.Result == WouldFail), items, PreviewNote,
            issued.Token, issued.ExpiresAt);
    }

    /// <summary>The ids a preview said the real call would change: the only ones the real call touches (R4), whatever else the caller listed.</summary>
    public static List<Guid> WouldApplyIds(IEnumerable<BulkItemOutcome> preview) => [.. preview.Where(i => i.Result == WouldApply).Select(i => i.Id)];

    /// <summary>
    /// The items of a bulk action that ran, one for every id the call listed, in its order: what the service answered for the ones it was asked to do (<paramref name="done"/>), and for
    /// the others the reason the preview gave them, now as a result of a real call (a thing the preview would have skipped was skipped, one it would have failed on failed).
    /// </summary>
    public static List<BulkItemOutcome> Settled(IReadOnlyList<Guid> ids, IReadOnlyList<BulkItemOutcome> preview, IReadOnlyList<BulkItemOutcome> done)
    {
        var answered = done.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var previewed = preview.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        return [.. ids.Select(id =>
            answered.TryGetValue(id, out var item) ? item
            : previewed.TryGetValue(id, out var before) && before.Result == WouldSkip ? before with { Result = Skipped }
            : previewed.TryGetValue(id, out before) && before.Result == WouldFail ? before with { Result = Failed }
            : new BulkItemOutcome(id, Failed, "Nebylo provedeno."))];
    }

    /// <summary>The answer of a bulk action that ran: the audit is told how many things it changed.</summary>
    public static BulkActionResult Done(int requested, IReadOnlyList<BulkItemOutcome> items)
    {
        var applied = items.Count(i => i.Result == Applied);
        McpAudit.Affected(applied);
        return new BulkActionResult(false, requested, 0, applied, items.Count(i => i.Result == Skipped), items.Count(i => i.Result == Failed), items,
            applied == items.Count ? "Done." : "Done for the things marked applied; the others were not changed, see problem.");
    }
}
