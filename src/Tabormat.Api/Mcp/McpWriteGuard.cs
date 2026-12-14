using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using Tabormat.Api.RateLimiting;
using Tabormat.Application.Settings;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The guards the tools that write share beyond the scope and the write budget (D-120): the cap on how many things one call may touch and the budget of e-mails a user's tools may
/// cause. A refusal is a tool result with <c>isError</c> and a text for the model, and the audit entry of the call says why
/// (<c>bulk_cap</c>, <c>email_budget</c>); nothing has run when one is returned.
/// </summary>
public sealed class McpWriteGuard(IOptions<McpSettings> settings, McpRateLimiter limiter, McpPreviewToken previewTokens)
{
    public const string EmptyListText = "Seznam nesmí být prázdný.";

    private int MaxBulkTargets => settings.Value.MaxBulkTargets;

    public string TooManyTargetsText(int count) =>
        $"Jedno volání smí zasáhnout nejvýše {MaxBulkTargets} položek, bylo jich {count}. Rozdělte je do více volání nebo zbytek udělejte v aplikaci.";

    public const string EmailBudgetText = "Přes tento účet už asistenti poslali příliš mnoho e-mailů za poslední hodinu, nic nebylo odesláno. Zkuste to později nebo e-maily pošlete v aplikaci.";

    public const string PreviewRequiredText = "Nejdřív ukažte pořadateli náhled: zavolejte nástroj s dryRun=true a až pořadatel souhlasí, znovu se stejnými parametry, dryRun=false a previewToken z náhledu.";

    public const string PreviewChangedText = "Stav se od náhledu změnil, zopakujte náhled (dryRun=true).";

    public const string PreviewUsedText = "Tento náhled už byl použit, jeden náhled stačí na jedno provedení. Zopakujte náhled (dryRun=true), ukažte ho pořadateli a znovu zavolejte s novým previewToken.";

    /// <summary>The distinct ids of a list a call acts on, or the refusal: an empty list, or one over <c>Mcp:MaxBulkTargets</c>.</summary>
    public (List<Guid> Ids, CallToolResult? Refusal) Targets(IEnumerable<Guid>? ids)
    {
        var distinct = (ids ?? []).Distinct().ToList();
        if (distinct.Count == 0)
        {
            McpAudit.Refused(McpAuditReasons.EmptyList, StatusCodes.Status400BadRequest);
            return (distinct, McpToolResult.Error(EmptyListText));
        }

        if (distinct.Count > MaxBulkTargets)
        {
            McpAudit.Refused(McpAuditReasons.BulkCap, StatusCodes.Status400BadRequest);
            return (distinct, McpToolResult.Error(TooManyTargetsText(distinct.Count)));
        }

        return (distinct, null);
    }

    /// <summary>The token a preview hands out for the real call (R4), made for exactly what the preview found.</summary>
    public (string Token, DateTimeOffset ExpiresAt) IssuePreview(McpPreviewBinding binding) => previewTokens.Issue(binding);

    /// <summary>
    /// The refusal of a real call (<c>dryRun=false</c>) that does not bring the token of a preview of exactly this call (R4), or null. A call without a token is told to show a preview first;
    /// a token that is not of this server, was made for other arguments, another user, grant or tool, ran out, or was made for a preview that found other things to change (the state moved
    /// since) all get the one answer, so a token cannot be probed. A valid token is TAKEN here, before the call does anything (S6): the same token a second time, or at the same moment
    /// from two calls, is refused as used. It is given back only by a refusal before the call did anything (<see cref="SpendEmails"/>); a call that fails while it runs keeps it used. Nothing has run when this returns a refusal.
    /// </summary>
    public CallToolResult? RequirePreview(string? previewToken, McpPreviewBinding binding)
    {
        switch (previewTokens.Claim(previewToken, binding, out var release))
        {
            case McpPreviewCheck.Valid:
                if (release is not null)
                {
                    McpAudit.ClaimedPreview(release);
                }

                return null;
            case McpPreviewCheck.Missing:
                McpAudit.Refused(McpAuditReasons.PreviewRequired, StatusCodes.Status400BadRequest);
                return McpToolResult.Error(PreviewRequiredText);
            case McpPreviewCheck.Used:
                McpAudit.Refused(McpAuditReasons.PreviewUsed, StatusCodes.Status400BadRequest);
                return McpToolResult.Error(PreviewUsedText);
            default:
                McpAudit.Refused(McpAuditReasons.PreviewChanged, StatusCodes.Status400BadRequest);
                return McpToolResult.Error(PreviewChangedText);
        }
    }

    /// <summary>
    /// Spends <paramref name="recipients"/> of the e-mails an hour the tools of <paramref name="userId"/> may cause; the refusal when they do not fit. Every tool calls it after it took the
    /// token of its preview and before it does anything, so the refusal is the one place that gives the token back (<see cref="McpAudit.ReleaseClaimedPreview"/>, S6): the call did nothing.
    /// </summary>
    public CallToolResult? SpendEmails(Guid userId, int recipients)
    {
        if (limiter.TryAcquireEmail(userId, recipients, out _))
        {
            return null;
        }

        McpAudit.Refused(McpAuditReasons.EmailBudget);
        McpAudit.ReleaseClaimedPreview();
        return McpToolResult.Error(EmailBudgetText);
    }
}
