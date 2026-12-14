using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <summary>
/// The camp's variables of the parent's application e-mails, one place for the sent e-mails (submission, status change,
/// bulk status change) and the template previews: a template that uses a variable the caller did not fill in is not
/// rendered at all (the e-mail falls back to a one-line text), so every caller must fill in the same set.
/// </summary>
internal static class CampEmailVariables
{
    /// <summary>The variable of the information for parents of an event (HTML).</summary>
    public const string ParentInfoVariable = "campParentInfo";

    /// <summary>What the approval e-mail says about paying for a paid event (the seeded text before B-146).</summary>
    public const string PaidEventPaymentNote =
        "V nejbližší době Vám zašleme fakturu k úhradě a případné další pokyny. Sledujte prosím svůj e-mail.";

    /// <summary>A free event has no invoices (D-052): the approval e-mail must not promise one (B-146).</summary>
    public const string FreeEventPaymentNote =
        "Účast je zdarma, nic neplatíte. Případné další pokyny Vám pošleme e-mailem, sledujte ho prosím.";

    /// <summary>
    /// <c>campStartDate</c> and <c>campEndDate</c> (kept for organizers' own templates), <c>campTerm</c> (the term as the
    /// app shows it, one date for a one-day event, D-051), <c>paymentNote</c> and <c>campParentInfo</c> (the information for
    /// parents of the event, HTML: the renderer sanitizes it where it is put in, D-123); empty values without a camp.
    /// </summary>
    public static void AddTo(Dictionary<string, string> variables, Camp? camp)
    {
        variables[ParentInfoVariable] = camp?.ParentInfoHtml ?? string.Empty;
        variables["campStartDate"] = camp?.StartDate.ToString("dd.MM.yyyy") ?? string.Empty;
        variables["campEndDate"] = camp?.EndDate.ToString("dd.MM.yyyy") ?? string.Empty;
        variables["campTerm"] = camp is null ? string.Empty : CzechFormat.Term(camp.StartDate, camp.EndDate);
        variables["paymentNote"] = camp is not null && FreeEvent.IsFree(camp.Price) ? FreeEventPaymentNote : PaidEventPaymentNote;
    }
}
