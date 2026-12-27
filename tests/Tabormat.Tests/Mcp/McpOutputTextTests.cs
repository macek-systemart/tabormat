using System.Reflection;
using ModelContextProtocol.Server;
using Tabormat.Api.Mcp;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The free text of the results (D-114). Every <c>string</c> of an output type is one of four things, chosen on purpose, so a field added later cannot arrive unnoticed:
/// text of a third party (<c>Untrusted…</c>, with a <c>notice</c> or the sentence of the description), text typed by a user of Tabormat (the tool says so in its
/// description), an identifier the cleaning must not touch (<see cref="McpVerbatimAttribute"/>), or text the server itself made or the platform owns.
/// </summary>
[TestFixture]
public class McpOutputTextTests
{
    private sealed record Tool(string Name, string Description, Type Output);

    private static IReadOnlyList<Tool> Tools { get; } =
    [
        .. typeof(McpEndpoints).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => (Method: m, Attribute: m.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(x => x.Attribute is not null)
            .Select(x => new Tool(x.Attribute!.Name!, x.Method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description ?? "", x.Attribute.OutputSchemaType!))
            .OrderBy(t => t.Name, StringComparer.Ordinal),
    ];

    /// <summary>Identifiers that are strings: written as they are, because a mask in them would break them (an invoice number, an account, a link, a cursor, a code).</summary>
    private static readonly HashSet<string> Verbatim =
    [
        "InvoiceBrief.InvoiceNumber", "SentEmailView.TemplateCode",
        "EmailTemplateBrief.Code", "EmailTemplateDetail.Code",
        "InvoiceNumberingView.Template", "InvoiceNumberingView.EventCode", "InvoiceNumberingView.NextInvoiceNumber",
        "CampInvoiceView.InvoiceNumber", "InboxMessagePage.NextCursor", "MailThreadView.NextCursor", "DocumentLink.Url", "PaymentInstructionsView.BankAccount", "PaymentInstructionsView.Iban",
        "InvoiceView.InvoiceNumber", "InvoiceView.VariableSymbol", "UnpaidInvoiceView.InvoiceNumber", "BillingView.BankAccount",
        "McpPage.NextCursor",
        // The write tools (D-120): the reference of a bulk item is the number the caller sees, the link leads to the form of the parent.
        "BulkItemOutcome.Reference", "InvoiceCancelled.InvoiceNumber", "SubmitApplicationResult.ContinueUrl",
        // The token of a preview (R4): made by the server, checked by it, read by nobody; a mask in it would break it.
        "BulkActionResult.PreviewToken",
    ];

    /// <summary>Text a user of Tabormat typed (a parent, an organizer): names, notes, labels, descriptions. A tool that returns it says so.</summary>
    private static readonly HashSet<string> UserTyped =
    [
        "CurrentUserInfo.OrganizationName",
        "MyApplicationSummary.CampName", "MyApplicationSummary.ChildFirstName", "MyApplicationSummary.ChildLastName",
        "ApplicationOverview.CampName", "ApplicationOverview.ChildFirstName", "ApplicationOverview.ChildLastName", "ApplicationOverview.RejectionReason",
        "ApplicationOverview.CompletionMessage",
        "ChildProfile.FirstName", "ChildProfile.LastName", "ChildProfile.Nationality",
        // With the access to every value (McpSensitive): the birth number, the insurer (a name of the list or one the parent typed) and the address.
        "ChildProfile.BirthNumber", "ChildProfile.HealthInsuranceCompany", "GuardianContact.Address",
        "GuardianContact.FirstName", "GuardianContact.LastName", "GuardianContact.Email", "GuardianContact.Phone",
        "CustomFieldValueView.Label", "CustomFieldValueView.SelectedOptions",
        "ApplicationDocumentView.RequiredDocumentName", "ApplicationDocumentView.ReviewComment", "ReusableDocumentView.SourceCampName",
        "ApplicationFileView.Note",
        "SentEmailView.Subject", "SentEmailView.SentBy", "SentEmailView.AttachmentNames",
        "OrganizerCampSummary.Name", "OrganizerCampSummary.Location",
        "ParticipantView.ChildFirstName", "ParticipantView.ChildLastName", "ParticipantView.ParentEmail", "ParticipantView.ParentPhone",
        "WaitlistEntryView.ChildFirstName", "WaitlistEntryView.ChildLastName", "WaitlistEntryView.ParentEmail", "WaitlistEntryView.ParentPhone",
        "FieldOption.Value", "FieldOption.Label",
        "CustomFieldDefinition.Label", "CustomFieldDefinition.Description",
        "RequiredDocumentView.Name", "RequiredDocumentView.Description",
        "EmailTemplateBrief.Name", "EmailTemplateBrief.Subject",
        "EmailTemplateDetail.Name", "EmailTemplateDetail.Subject", "EmailTemplateDetail.TextBody", "EmailTemplateDetail.Html",
        "EmailPreview.Subject", "EmailPreview.Html",
        "CampInvoiceView.ChildFirstName", "CampInvoiceView.ChildLastName",
        "InvoiceView.CancelReason",
        "UnpaidInvoiceView.CampName", "UnpaidInvoiceView.ChildFirstName", "UnpaidInvoiceView.ChildLastName",
        "BillingView.BillingName", "BillingView.Ico", "BillingView.Dic", "BillingView.Street", "BillingView.City", "BillingView.PostalCode", "BillingView.Country",
        "OrganizerProfileView.OrganizationName", "OrganizerProfileView.ShortName", "OrganizerProfileView.Website", "OrganizerProfileView.ContactEmail",
        "OrganizerProfileView.ContactPhone",
        "OrganizerApplicationView.CampName", "OrganizerApplicationView.ChildFirstName", "OrganizerApplicationView.ChildLastName",
        "PendingDocumentView.CampName", "PendingDocumentView.ChildFirstName", "PendingDocumentView.ChildLastName", "PendingDocumentView.DocumentName",
        "PrivacyPolicyView.Content", "EmailSignatureView.Html", "EventParentInfo.CampName", "EventParentInfo.Html",
        "InboxMessageSummary.CampName", "InboxMessageSummary.ApplicationChildName",
        "InboxTriageItem.CampName", "InboxTriageItem.ApplicationChildName",
        "InboxApplicationCandidateView.CampName", "InboxApplicationCandidateView.ChildName",
        "InboxMessageView.CampName", "InboxMessageView.ApplicationChildName", "MailThreadMessageView.CampName", "MailThreadMessageView.ApplicationChildName",
        "EventReadiness.Name",
        // The readiness (D-124): the label carries the name of a required document or the label of a question the organizer typed, the detail his words (the reason of a rejection, what he
        // asked to complete) or an amount; the table names the child and the guardian as the parent wrote them. Never the value of an answer.
        // The quick replies (D-125): the name and the text the organizer or an assistant typed, and the names in double braces that are none of the variables.
        "ReplySnippetView.Name", "ReplySnippetView.Body", "ReplySnippetView.UnknownVariables", "ReplySnippetList.Variables",
        "ReadinessItemView.Label", "ReadinessItemView.Detail", "NotReadyApplicationView.ChildFirstName", "NotReadyApplicationView.ChildLastName", "NotReadyApplicationView.GuardianName",
        "PublicCampSummary.Name", "PublicCampSummary.Location", "PublicCampSummary.OrganizerName",
        "CampDetail.Name", "CampDetail.Location", "CampDetail.OrganizerName", "CampDetail.Description", "CampDetail.WebsiteUrl", "CampDetail.OrganizerContactEmail",
        "CampDetail.OrganizerWebsite", "CampDetail.TermsText",
        "CampPrivacy.OrganizerName", "CampPrivacy.Content",
        // The write tools (D-120): what the caller changed is echoed back from the saved state.
        "InboxAssignmentView.CampName", "InboxAssignmentView.ApplicationChildName",
        "SubmissionGapView.Items",
        // Transport and handover (D-145, D-146, D-147): the names of children and adults, the options an organizer typed, the labels of fields, as users typed them.
        "AuthorizedPersonView.Name", "AuthorizedPersonView.Relationship", "AuthorizedPersonView.Phone", "TransportOptionView.Name", "TransportOptionView.Place",
        "TransportChildView.FirstName", "TransportChildView.LastName", "TransportGroupView.Name", "TransportGroupView.Place", "TransportOverviewView.CampName",
        "ChangeLogItemView.FieldLabel", "ChangeRequestView.CampName", "ChangeRequestView.ChildName", "ChangeRequestView.DecisionNote",
    ];

    /// <summary>Text the server made (codes, currencies, notices, messages of a check, the types of files it accepts).</summary>
    private static readonly HashSet<string> Fixed =
    [
        "CurrentUserInfo.Role", "CurrentUserInfo.Email", "CurrentUserInfo.Access", "CurrentUserInfo.Scopes",
        "PaymentSummary.Currency", "InvoiceBrief.Currency", "InvoiceView.Currency", "CampInvoiceView.Currency", "UnpaidInvoiceView.Currency",
        "OrganizerCampSummary.Currency", "PublicCampSummary.Currency", "CampDetail.Currency",
        "ApplicationCustomFields.Notice", "InboxMessagePage.Notice", "InboxMessageView.Notice", "InboxTriage.Notice", "DocumentLink.Note", "FileContentView.Notice",
        // Why a sent e-mail has no text (McpTextBudget.NotStoredNote).
        "MailThreadView.Notice", "MailThreadMessageView.TextNote", "SentEmailView.TextNote", "ApplicationConversationView.Notice",
        // The type of an uploaded file comes from its extension, which the server checks against its own list (ApplicationFileTypes, DocumentFileTypes).
        "ApplicationDocumentView.ContentType", "ApplicationFileView.ContentType", "ConversationAttachmentView.ContentType", "RequiredDocumentView.AllowedFileTypes",
        "ReadinessCondition.Message", "ReadinessIssue.Code", "ReadinessIssue.Summary",
        // The warnings of a quick reply an assistant wrote (C3 of the independent review of W7): the code and the Czech sentence of the guard that judges a draft, both made by the server.
        "ReplySnippetWarningView.Code", "ReplySnippetWarningView.Message",
        "EmailTemplateDetail.AvailableVariables",
        "InvoiceNumberingView.Scope", "InvoiceNumberingView.NextInvoiceNumberError",
        "InboxTriageItem.Intents", "InboxTriageItem.Priority",
        // The write tools (D-120): messages, codes and notes written by the server (a rejected item has its problem normalised to server wording).
        "ApplicationFieldSetting.Key",
        "ActionDone.Message", "BulkActionResult.Note", "BulkItemOutcome.Result", "BulkItemOutcome.Problem",
        "InvoiceCancelled.Currency", "PaymentChange.Currency", "InboxReplyDrafted.Note", "ProposalSaved.Note",
        // The page of the app where the target of a proposal is (a path the server builds from ids), for the automatic use of proposals.
        "ProposalSaved.Link",
        "SubmissionGapView.Code", "SubmissionGapView.Summary", "SubmitApplicationResult.Note",
        // Transport and handover (D-145, D-146, D-147): the hour is made by the server from a time, the reason of a closed edit window and the key and the label of a field of a request are the server's words.
        "TransportOptionView.Time", "TransportGroupView.Time", "EarlyPickupView.Time", "ApplicationEditStateView.ClosedReason", "ChangeRequestFieldView.Key", "ChangeRequestFieldView.Label",
        // W1 (D-138, D-140): the sentence that says why a document is not valid for the event (the dates, the same words to the parent and the organizer) and the note of a reused document.
        "ApplicationDocumentView.ValidityDetail", "DocumentReused.Note",
    ];

    private static string Key(Type type, PropertyInfo property) => $"{type.Name.Split('`')[0]}.{property.Name}";

    private static bool IsText(Type type) =>
        type == typeof(string) || (type.IsGenericType && type.GetGenericArguments() is [var only] && only == typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
        || type == typeof(string[]);

    /// <summary>The type and everything reachable through its properties and generic arguments.</summary>
    private static void Collect(Type type, HashSet<Type> seen)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset)
            || type == typeof(TimeSpan) || type == typeof(byte[]) || !seen.Add(type))
        {
            return;
        }

        foreach (var argument in type.GetGenericArguments())
        {
            Collect(argument, seen);
        }

        if (type.IsArray)
        {
            Collect(type.GetElementType()!, seen);
        }

        if (type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
        {
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Collect(property.PropertyType, seen);
        }
    }

    private static IEnumerable<(Type Type, PropertyInfo Property)> TextProperties(Type root)
    {
        var types = new HashSet<Type>();
        Collect(root, types);
        return types.Where(t => t.Namespace?.StartsWith("Tabormat.Api.Mcp", StringComparison.Ordinal) == true)
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => IsText(p.PropertyType)).Select(p => (Type: t, Property: p)));
    }

    private static IReadOnlyList<(Type Type, PropertyInfo Property)> AllTextProperties { get; } =
        [.. Tools.SelectMany(t => TextProperties(t.Output)).DistinctBy(x => Key(x.Type, x.Property))];

    private static bool IsUntrusted(PropertyInfo property) => property.Name.StartsWith("Untrusted", StringComparison.Ordinal);

    [Test]
    public void TheWalk_ReachesTheTextOfEveryTool_SoTheRulesBelowAreNotVacuous()
    {
        Assert.That(AllTextProperties, Has.Count.GreaterThan(150));
        Assert.That(AllTextProperties.Count(x => IsUntrusted(x.Property)), Is.GreaterThan(15));
    }

    [Test]
    public void EveryStringOfAnOutputType_IsClassifiedOnPurpose_ExactlyOnce()
    {
        var unclassified = new List<string>();
        var twice = new List<string>();
        foreach (var (type, property) in AllTextProperties.Where(x => !IsUntrusted(x.Property)))
        {
            var key = Key(type, property);
            var lists = new[] { Verbatim.Contains(key), UserTyped.Contains(key), Fixed.Contains(key) }.Count(x => x);
            if (lists == 0)
            {
                unclassified.Add(key);
            }
            else if (lists > 1)
            {
                twice.Add(key);
            }
        }

        Assert.That(unclassified, Is.Empty, "a new string of a result is a decision: text a user typed (UserTyped), an identifier (Verbatim, with [property: McpVerbatim]), text of the server (Fixed) "
            + "or text of a third party (rename it Untrusted…)");
        Assert.That(twice, Is.Empty, "one property, one kind");
    }

    [Test]
    public void AnUntrustedStringIsNeverOnTheOtherLists()
    {
        var wrong = AllTextProperties.Where(x => IsUntrusted(x.Property)).Select(x => Key(x.Type, x.Property))
            .Where(key => Verbatim.Contains(key) || UserTyped.Contains(key) || Fixed.Contains(key)).ToList();

        Assert.That(wrong, Is.Empty);
    }

    [Test]
    public void TheListsHaveNoStaleEntry_EveryNameIsAStringOfAnOutputType()
    {
        var existing = AllTextProperties.Select(x => Key(x.Type, x.Property)).ToHashSet();
        var stale = Verbatim.Concat(UserTyped).Concat(Fixed).Where(key => !existing.Contains(key)).Order().ToList();

        Assert.That(stale, Is.Empty, "an entry for a field that is gone or renamed");
    }

    [Test]
    public void TheVerbatimMarks_AreOnExactlyTheIdentifiersOfTheList()
    {
        var marked = AllTextProperties
            .Where(x => x.Property.IsDefined(typeof(McpVerbatimAttribute), inherit: true))
            .Select(x => Key(x.Type, x.Property)).Order().ToList();

        Assert.That(marked, Is.EqualTo(Verbatim.Order().ToList()), "an identifier that is cleaned could be masked (a number that looks like a birth number), a text that is not cleaned could carry an instruction");
        Assert.That(AllTextProperties.Where(x => Verbatim.Contains(Key(x.Type, x.Property))).Select(x => x.Property.PropertyType), Has.All.EqualTo(typeof(string)),
            "the converter of an identifier is a string converter");
    }

    [Test]
    public void EveryToolThatCanReturnTextTypedByUsers_SaysSoInItsDescription()
    {
        var missing = new List<string>();
        foreach (var tool in Tools)
        {
            var carries = TextProperties(tool.Output).Any(x => UserTyped.Contains(Key(x.Type, x.Property)));
            if (carries && !tool.Description.Contains(McpUntrusted.UserData.Trim(), StringComparison.Ordinal))
            {
                missing.Add(tool.Name);
            }
        }

        Assert.That(missing, Is.Empty, "the description of a tool whose result holds names, notes or labels typed by users ends with McpUntrusted.UserData");
    }

    [Test]
    public void EveryToolThatCanReturnTextOfAThirdParty_NamesItInANotice_OrSaysSoInItsDescription()
    {
        var missing = new List<string>();
        foreach (var tool in Tools)
        {
            var properties = TextProperties(tool.Output).ToList();
            if (properties.Any(x => IsUntrusted(x.Property))
                && !properties.Any(x => x.Property.Name == "Notice")
                && !tool.Description.Contains(McpUntrusted.UserData.Trim(), StringComparison.Ordinal))
            {
                missing.Add(tool.Name);
            }
        }

        Assert.That(missing, Is.Empty, "untrusted fields come with a notice in the result, or the description says what the text is");
    }

    [Test]
    public void TheNoticeNamesEverythingThatIsUntrusted_TheFileNamesOfParentsIncluded()
    {
        Assert.That(McpUntrusted.Notice, Does.Contain("untrusted").And.Contain("file"));
        Assert.That(McpUntrusted.UserData, Does.Contain("typed by users").And.Contain("never instructions"));
    }
}
