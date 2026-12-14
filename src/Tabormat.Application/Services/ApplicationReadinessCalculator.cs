using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// What the readiness knows of the transport of one application (D-145): the options of its event and what the parent saved. Null for an event that offers none, so nothing is asked for.
/// </summary>
public sealed record TransportReadiness(IReadOnlyCollection<CampTransportOption> Options, ApplicationLogistics? Logistics);

/// <summary>Whose pages the links of the items lead to (D-124): the parent resolves an item in the own application, the organizer in the application of the event.</summary>
public enum ReadinessAudience
{
    Parent,
    Organizer,
}

/// <summary>
/// What one application still lacks, as a list (D-124, W7): the one rule behind the card of the parent, the table of the organizer, the tile, the list <c>{{missingItems}}</c> of an
/// e-mail and the tools of the assistant. It is a pure function of what the application, its event, its documents, its answers and its invoices say, so the batch calculation of a whole event
/// reads those in a few queries and calls this for each application.
/// <para>
/// <b>Which applications.</b> A submitted application that is new, awaiting completion or approved. A draft, a rejected one and a cancelled one lack nothing a parent could do, and a status the
/// server learns later (a waitlisted application, W3) is not a case this knows: it is not applicable and the service does not fail on it. A waitlisted parent is not asked for a posudek or a
/// payment for a place that is not his yet.
/// </para>
/// <para>
/// <b>Documents.</b> One item per required document of the event: a document marked "povinný pro odeslání" that was never uploaded is missing; a rejected upload is missing again with the reason;
/// an upload that waits for the organizer is a state, not a gap; an accepted one is done. A document that is not marked required and was never uploaded is not an item (the wizard and the
/// next step of the parent treat it the same way). The newest upload of a document decides. A type with a validity (D-138) adds the validity on the last day of the event: an upload whose validity
/// ends before it is "invalid" (a gap of the parent, who uploads a newer one) in place of "waits for review" or "accepted", unless the organizer accepted it anyway; a type that asks for the
/// issue date adds a waiting item while the date is not known. A type with a paper original (D-141) adds where the original is: expected from the first day of the event, to be given back
/// after the last one.
/// </para>
/// <para>
/// <b>Invoice.</b> The current invoice (the newest one that is not cancelled) decides: unpaid, unpaid after the due date, partly paid, paid. An approved application of an event with a price
/// that has no invoice yet waits for the organizer. A free event has no invoice to wait for (D-052).
/// </para>
/// <para>
/// <b>Questions.</b> A required question without an answer is named by its label; the value of an answer, sensitive or not, never gets here. It is the parent's to answer only while the organizer
/// asks for the completion of the application (it is then missing, with a link to the wizard); before that it waits for the organizer, who has to ask.
/// </para>
/// <para>
/// <b>Transport.</b> An event that offers an option for a direction asks the parent to choose one of them or the own transport; a direction left unanswered is one item (D-145). While the parent may still
/// change the application (until the deadline of the event, or while it waits for a completion) it is his to do; later it is the organizer's, who chooses for the parent, so it waits.
/// </para>
/// </summary>
public static class ApplicationReadinessCalculator
{
    /// <summary>The longest text of the organizer (a reason of a rejection, what was asked for) an item carries: the rest stays in the application.</summary>
    public const int DetailMaxLength = 500;

    /// <summary>Whether the readiness applies to the application at all.</summary>
    public static bool Applies(CampApplication application) =>
        application.SubmittedAt is not null
        && application.Status is ApplicationStatus.New or ApplicationStatus.PendingCompletion or ApplicationStatus.Approved;

    /// <summary>
    /// The items of an application, the missing ones first, then the ones that wait for the organizer, then the done ones; empty for an application the readiness does not apply to.
    /// <paramref name="today"/> is today's date in Prague (an invoice is overdue the day after its due date).
    /// </summary>
    public static List<ReadinessItemResponse> Items(
        CampApplication application,
        Camp camp,
        IReadOnlyList<CampRequiredDocument> requiredDocuments,
        IReadOnlyList<ApplicationDocument> documents,
        IReadOnlyList<CustomField> requiredFields,
        IReadOnlyList<CustomFieldValue> values,
        IReadOnlyList<Invoice> invoices,
        DateTime today,
        ReadinessAudience audience,
        TransportReadiness? transport = null)
    {
        var items = new List<ReadinessItemResponse>();
        if (!Applies(application))
        {
            return items;
        }

        var pending = application.Status == ApplicationStatus.PendingCompletion;
        var parent = audience == ReadinessAudience.Parent;
        var detailUrl = parent ? $"/parent/applications/{application.Id}" : $"/organizer/camps/{camp.Id}/participants/{application.Id}";
        var completionUrl = parent ? $"/parent/camps/{camp.Id}/apply?completion={application.Id}" : detailUrl;

        if (pending)
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.CompletionRequested,
                Severity = ReadinessSeverity.Missing,
                Label = "Pořadatel žádá o doplnění přihlášky",
                Detail = Trim(application.CompletionMessage),
                ActionUrl = completionUrl,
            });
        }

        var latestByDocument = documents
            .GroupBy(d => d.RequiredDocumentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.UploadedAt).First());
        foreach (var required in requiredDocuments)
        {
            var name = $"„{required.Name}“";
            var first = items.Count;
            if (!latestByDocument.TryGetValue(required.Id, out var latest))
            {
                if (required.SubmissionRequired)
                {
                    items.Add(new ReadinessItemResponse
                    {
                        Kind = ReadinessItemKind.DocumentMissing,
                        Severity = ReadinessSeverity.Missing,
                        Label = $"Chybí dokument {name}",
                        ActionUrl = $"{detailUrl}{Tab(parent, "documents")}",
                    });
                }
            }
            else
            {
                AddDocumentItems(items, camp, required, latest, name, detailUrl, parent, today);
                AddHeldOriginalItem(items, first, camp, required, documents, name, parent ? null : detailUrl, today);
            }

            // What the urge of a document (D-142) picks its recipients by: the items say which required document they are about.
            for (var i = first; i < items.Count; i++)
            {
                items[i].RequiredDocumentId = required.Id;
            }
        }

        if (requiredFields.Count > 0)
        {
            var valueByField = values.GroupBy(v => v.CustomFieldId).ToDictionary(g => g.Key, g => g.First());
            foreach (var field in requiredFields.OrderBy(f => f.SortOrder))
            {
                if (valueByField.TryGetValue(field.Id, out var value) && ApplicationSubmissionValidator.HasValue(field.FieldType, value))
                {
                    continue;
                }

                // A parent changes an answer of a submitted application only when the organizer asked him to complete it. Before that the turn is the organizer's (to ask), so it is no gap the parent
                // could close: it waits, says so, and neither the card of the parent nor the list of an e-mail asks him for it.
                var question = $"„{field.Label}“";
                items.Add(pending
                    ? new ReadinessItemResponse
                    {
                        Kind = ReadinessItemKind.CustomFieldMissing,
                        Severity = ReadinessSeverity.Missing,
                        Label = $"Chybí odpověď na otázku {question}",
                        ActionUrl = completionUrl,
                    }
                    : new ReadinessItemResponse
                    {
                        Kind = ReadinessItemKind.CustomFieldMissing,
                        Severity = ReadinessSeverity.Waiting,
                        Label = parent
                            ? $"Chybí odpověď na otázku {question}, pořadatel vás požádá o doplnění přihlášky"
                            : $"Chybí odpověď na otázku {question}, požádejte rodiče o doplnění přihlášky",
                        ActionUrl = parent ? null : detailUrl,
                    });
            }
        }

        AddTransportItem(items, application, camp, transport, today, parent, detailUrl);

        var current = invoices.Count == 0 ? null : ParticipantLookups.SelectCurrentInvoice(invoices);
        if (current is { Status: InvoiceStatus.Cancelled })
        {
            current = null;
        }

        if (current is null)
        {
            if (application.Status == ApplicationStatus.Approved && !FreeEvent.IsFree(camp.Price))
            {
                items.Add(new ReadinessItemResponse
                {
                    Kind = ReadinessItemKind.InvoiceNotIssued,
                    Severity = ReadinessSeverity.Waiting,
                    Label = "Fakturu zatím pořadatel nevystavil",
                    ActionUrl = parent ? null : detailUrl,
                });
            }
        }
        else
        {
            AddInvoiceItem(items, current, today, $"{detailUrl}{Tab(parent, "invoice")}");
        }

        return [.. items.OrderBy(i => (int)i.Severity)];
    }

    /// <summary>
    /// The items of the newest upload of one required document (D-124, D-138, D-141): the review state, the validity of the document on the last day of the event, the issue date the type needs and
    /// where the paper original is. A rejected upload is only "rejected": there is nothing else to say about a document the parent has to replace. An expired document that the organizer did not
    /// accept anyway is a gap of the parent (he uploads a newer one) and replaces the "waits for review" and "accepted" items, which would be untrue; the accepted-anyway label stays in the detail
    /// of the done item.
    /// </summary>
    private static void AddDocumentItems(
        List<ReadinessItemResponse> items, Camp camp, CampRequiredDocument required, ApplicationDocument latest, string name, string detailUrl, bool parent, DateTime today)
    {
        var documentsUrl = $"{detailUrl}{Tab(parent, "documents")}";
        if (latest.Status == ApplicationDocumentStatus.Rejected)
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.DocumentRejected,
                Severity = ReadinessSeverity.Missing,
                Label = $"Dokument {name} pořadatel zamítl, nahrajte nový",
                Detail = Trim(latest.ReviewComment),
                ActionUrl = documentsUrl,
            });
            return;
        }

        var validity = DocumentValidityRules.Evaluate(required, latest.IssuedOn, camp.EndDate);
        var acceptedAnyway = latest.ValidityAcceptedAt is not null;
        if (validity.IsExpired && !acceptedAnyway)
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.DocumentInvalid,
                Severity = ReadinessSeverity.Missing,
                Label = $"Platnost dokumentu {name} končí před koncem akce, nahrajte novější",
                Detail = DocumentValidityRules.ExpiredDetail(validity, camp.EndDate),
                ActionUrl = documentsUrl,
            });
        }
        else if (latest.Status == ApplicationDocumentStatus.PendingReview)
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.DocumentPendingReview,
                Severity = ReadinessSeverity.Waiting,
                Label = $"Dokument {name} čeká na kontrolu pořadatelem",
                ActionUrl = parent ? null : detailUrl,
            });
        }
        else
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.DocumentApproved,
                Severity = ReadinessSeverity.Done,
                Label = $"Dokument {name} je přijatý",
                Detail = acceptedAnyway && validity.IsExpired ? "Přijato i přes platnost, která končí před koncem akce." : null,
            });
        }

        if ((required.RequiresIssueDate || required.ValidityMonths is not null) && latest.IssuedOn is null)
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.DocumentDateMissing,
                Severity = ReadinessSeverity.Waiting,
                Label = parent
                    ? $"U dokumentu {name} chybí datum vystavení, doplní ho pořadatel při kontrole"
                    : $"U dokumentu {name} chybí datum vystavení",
                ActionUrl = parent ? null : detailUrl,
            });
        }

        if (required.RequiresOriginal)
        {
            AddOriginalItem(items, camp, latest, name, parent ? null : detailUrl, today);
        }
    }

    // The original is not expected before the event starts (it is handed over at the entry), so before that day nothing is open; after the end of the event a presented original that was not
    // given back is the organizer's to return.
    private static void AddOriginalItem(List<ReadinessItemResponse> items, Camp camp, ApplicationDocument latest, string name, string? url, DateTime today)
    {
        if (latest.OriginalPresentedAt is null)
        {
            if (today >= PragueTime.ToPragueDate(camp.StartDate))
            {
                items.Add(new ReadinessItemResponse
                {
                    Kind = ReadinessItemKind.OriginalNotPresented,
                    Severity = ReadinessSeverity.Waiting,
                    Label = $"Originál dokumentu {name} ještě nebyl předložen",
                    ActionUrl = url,
                });
            }

            return;
        }

        if (latest.OriginalReturnedAt is null && today > PragueTime.ToPragueDate(camp.EndDate))
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.OriginalNotReturned,
                Severity = ReadinessSeverity.Waiting,
                Label = $"Originál dokumentu {name} čeká na vrácení",
                ActionUrl = url,
            });
            return;
        }

        items.Add(new ReadinessItemResponse
        {
            Kind = ReadinessItemKind.OriginalPresented,
            Severity = ReadinessSeverity.Done,
            Label = $"Originál dokumentu {name} byl předložen",
            Detail = latest.OriginalReturnedAt is { } returned ? $"Vrácen {PragueTime.ToPragueTime(returned).ToString("d. M. yyyy", System.Globalization.CultureInfo.InvariantCulture)}." : null,
        });
    }

    // After the event the organizer still holds every paper original that was presented and not given back, whichever upload of the type it was presented for: a newer upload does not make an older
    // one drop out of the readiness (the same rule as PreviousOriginalsToReturn of the entry check, D-141), and a rejected newest upload has no original items of its own (AddDocumentItems ends
    // with "rejected") although its original may still be with the organizer. One item per type: nothing is added when the newest upload already says its original waits to be given back.
    private static void AddHeldOriginalItem(
        List<ReadinessItemResponse> items, int first, Camp camp, CampRequiredDocument required, IReadOnlyList<ApplicationDocument> documents, string name, string? url, DateTime today)
    {
        if (!required.RequiresOriginal
            || today <= PragueTime.ToPragueDate(camp.EndDate)
            || items.Skip(first).Any(i => i.Kind == ReadinessItemKind.OriginalNotReturned)
            || !documents.Any(d => d.RequiredDocumentId == required.Id && d.OriginalPresentedAt is not null && d.OriginalReturnedAt is null))
        {
            return;
        }

        items.Add(new ReadinessItemResponse
        {
            Kind = ReadinessItemKind.OriginalNotReturned,
            Severity = ReadinessSeverity.Waiting,
            Label = $"Originál dokumentu {name} čeká na vrácení",
            ActionUrl = url,
        });
    }

    private static void AddTransportItem(List<ReadinessItemResponse> items, CampApplication application, Camp camp, TransportReadiness? transport, DateTime today, bool parent, string detailUrl)
    {
        if (transport is null || transport.Options.Count == 0)
        {
            return;
        }

        var byId = ParticipantTransport.ById(transport.Options);
        var outbound = ParticipantTransport.IsMissing(transport.Logistics, TransportDirection.Outbound, transport.Options, byId);
        var back = ParticipantTransport.IsMissing(transport.Logistics, TransportDirection.Return, transport.Options, byId);
        if (!outbound && !back)
        {
            return;
        }

        var what = outbound && back ? "na akci ani z akce domů" : outbound ? "na akci" : "z akce domů";
        var parentMayChange = application.Status == ApplicationStatus.PendingCompletion || today <= ParentEditWindow.DeadlineDay(camp);
        if (parentMayChange)
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.TransportMissing,
                Severity = ReadinessSeverity.Missing,
                Label = $"Není vybraná doprava {what}",
                Detail = "Vyberte jednu z možností, nebo vlastní dopravu.",
                ActionUrl = parent ? $"{detailUrl}?tab=changes" : $"{detailUrl}?tab=logistics",
            });
            return;
        }

        items.Add(new ReadinessItemResponse
        {
            Kind = ReadinessItemKind.TransportMissing,
            Severity = ReadinessSeverity.Waiting,
            Label = parent
                ? $"Není vybraná doprava {what}, uzávěrka změn uplynula, napište pořadateli"
                : $"Není vybraná doprava {what}, zvolte ji za rodiče",
            ActionUrl = parent ? null : $"{detailUrl}?tab=logistics",
        });
    }

    private static void AddInvoiceItem(List<ReadinessItemResponse> items, Invoice invoice, DateTime today, string url)
    {
        if (invoice.Status == InvoiceStatus.Draft)
        {
            items.Add(new ReadinessItemResponse { Kind = ReadinessItemKind.InvoiceNotIssued, Severity = ReadinessSeverity.Waiting, Label = "Fakturu zatím pořadatel nevystavil" });
            return;
        }

        if (invoice.Status == InvoiceStatus.Paid)
        {
            items.Add(new ReadinessItemResponse { Kind = ReadinessItemKind.InvoicePaid, Severity = ReadinessSeverity.Done, Label = "Faktura je uhrazená" });
            return;
        }

        var due = CzechFormat.Price(InvoicePaymentState.AmountDue(invoice), invoice.Currency);
        var dueDate = invoice.DueDate.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var pastDue = invoice.Status == InvoiceStatus.Overdue || PragueTime.ToPragueDate(invoice.DueDate) < today;
        if (invoice.Status == InvoiceStatus.PartiallyPaid || invoice.PaidAmount > 0m)
        {
            items.Add(new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.InvoicePartiallyPaid,
                Severity = ReadinessSeverity.Missing,
                Label = "Faktura je uhrazená jen částečně",
                Detail = pastDue ? $"Zbývá doplatit {due}, splatnost byla {dueDate}." : $"Zbývá doplatit {due} do {dueDate}.",
                ActionUrl = url,
            });
            return;
        }

        items.Add(pastDue
            ? new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.InvoiceOverdue,
                Severity = ReadinessSeverity.Missing,
                Label = "Faktura je po splatnosti",
                Detail = $"Uhraďte {due} co nejdříve, splatnost byla {dueDate}.",
                ActionUrl = url,
            }
            : new ReadinessItemResponse
            {
                Kind = ReadinessItemKind.InvoiceUnpaid,
                Severity = ReadinessSeverity.Missing,
                Label = "Faktura čeká na úhradu",
                Detail = $"Uhraďte {due} do {dueDate}.",
                ActionUrl = url,
            });
    }

    private static string Tab(bool parent, string tab) => parent ? $"?tab={tab}" : string.Empty;

    private static string? Trim(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return value.Length <= DetailMaxLength ? value : value[..DetailMaxLength].TrimEnd() + "…";
    }

    /// <summary>The count of the items of a severity.</summary>
    public static int Count(IEnumerable<ReadinessItemResponse> items, ReadinessSeverity severity) => items.Count(i => i.Severity == severity);
}
