using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>
/// A payment of an invoice the assistant proposes (D-123, D-121, D-122): the amount and the day it was received. A partial payment and a payment of another day stand in the invoice and in the
/// confirmation every parent reads, so an assistant does not write them; it proposes, and <see cref="IInvoicePaymentService.RecordManualPaymentAsync"/> records the payment when the organizer clicks.
/// The present state a proposal is compared with is what is still due, so a payment recorded since the proposal asks for a new confirmation.
/// </summary>
public sealed class InvoicePaymentProposalKind(IInvoicePaymentService payments, McpProposalOwnership ownership) : McpProposalKind<RecordPaymentRequest>
{
    public const string Code = "invoice_payment";

    public override string Kind => Code;

    public override string Title => "Platba faktury";

    /// <summary>Money (and an e-mail to the parent): a person always decides, even with the automatic use of proposals on.</summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Invoice";

    public override bool Creates => true;

    public override IReadOnlyList<McpProposalField> Fields { get; } = [new("amount", "Přijatá částka"), new("paidAt", "Den přijetí platby")];

    protected override async Task<(RecordPaymentRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (invoice, error, status) = await ownership.OwnInvoiceAsync(targetId, caller, cancellationToken);
        return invoice is null
            ? (null, null, error, status)
            : (new RecordPaymentRequest { Amount = invoice.AmountDue }, $"Faktura {invoice.InvoiceNumber} (zbývá uhradit {invoice.AmountDue:0.##} {invoice.Currency})", null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, RecordPaymentRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await payments.RecordManualPaymentAsync(targetId!.Value, caller.UserId, request.Amount, request.PaidAt, caller.IsAdmin, cancellationToken);
        return response is null ? (null, error, status) : (response.PaymentId, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => "/organizer/invoices";
}

/// <summary>
/// The invoices of approved applications of an event with an issue date and a due date the assistant chose (D-123, D-121): the dates stand in the invoice, the e-mail and the PDF of every family.
/// <see cref="IInvoiceIssuingService.GenerateBulkInvoicesAsync"/> makes them when the organizer clicks; an application that cannot be invoiced is reported there, as in the application.
/// </summary>
public sealed class InvoiceGenerationProposalKind(IInvoiceIssuingService issuing, McpProposalOwnership ownership) : McpProposalKind<BulkGenerateInvoiceRequest>
{
    public const string Code = "invoice_generation";

    public override string Kind => Code;

    public override string Title => "Vystavení faktur";

    /// <summary>Invoices: a person always issues them, even with the automatic use of proposals on.</summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Camp";

    public override bool Creates => true;

    public override IReadOnlyList<McpProposalField> Fields { get; } =
    [
        new("applicationIds", "Počet přihlášek k fakturaci", IsCount: true),
        new("issueDate", "Datum vystavení"),
        new("dueDate", "Datum splatnosti"),
    ];

    protected override async Task<(BulkGenerateInvoiceRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        return camp is null ? (null, null, error, status) : (new BulkGenerateInvoiceRequest(), camp.Name, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, BulkGenerateInvoiceRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await issuing.GenerateBulkInvoicesAsync(targetId!.Value, caller.UserId, caller.IsAdmin, request, cancellationToken);
        if (response is null)
        {
            return (null, error, status);
        }

        // Nothing was invoiced: the proposal stays waiting, with the reason of the first application, so the organizer sees why.
        return response.Results.Any(r => r.Success) ? (null, null, 200) : (null, response.Results.FirstOrDefault()?.Error ?? "Žádnou fakturu se nepodařilo vystavit.", 409);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=invoices" : null;
}
