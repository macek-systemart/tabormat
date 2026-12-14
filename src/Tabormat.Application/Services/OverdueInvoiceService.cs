using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Logging;

namespace Tabormat.Application.Services;

/// <summary>
/// Daily job logic: marks sent and partially paid invoices (D-053) whose due date has passed as Overdue; an overdue
/// invoice keeps its payments (<c>Invoice.PaidAmount</c>) and stays Overdue until it is settled. Payment reminders are
/// sent only manually by the organizer (InvoiceDeliveryService.SendReminderAsync, TASK-107); there are no automatic
/// reminders.
/// </summary>
public class OverdueInvoiceService : IOverdueInvoiceService
{
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly ILogger<OverdueInvoiceService> _logger;
    private readonly TimeProvider _timeProvider;

    public OverdueInvoiceService(
        IInvoiceRepository invoiceRepository,
        ILogger<OverdueInvoiceService> logger,
        TimeProvider timeProvider)
    {
        _invoiceRepository = invoiceRepository;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task<int> ProcessOverdueInvoicesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            // The due date is a calendar day in Prague: the parent can pay during the whole day, so an invoice is
            // overdue only from the next Prague day on (due date < start of today in Prague).
            var startOfTodayUtc = PragueTime.StartOfDayUtc(PragueTime.ToPragueDate(now));
            var overdueInvoices = await _invoiceRepository.GetSentInvoicesBeforeDueDateAsync(startOfTodayUtc, cancellationToken);

            if (overdueInvoices.Count == 0)
            {
                _logger.LogInformation("No overdue invoices found.");
                return 0;
            }

            foreach (var invoice in overdueInvoices)
            {
                invoice.Status = InvoiceStatus.Overdue;
                invoice.UpdatedAt = now;
            }

            await _invoiceRepository.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Marked {Count} invoice(s) as overdue.", overdueInvoices.Count);
            return overdueInvoices.Count;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing overdue invoices.");
            return 0;
        }
    }
}
