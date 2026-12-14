using System.Globalization;
using Tabormat.Frontend.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Parent.ApplicationDetail;

/// <summary>
/// What the parent should do now with a submitted application (or that nothing is needed): the block under the header.
/// The organizer's own words go in <see cref="Message"/> under <see cref="MessageLabel"/>: the completion request
/// (B-056) and the rejection reason (B-022). The action either opens a tab of the detail (<see cref="Tab"/>) or leaves
/// the page (<see cref="Href"/>: "Doplnit přihlášku" opens the wizard for this application).
/// </summary>
public sealed record ApplicationNextStep(
    string Kind,
    string Icon,
    string Title,
    string? Detail,
    bool NeedsAction = false,
    string? Tab = null,
    string? ActionLabel = null,
    string? MessageLabel = null,
    string? Message = null,
    string? Href = null)
{
    /// <summary>The wizard in its completion mode for <paramref name="application"/> (B-056).</summary>
    public static string CompletionUrl(ApplicationDetailResponse application)
        => $"/parent/camps/{application.Camp.Id}/apply?completion={application.ApplicationId}";

    /// <summary>
    /// The next step of a submitted application; null for a draft and for a cancelled application. A free event
    /// (<paramref name="isFreeEvent"/>, D-052) gets no invoice, so its approval does not promise one.
    /// </summary>
    public static ApplicationNextStep? For(
        ApplicationDetailResponse application,
        IReadOnlyList<RequiredDocumentResponse> requiredDocuments,
        IReadOnlyList<ApplicationDocumentListItemResponse> documents,
        bool isFreeEvent = false,
        DateTime? utcNow = null)
    {
        if (application.SubmittedAt is null)
        {
            return null;
        }

        // A substitute (D-128) has no place: the offer, or the wait, is all there is to say; documents and invoice come after the parent accepts.
        if (application.Status == ApplicationStatus.Waitlisted)
        {
            return Waitlisted(application, utcNow ?? DateTime.UtcNow);
        }

        // Documents the organizer rejected, those whose validity ends before the end of the event (D-138) and required ones never uploaded: the parent can fix all of them in Dokumenty.
        var toFix = requiredDocuments
            .Where(d =>
            {
                var latest = ParentApplicationFormat.LatestDocument(documents, d.Id);
                return latest is null
                    ? d.SubmissionRequired
                    : latest.Status == ApplicationDocumentStatus.Rejected || ParentApplicationFormat.IsInvalid(latest);
            })
            .Select(d => $"„{d.Name}“")
            .ToList();
        var documentsLine = toFix.Count == 0 ? null : $"Nahrajte {(toFix.Count == 1 ? "dokument" : "dokumenty")} {string.Join(", ", toFix)}.";
        var invoice = application.Invoice;
        var invoiceStatus = invoice?.Status;

        switch (application.Status)
        {
            case ApplicationStatus.PendingCompletion:
                return Completion(application, documentsLine);
            case ApplicationStatus.New or ApplicationStatus.Approved when toFix.Count > 0:
                return new ApplicationNextStep("documents", "upload_file", "Chybí dokumenty k přihlášce.", documentsLine, NeedsAction: true,
                    Tab: "documents", ActionLabel: "Přejít na dokumenty");
            case ApplicationStatus.Approved when invoice is not null
                                                 && invoiceStatus is InvoiceStatus.Sent or InvoiceStatus.Overdue or InvoiceStatus.PartiallyPaid:
                // D-053: after an advance the parent pays the rest.
                var amount = Money.FormatExact(invoice.PaidAmount > 0 ? invoice.AmountDue : invoice.Amount, invoice.Currency);
                var due = invoice.DueDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
                return invoiceStatus == InvoiceStatus.Overdue
                    ? new ApplicationNextStep("payment", "payments", $"Faktura je po splatnosti ({due}).",
                        invoice.PaidAmount > 0 ? $"Doplaťte zbývajících {amount} co nejdříve." : $"Uhraďte {amount} co nejdříve.",
                        NeedsAction: true, Tab: "invoice", ActionLabel: "Platební údaje")
                    : new ApplicationNextStep("payment", "payments",
                        invoice.PaidAmount > 0 ? $"Doplaťte zbývajících {amount} do {due}." : $"Uhraďte {amount} do {due}.",
                        "Platební údaje a QR kód najdete u faktury.",
                        NeedsAction: true, Tab: "invoice", ActionLabel: "Platební údaje");
            case ApplicationStatus.Approved when invoiceStatus == InvoiceStatus.Paid:
                return new ApplicationNextStep("done", "task_alt", "Přihláška je schválená a zaplacená.", "Není potřeba nic dalšího.");
            // An invoice issued before the price became 0 Kč and then cancelled (D-068) is no invoice to wait for either.
            case ApplicationStatus.Approved when isFreeEvent && (invoice is null || invoiceStatus == InvoiceStatus.Cancelled):
                return new ApplicationNextStep("done", "task_alt", "Přihláška je schválená.", "Účast je zdarma, nic neplatíte.");
            case ApplicationStatus.Approved:
                return new ApplicationNextStep("approved", "task_alt", "Přihláška je schválená.", "Fakturu vám pořadatel pošle e-mailem.");
            case ApplicationStatus.New:
                return new ApplicationNextStep("waiting", "hourglass_top", "Přihláška čeká na posouzení pořadatelem.",
                    "O výsledku vám dá vědět e-mailem.");
            case ApplicationStatus.Rejected:
                // The reason is stored since wave 2 (B-022); an older rejection has it only in the e-mail.
                return string.IsNullOrWhiteSpace(application.RejectionReason)
                    ? new ApplicationNextStep("rejected", "info", "Pořadatel přihlášku zamítl.", "Důvod vám poslal e-mailem.")
                    : new ApplicationNextStep("rejected", "info", "Pořadatel přihlášku zamítl.", null,
                        MessageLabel: "Důvod zamítnutí", Message: application.RejectionReason);
            default:
                return null;
        }
    }

    /// <summary>The offer of a place that still waits for the parent's answer: pending and not past its time (the server closes a lapsed one the next time it is touched).</summary>
    public static bool IsOfferOpen(WaitlistOfferResponse? offer, DateTime utcNow) =>
        offer is { Status: WaitlistOfferStatus.Pending } && offer.ExpiresAt > utcNow;

    /// <summary>
    /// A waiting application (D-128, D-129): with an open offer the parent is asked to answer before it runs out (the buttons are the page's, see
    /// <see cref="Kind"/> "waitlist-offer"); without one the parent is told the place in the line and that the organizer will write when a place is free.
    /// A declined or lapsed offer is said, so the parent knows the place in the line was kept.
    /// </summary>
    private static ApplicationNextStep Waitlisted(ApplicationDetailResponse application, DateTime utcNow)
    {
        if (IsOfferOpen(application.WaitlistOffer, utcNow))
        {
            var until = PragueTime.FormatDateTime(application.WaitlistOffer!.ExpiresAt);
            return new ApplicationNextStep("waitlist-offer", "how_to_reg", "Pořadatel vám nabízí místo.",
                $"Místo je pro vás rezervované do {until}. Pak nabídka vyprší a místo se uvolní dalším.", NeedsAction: true);
        }

        var title = CzechLabels.ForWaitlisted(application.WaitlistPosition);
        var earlier = application.WaitlistOffer?.Status switch
        {
            WaitlistOfferStatus.Declined => " Místo jste odmítli, na čekací listině zůstáváte na svém pořadí.",
            WaitlistOfferStatus.Pending or WaitlistOfferStatus.Expired => " Nabídka místa vypršela, na čekací listině zůstáváte na svém pořadí.",
            _ => string.Empty
        };
        return new ApplicationNextStep("waitlist", "hourglass_top", title,
            "Všechna místa jsou zatím obsazená, přihláška žádné nedrží. Uvolní-li se místo, pořadatel vám nabídku pošle e-mailem; do té doby můžete přihlášku zrušit." + earlier);
    }

    /// <summary>
    /// "Čeká na doplnění": the organizer's message (stored since wave 2; an older request has it only in the e-mail), the
    /// documents still to upload, and "Doplnit přihlášku", which opens the wizard to edit and resubmit the application.
    /// Uploading a document alone does not hand the application back: the parent resubmits it (B-056).
    /// </summary>
    private static ApplicationNextStep Completion(ApplicationDetailResponse application, string? documentsLine)
    {
        string? messageLabel = null;
        string? message = null;
        string? note;
        if (application.CompletionRequestedAt is not { } requestedAt)
        {
            note = "Co doplnit, vám pořadatel napsal e-mailem.";
        }
        else if (string.IsNullOrWhiteSpace(application.CompletionMessage))
        {
            note = "Pořadatel k žádosti nepřipsal zprávu. Zkontrolujte údaje a dokumenty.";
        }
        else
        {
            note = null;
            messageLabel = $"Zpráva od pořadatele ({PragueTime.FormatDate(requestedAt)})";
            message = application.CompletionMessage;
        }

        var detail = string.Join(" ", new[] { note, documentsLine }.Where(part => part is not null));
        var canComplete = application.Camp is not null;
        return new ApplicationNextStep("completion", "edit_note", "Pořadatel žádá o doplnění přihlášky.",
            detail.Length == 0 ? null : detail,
            NeedsAction: true,
            ActionLabel: "Doplnit přihlášku",
            MessageLabel: messageLabel,
            Message: message,
            Href: canComplete ? CompletionUrl(application) : null);
    }
}
