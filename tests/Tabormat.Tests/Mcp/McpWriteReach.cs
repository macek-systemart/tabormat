namespace Tabormat.Tests.Mcp;

/// <summary>What a write tool can do to somebody other than the caller and the organizer (D-120, fourth correction round).</summary>
public enum McpReach
{
    /// <summary>The tool mails nobody but the organizer and changes nothing a parent or the public reads (a mailbox of the organizer, a draft, the own data of a parent).</summary>
    Closed,

    /// <summary>The tool mails somebody other than the organizer, or changes a state a parent or the public reads: the second phase of the sweep of the text channels calls it after the texts of the first one were written.</summary>
    Opens,
}

/// <summary>
/// The classification of every write tool by what it can reach (D-120, fourth correction round): the second phase of the sweep of the text channels (<c>McpTextChannelSweepTests</c> of the
/// integration tests, which links this file) calls every <see cref="McpReach.Opens"/> tool after the first phase wrote a marker into every text argument, so a text written by one call and
/// sent or shown by another is found. The set of tools is read from the code: a write tool that has no entry here fails <c>McpToolCatalogTests</c> (the step gate) until somebody says what it
/// reaches, and the packages of later stages inherit the rule.
/// </summary>
public static class McpWriteReach
{
    public sealed record Entry(McpReach Reach, string Reason);

    private static Entry Closed(string reason) => new(McpReach.Closed, reason);

    private static Entry Opens(string reason) => new(McpReach.Opens, reason);

    private const string OwnApplication = "the caller is the parent: it changes the own application of the caller, which the organizer sees (the organizer is told by the app, not by this tool)";

    private const string ReplySnippet = "the quick replies of the organizer: nobody else reads them and the tool mails nobody; a text reaches a parent only when the organizer inserts it into a message he sends (D-125)";

    private const string Mailbox = "the mailbox of the organizer: nobody else reads it and the tool mails nobody";

    public static readonly IReadOnlyDictionary<string, Entry> All = new Dictionary<string, Entry>(StringComparer.Ordinal)
    {
        ["accept_waitlist_offer"] = Closed(OwnApplication),
        ["assign_inbox_message"] = Closed("the link between a mail and an application is read by the organizer only (GET applications/{id}/emails and list_application_emails are organizer reads)"),
        ["bulk_delete_inbox_messages"] = Closed(Mailbox),
        ["bulk_set_inbox_message_state"] = Closed(Mailbox),
        ["bulk_update_application_status"] = Opens("mails the parent of every application and changes the status the parent reads"),
        ["cancel_application"] = Opens("mails the parent and changes the status the parent reads"),
        ["cancel_invoice"] = Opens("mails the parent and changes the invoice the parent reads"),
        ["create_application_draft"] = Closed(OwnApplication),
        ["create_reply_snippet"] = Closed(ReplySnippet),
        ["decline_waitlist_offer"] = Opens("mails the organizer of the event that the place is free again (a fixed sentence) and changes the state the caller reads in the own application"),
        ["delete_application_document"] = Opens("the organizer deletes what a parent reads in the documents of the application"),
        ["delete_application_draft"] = Closed(OwnApplication),
        ["delete_application_file"] = Opens("the organizer deletes what a parent reads in the files of the application"),
        ["delete_camp"] = Opens("the public detail of the event disappears"),
        ["delete_camp_custom_field"] = Opens("the questions of the event are what a parent answers in the application form"),
        ["delete_camp_email_template"] = Opens("the e-mails to the parents of the event say the default text again"),
        ["delete_camp_required_document"] = Opens("the documents of the event are what a parent uploads in the application form"),
        ["delete_camp_transport_option"] = Opens("the options of transport are what a parent chooses in the application form"),
        ["delete_inbox_message"] = Closed(Mailbox),
        ["delete_reply_snippet"] = Closed(ReplySnippet),
        ["draft_application_conversation_reply"] = Closed("a private draft of the owner; only a person can send it in the application, never an automatic proposal"),
        ["draft_bulk_email"] = Closed("saves a draft of a bulk e-mail the organizer reads in the app; nothing is sent and nothing reaches a parent until a person sends it from the form of the bulk e-mail (D-126)"),
        ["confirm_early_pickup"] = Opens("mails the parent the confirmation of the early pickup and changes what the parent reads in the application"),
        ["generate_invoices"] = Opens("the parent reads the invoice that is made"),
        ["mark_all_inbox_messages_read"] = Closed(Mailbox),
        ["mark_original_presented"] = Opens("changes the state of the original of a document, which the readiness of the application shows (the parent reads it); mails nobody (D-141)"),
        ["mark_original_returned"] = Opens("changes the state of the original of a document, which the readiness of the application shows (the parent reads it); mails nobody (D-141)"),
        ["offer_waitlist_spot"] = Opens("mails the parent the offer of a place and reserves the place the parent reads in the application"),
        ["record_invoice_payment"] = Opens("mails the parent a confirmation and changes the invoice the parent reads"),
        ["refund_invoice_payment"] = Opens("mails the parent and changes the invoice the parent reads"),
        ["propose_event_parent_info"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent until a person clicks Použít (D-123)"),
        ["propose_event_change"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_new_event"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_custom_field"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_required_document"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_event_email_template"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_organizer_profile"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_email_signature"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_invoice_numbering"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_invoice_payment"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_document_issued_date"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123, D-138)"),
        ["propose_invoice_generation"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123)"),
        ["propose_transport_option"] = Closed("saves a proposal the organizer reads in the app; nothing changes and nothing reaches a parent or the public until a person clicks Použít (D-123, D-147)"),
        ["reply_to_inbox_message"] = Closed("saves a draft in the mailbox of the organizer; a person sends it with a click (D-120)"),
        ["reuse_document"] = Opens("mails the parent the confirmation of the organizer (the template of the event) that the document arrived, and the document lands in the documents of the application, which the organizer reviews (D-140)"),
        ["review_application_document"] = Opens("mails the parent and changes the document the parent reads"),
        ["review_change_request"] = Opens("mails the parent and changes the application the parent reads (the approved values are written into it)"),
        ["request_application_correction"] = Closed(OwnApplication),
        ["save_inbox_attachment_as_document"] = Opens("the file lands in the documents of the application, which the parent reads, and the parent is mailed the confirmation that it arrived: the template of the event, no text of the caller (D-139)"),
        ["save_inbox_attachment_as_file"] = Opens("the file lands in the files of the application, which the parent reads"),
        ["send_invoice_reminder"] = Opens("mails the parent a reminder to pay the invoice"),
        ["send_invoices"] = Opens("mails the parent the invoice with its PDF"),
        ["send_missing_documents_reminder"] = Opens("mails the parents of the applications that lack a document the fixed template of the event with the list of what their child lacks (D-142)"),
        ["set_camp_registration_open"] = Opens("opens or closes the registration the public sees"),
        ["set_inbox_message_state"] = Closed(Mailbox),
        ["submit_application"] = Opens("mails the parent the confirmation of the organizer and changes the status the organizer sees"),
        ["update_application_child"] = Closed(OwnApplication),
        ["update_application_custom_fields"] = Closed(OwnApplication),
        ["update_application_guardians"] = Closed(OwnApplication),
        ["update_application_logistics"] = Opens("the organizer sets the transport the parent reads in the application; a parent changes the own application"),
        ["update_application_handover"] = Closed(OwnApplication),
        ["update_application_status"] = Opens("mails the parent and changes the status the parent reads"),
        ["update_camp_custom_field"] = Opens("the questions of the event are what a parent answers in the application form"),
        ["update_camp_required_document"] = Opens("the documents of the event are what a parent uploads in the application form"),
        ["update_reply_snippet"] = Closed(ReplySnippet),
    };
}
