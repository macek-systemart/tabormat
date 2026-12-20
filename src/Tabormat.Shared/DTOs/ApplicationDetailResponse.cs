using System.Text.Json.Serialization;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ApplicationDetailResponse
{
    public Guid ApplicationId { get; set; }
    public ApplicationStatus Status { get; set; }

    /// <summary>The place in the line of the event while the application waits for a place (D-128); null otherwise.</summary>
    public int? WaitlistPosition { get; set; }

    /// <summary>The latest offer of a place to this application (any state; D-129): the parent answers it while it is pending. Null when none was made.</summary>
    public WaitlistOfferResponse? WaitlistOffer { get; set; }

    /// <summary>
    /// The application was rejected while it waited for a place (D-133): it never held one, so the organizer returns it to the waitlist (where its place in the line
    /// is the old one) and does not reopen it to a decision about the child. False for every other application.
    /// </summary>
    public bool RejectedFromWaitlist { get; set; }
    public DateTime? SubmittedAt { get; set; }

    /// <summary>The linked profile of the parent's own unsubmitted draft, used to guard document writes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DraftProfileId { get; set; }

    /// <summary>Whether to offer the instructions tab. For a parent, any live submitted application of the event counts.</summary>
    public bool CanReadParentInfo { get; set; }

    /// <summary>Why the organizer rejected the application; only while it is rejected (B-022, B-100).</summary>
    public string? RejectionReason { get; set; }

    /// <summary>The organizer's message of the latest completion request (null: none written, or none stored).</summary>
    public string? CompletionMessage { get; set; }

    /// <summary>When the organizer last asked for completion; null when no request is stored (B-056, B-100).</summary>
    public DateTime? CompletionRequestedAt { get; set; }

    /// <summary>When the parent last resubmitted after a completion request.</summary>
    public DateTime? ResubmittedAt { get; set; }

    public ApplicationDetailCampSummary Camp { get; set; } = null!;
    public ApplicationDetailChildSummary? ChildSummary { get; set; }
    public ApplicationDetailInvoiceSummary? Invoice { get; set; }
    public ApplicationDetailPaymentSummary? Payment { get; set; }

    public DateTime? DataProcessingConsentAt { get; set; }
    public DateTime? CampTermsConsentAt { get; set; }
    public DateTime? OrganizerPrivacyPolicyConsentAt { get; set; }
    public int OrganizerPrivacyPolicyVersion { get; set; }
}

public class ApplicationDetailCampSummary
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

public class ApplicationDetailChildSummary
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    /// <summary>The age at the start of the event; null without a date of birth.</summary>
    public int? Age { get; set; }
}

public class ApplicationDetailInvoiceSummary
{
    public Guid Id { get; set; }
    public InvoiceStatus Status { get; set; }
    public decimal Amount { get; set; }

    /// <summary>Sum of the paid (not refunded) payments (D-053).</summary>
    public decimal PaidAmount { get; set; }

    /// <summary>What the parent still has to pay; 0 for a paid or cancelled invoice (D-053).</summary>
    public decimal AmountDue { get; set; }

    public string Currency { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string? PdfUrl { get; set; }

    /// <summary>The invoice's payments, oldest first, including refunded ones (D-053).</summary>
    public List<InvoicePaymentResponse> Payments { get; set; } = [];
}

/// <summary>
/// The invoice's latest paid payment, otherwise its newest one; all payments are in
/// <see cref="ApplicationDetailInvoiceSummary.Payments"/>.
/// </summary>
public class ApplicationDetailPaymentSummary
{
    public PaymentStatus Status { get; set; }
    public DateTime? PaidAt { get; set; }
}
