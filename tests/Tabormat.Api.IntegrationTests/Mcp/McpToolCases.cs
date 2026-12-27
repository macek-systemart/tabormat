using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>Who a call of a tool is refused when it names a resource of tenant A (D-113): the others of the roles the tool is for, or only the organizers among them, or nobody.</summary>
public enum Refusal
{
    /// <summary>
    /// The answer is not about a tenant (the catalog, the own profile of the caller), or it is what the REST API shows to every signed-in user (the questions and the
    /// required documents of an event, which the application form needs): a stranger gets an answer of his own, or the public one.
    /// </summary>
    Nobody,

    /// <summary>A parent or an organizer who is not a party of the application, invoice or mail: not found.</summary>
    StrangersOfAnyRole,

    /// <summary>An organizer who does not run the event: not found. A parent may read what the public event shows.</summary>
    OrganizerStrangers,

    /// <summary>
    /// A bulk tool (D-120): an organizer who does not own the targets gets an ordinary preview in which every item "would fail" with the text of an id that does not exist,
    /// and nothing is changed; the call itself is not an error because the other targets of a list may be his.
    /// </summary>
    OrganizerStrangersAsMissingItems,
}

/// <summary>
/// What a call of one tool is made with (D-113): the arguments that point it at the resources of tenant A, and what the answer of the owner has to contain, so a sweep
/// of every tool proves something (an empty answer or a refusal would pass a test that only looks for what is missing). A tool without an entry fails
/// <see cref="McpToolCases.EveryToolHasAnEntry"/> the moment it is added; a tool may have more than one (<see cref="McpToolCases.Variants"/>: the other arguments it takes, the
/// other resources it can be pointed at).
/// </summary>
/// <param name="Tool">The name of the tool.</param>
/// <param name="Arguments">The arguments; the flag asks for <c>detail=full</c> where the tool has the switch.</param>
/// <param name="Marker">A text the answer of the owner contains: an id, a name, a value of the data (never the name of a property: it is in every answer, an empty one too).</param>
/// <param name="Refusal">Who is refused the resource of tenant A.</param>
/// <param name="Check">What the answer of the owner says in its structured content when it is a number or a flag and has no text to look for (the marker is then empty).</param>
/// <param name="Writes">The call changes data (a write tool of M3): the sweeps then call it once per actor with <paramref name="FreshArguments"/>, a target made for that one call.</param>
/// <param name="FreshArguments">The arguments of a write call, made of a target no other call touches (a shared world would show the second call a changed one). The actor is the one who
/// will call: a tool that both a parent and an organizer may call (a document of an application) needs the target of that kind, always one of tenant A.</param>
/// <param name="SkipSweepBecause">Why the sweeps of the owner and the stranger leave the case to a test of its own (a call that cannot succeed twice for the same user): a reason somebody can weigh.</param>
public sealed record McpToolCase(
    string Tool,
    Func<McpReadWorld, bool, object> Arguments,
    Func<McpReadWorld, Actor, string> Marker,
    Refusal Refusal = Refusal.Nobody,
    Action<McpReadWorld, Actor, JsonNode>? Check = null,
    bool Writes = false,
    Func<McpReadWorld, Actor, Task<object>>? FreshArguments = null,
    string? SkipSweepBecause = null)
{
    /// <summary>The arguments of one call: a write call gets a target of its own, a read call the shared world.</summary>
    public async Task<object> ArgumentsAsync(McpReadWorld world, bool full, Actor actor = Actor.Anonymous) =>
        Writes ? await (FreshArguments ?? throw new InvalidOperationException($"{Tool}: a write case needs a target of its own.")).Invoke(world, actor) : Arguments(world, full);

    /// <summary>The details a sweep asks for: a read call in both, a write call once (the second call would find the target changed).</summary>
    public IReadOnlyList<bool> Details => Writes ? [false] : [false, true];
}

/// <summary>The roles of a tool of the server read from its attributes, and the arguments of every tool of the read catalog.</summary>
public static class McpToolCases
{
    /// <param name="Name">The name of the tool.</param>
    /// <param name="RolePolicy">The role policy of the tool; null for the tools every signed-in user may call.</param>
    /// <param name="ReadOnly">Whether the tool only reads.</param>
    /// <param name="Parameters">The names of the parameters the client sets (not the caller, not the cancellation).</param>
    /// <param name="OptionalParameters">The ones of them with a default.</param>
    public sealed record ToolRoles(string Name, string? RolePolicy, bool ReadOnly, IReadOnlyList<string> Parameters, IReadOnlyList<string> OptionalParameters);

    /// <summary>The tools the server registers, with their role policy, read from the code (the test tools of the integration project are not among them).</summary>
    public static IReadOnlyList<ToolRoles> Registered { get; } =
    [
        .. typeof(McpEndpoints).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => (Attribute: m.GetCustomAttribute<McpServerToolAttribute>(), Method: m))
            .Where(x => x.Attribute is not null)
            .Select(x =>
            {
                var parameters = x.Method.GetParameters().Where(p => p.ParameterType != typeof(System.Security.Claims.ClaimsPrincipal) && p.ParameterType != typeof(CancellationToken)).ToList();
                return new ToolRoles(
                    x.Attribute!.Name!,
                    x.Method.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Policy ?? "").SingleOrDefault(McpPolicies.RolePolicies.Contains),
                    x.Attribute.ReadOnly,
                    [.. parameters.Select(p => p.Name!)],
                    [.. parameters.Where(p => p.HasDefaultValue).Select(p => p.Name!)]);
            })
            .OrderBy(t => t.Name, StringComparer.Ordinal),
    ];

    /// <summary>The prompts the server registers.</summary>
    public static readonly string[] Prompts = ["prepare_departure", "process_new_mail", "who_is_not_ready"];

    /// <summary>The actors the role policy of a tool lets in.</summary>
    public static IReadOnlyList<Actor> ActorsOf(string? rolePolicy) => rolePolicy switch
    {
        McpPolicies.Parent => [Actor.ParentA, Actor.ParentB],
        McpPolicies.Organizer => [Actor.OrganizerA, Actor.OrganizerB],
        McpPolicies.ParentOrOrganizer => [Actor.ParentA, Actor.ParentB, Actor.OrganizerA, Actor.OrganizerB],
        _ => [Actor.ParentA, Actor.ParentB, Actor.OrganizerA, Actor.OrganizerB, Actor.Admin],
    };

    public static readonly Actor[] Signed = [Actor.ParentA, Actor.ParentB, Actor.OrganizerA, Actor.OrganizerB, Actor.Admin];

    private static McpToolCase Case(string tool, Func<McpReadWorld, bool, object> arguments, Func<McpReadWorld, Actor, string> marker, Refusal refusal = Refusal.Nobody) =>
        new(tool, arguments, marker, refusal);

    private static McpToolCase Fixed(string tool, Func<McpReadWorld, object> arguments, Func<McpReadWorld, string> marker, Refusal refusal = Refusal.Nobody) =>
        new(tool, (w, _) => arguments(w), (w, _) => marker(w), refusal);

    /// <summary>A case of a tool whose answer is a number or a flag: <paramref name="check"/> says what it must be.</summary>
    private static McpToolCase Checked(string tool, Func<McpReadWorld, object> arguments, Action<McpReadWorld, JsonNode> check, Refusal refusal = Refusal.Nobody) =>
        new(tool, (w, _) => arguments(w), (_, _) => string.Empty, refusal, (w, _, node) => check(w, node));

    private static string Detail(bool full) => full ? "full" : "concise";

    private static void AtLeast(JsonNode node, string property, int minimum) =>
        Assert.That(node[property]?.GetValue<int>(), Is.GreaterThanOrEqualTo(minimum), $"{property} in {node.ToJsonString()}");

    private static void NotEmpty(JsonNode node, string property) =>
        Assert.That(node[property]?.GetValue<string>(), Is.Not.Null.And.Not.Empty, $"{property} in {node.ToJsonString()}");

    /// <summary>One entry per tool of the read catalog; the key is the name of the tool.</summary>
    public static IReadOnlyDictionary<string, McpToolCase> Cases { get; } = new[]
    {
        Case("get_current_user", (_, _) => new { }, (w, actor) => w.SessionOf(actor).Email),

        Fixed("list_my_applications", _ => new { }, w => w.ApplicationId.ToString()),
        Fixed("get_application_conversation", w => new { applicationId = w.MarkedApplicationId }, w => w.ConversationAttachmentId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("list_application_conversations", _ => new { }, w => w.MarkedApplicationId.ToString()),
        Checked("get_application_conversation_counts", _ => new { }, (_, n) => AtLeast(n, "needsReply", 1)),
        Case("get_application", (w, full) => new { applicationId = w.MarkedApplicationId, detail = Detail(full) }, (w, _) => w.MarkedApplicationId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_application_child", w => new { applicationId = w.MarkedApplicationId }, _ => McpReadWorld.MarkedChildFirstName, Refusal.StrangersOfAnyRole),
        Fixed("get_application_guardians", w => new { applicationId = w.MarkedApplicationId }, _ => "Testovací", Refusal.StrangersOfAnyRole),
        Fixed("get_application_consents", w => new { applicationId = w.MarkedApplicationId }, w => w.MarkedApplicationId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_application_custom_fields", w => new { applicationId = w.MarkedApplicationId }, _ => McpReadWorld.OrdinaryAnswerMarker, Refusal.StrangersOfAnyRole),
        Fixed("list_application_documents", w => new { applicationId = w.ApplicationId }, _ => "potvrzeni.pdf", Refusal.StrangersOfAnyRole),
        Checked("list_reusable_documents", w => new { applicationId = w.MarkedApplicationId }, (_, n) => Assert.That(n["items"], Is.Not.Null, n.ToJsonString()), Refusal.StrangersOfAnyRole),
        Case("list_application_files", (w, full) => new { applicationId = w.ApplicationId, detail = Detail(full) }, (_, _) => "posudek.pdf", Refusal.StrangersOfAnyRole),
        // Off without the access to every value (McpToolSwitches.NeedsAllData): its sweeps are in McpAllDataTests.
        Fixed("get_file_content", w => new { source = "ApplicationDocument", fileId = w.MarkedDocumentId, applicationId = w.MarkedApplicationId }, w => w.MarkedDocumentId.ToString(), Refusal.StrangersOfAnyRole),
        Case("list_application_emails", (w, full) => new { applicationId = w.ApplicationId, detail = Detail(full) }, (_, _) => "application_confirmed", Refusal.StrangersOfAnyRole),

        Fixed("list_organizer_camps", _ => new { }, w => w.CampId.ToString()),
        Case("list_camp_participants", (w, full) => new { campId = w.CampId, detail = Detail(full) }, (w, _) => w.ApplicationId.ToString(), Refusal.OrganizerStrangers),
        new McpToolCase("list_waitlist", (w, full) => new { campId = w.CampId, detail = Detail(full) }, (_, _) => string.Empty, Refusal.OrganizerStrangers, (_, _, n) => AtLeast(n, "capacity", 1)),
        Fixed("list_camp_custom_fields", w => new { campId = w.CampId }, w => w.SensitiveFieldId.ToString()),
        Fixed("list_camp_required_documents", w => new { campId = w.CampId }, w => w.RequiredDocumentId.ToString()),
        Fixed("get_registration_readiness", w => new { campId = w.CampId }, _ => "PrivacyPolicy", Refusal.OrganizerStrangers),
        Case("get_camp_email_templates", (w, full) => new { campId = w.CampId, detail = Detail(full) }, (w, _) => w.TemplateCode, Refusal.OrganizerStrangers),
        Fixed("preview_camp_email_template", w => new { campId = w.CampId, templateCode = w.TemplateCode }, _ => "Děkujeme za přihlášku", Refusal.OrganizerStrangers),
        Checked("get_invoice_numbering", w => new { campId = w.CampId }, (_, n) => NotEmpty(n, "nextInvoiceNumber"), Refusal.OrganizerStrangers),
        Case("list_camp_invoices", (w, full) => new { campId = w.CampId, detail = Detail(full) }, (w, _) => w.InvoiceId.ToString(), Refusal.OrganizerStrangers),

        Fixed("find_application", w => new { query = McpReadWorld.MarkedChildLastName, campId = w.CampId }, w => w.MarkedApplicationId.ToString()),
        Fixed("triage_inbox", _ => new { }, w => w.InboxEmailId.ToString()),
        Fixed("get_event_readiness", w => new { campId = w.CampId }, w => w.CampId.ToString(), Refusal.OrganizerStrangers),
        Fixed("get_application_readiness", w => new { applicationId = w.ApplicationId }, w => w.ApplicationId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("list_applications_not_ready", w => new { campId = w.CampId }, w => w.ApplicationId.ToString(), Refusal.OrganizerStrangers),
        Fixed("get_event_parent_info", w => new { campId = w.CampId }, _ => McpReadWorld.ParentInfoMarker, Refusal.StrangersOfAnyRole),

        Case("list_inbox_messages", (_, full) => new { detail = Detail(full) }, (w, _) => w.InboxEmailId.ToString()),
        Case("get_inbox_message", (w, full) => new { emailId = w.InboxEmailId, detail = Detail(full) }, (w, _) => w.InboxEmailId.ToString(), Refusal.StrangersOfAnyRole),
        Case("get_mail_thread", (w, full) => new { threadId = w.InboxEmailId, detail = Detail(full) }, (w, _) => w.InboxEmailId.ToString(), Refusal.StrangersOfAnyRole),
        Checked("get_inbox_unread_count", _ => new { }, (_, n) => Assert.That(n["unreadCount"]?.GetValue<int>(), Is.EqualTo(2), "the mail of the world and the mail assigned to the marked application")),
        Checked("find_application_candidates_for_inbox_message", w => new { emailId = w.InboxEmailId }, (_, n) => Assert.That(n["items"], Is.InstanceOf<JsonArray>()), Refusal.StrangersOfAnyRole),

        Fixed("get_invoice_document_link", w => new { invoiceId = w.InvoiceId }, _ => "/api/mcp/links/tmatl_", Refusal.StrangersOfAnyRole),
        Fixed("get_camp_poster_link", w => new { campId = w.CampId }, _ => "/api/mcp/links/tmatl_", Refusal.OrganizerStrangers),

        Case("get_invoice", (w, full) => new { invoiceId = w.InvoiceId, detail = Detail(full) }, (w, _) => w.InvoiceId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("list_unpaid_invoices", _ => new { }, w => w.InvoiceId.ToString()),
        Fixed("get_organizer_profile", _ => new { }, w => w.OrganizerAId.ToString()),
        Checked("get_organizer_dashboard", _ => new { }, (_, n) => AtLeast(n, "totalCamps", 1)),
        Fixed("list_organizer_applications", _ => new { }, w => w.ApplicationId.ToString()),
        Fixed("list_pending_documents", _ => new { }, w => w.Scenario.Shared("document")),
        Fixed("get_organizer_privacy_policy", _ => new { }, _ => "ZZZZZZZZZZ"),
        Fixed("get_email_signature", _ => new { }, _ => "Tábory z.s."),
        Fixed("list_reply_snippets", _ => new { }, w => w.Scenario.Shared("snippet")),

        Fixed("search_public_camps", _ => new { }, w => w.CampId.ToString()),
        Case("get_camp", (w, full) => new { campId = w.CampId, detail = Detail(full) }, (w, _) => w.CampId.ToString()),
        Fixed("get_camp_privacy_policy", w => new { campId = w.CampId }, _ => "ZZZZZZZZZZ"),

        // Changes after sending, transport and handover (D-143..D-147). The adult who may collect the child is the data of a person who is not a user: a stranger never reads it, and the marker of the case is the name.
        Fixed("get_application_edit_state", w => new { applicationId = w.MarkedApplicationId }, w => w.MarkedApplicationId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_application_change_log", w => new { applicationId = w.MarkedApplicationId }, _ => "Poznámka k dopravě", Refusal.StrangersOfAnyRole),
        Case("get_application_logistics", (w, full) => new { applicationId = w.MarkedApplicationId, detail = Detail(full) }, (_, _) => McpReadWorld.AuthorizedPersonName, Refusal.StrangersOfAnyRole),
        Fixed("list_camp_transport_options", w => new { campId = w.CampId }, _ => McpReadWorld.TransportOptionName),
        Fixed("get_transport_overview", w => new { campId = w.CampId }, _ => McpReadWorld.MarkedChildLastName, Refusal.OrganizerStrangers),
        Fixed("list_change_requests", w => new { applicationId = w.MarkedApplicationId }, w => w.ChangeRequestId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("list_camp_change_requests", _ => new { }, w => w.ChangeRequestId.ToString()),
    }.Concat(McpWriteCases.All).ToDictionary(c => c.Tool, StringComparer.Ordinal);

    /// <summary>
    /// The other calls of the tools (D-114): every optional parameter set at least once (a switch nobody ever turns is a switch nobody tested), the tool pointed at
    /// the marked application and what belongs to it (its files, its invoice, the mail assigned to it), and the filters of the lists pointed at the event of tenant A, which
    /// somebody of tenant B must not get anything of by naming it.
    /// </summary>
    public static IReadOnlyList<McpToolCase> Variants { get; } =
    [
        Fixed("get_application_conversation", w => new { applicationId = w.MarkedApplicationId, beforeSequence = 2, limit = 1 }, w => w.FirstMessageId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_application_conversation", w => new { applicationId = w.MarkedApplicationId, afterSequence = 1, limit = 1 }, w => w.LastMessageId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("list_application_conversations", w => new { campId = w.CampId, status = "NeedsReply", unreadOnly = true }, w => w.MarkedApplicationId.ToString(), Refusal.OrganizerStrangers),
        Checked("get_application_conversation_counts", w => new { campId = w.CampId }, (_, n) => AtLeast(n, "unreadThreads", 1), Refusal.OrganizerStrangers),
        Fixed("get_file_content", w => new { source = "ConversationAttachment", applicationId = w.MarkedApplicationId, messageId = w.FirstMessageId, fileId = w.ConversationAttachmentId },
            w => w.ConversationAttachmentId.ToString(), Refusal.StrangersOfAnyRole),

        // The marked application: its document, its file, its invoice and its mail are the data the sweeps look for the bytes and the names of.
        Fixed("list_application_documents", w => new { applicationId = w.MarkedApplicationId }, w => w.MarkedDocumentId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_application_readiness", w => new { applicationId = w.MarkedApplicationId }, w => w.MarkedApplicationId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_file_content", w => new { source = "ApplicationFile", fileId = w.MarkedApplicationFileId, applicationId = w.MarkedApplicationId, textOnly = true }, w => w.MarkedApplicationFileId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_file_content", w => new { source = "CustomFieldFile", fileId = w.FileFieldId, applicationId = w.MarkedApplicationId }, w => w.FileFieldId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_file_content", w => new { source = "InboxAttachment", fileId = w.InboxAttachmentId, emailId = w.InboxEmailId }, w => w.InboxAttachmentId.ToString(), Refusal.StrangersOfAnyRole)
            with { SkipSweepBecause = "a parent has no mailbox, so the attachment of a mail answers the organizer only: McpAllDataTests calls it as everybody" },
        Case("list_application_files", (w, full) => new { applicationId = w.MarkedApplicationId, detail = Detail(full) }, (w, _) => w.MarkedApplicationFileId.ToString(), Refusal.StrangersOfAnyRole),
        Case("list_application_emails", (w, full) => new { applicationId = w.MarkedApplicationId, detail = Detail(full) }, (_, _) => "application_confirmed", Refusal.StrangersOfAnyRole),
        Case("get_invoice", (w, full) => new { invoiceId = w.UploadedInvoiceId, detail = Detail(full) }, (w, _) => w.UploadedInvoiceId.ToString(), Refusal.StrangersOfAnyRole),
        Case("get_inbox_message", (w, full) => new { emailId = w.MarkedMailId, detail = Detail(full) }, (w, _) => w.MarkedMailId.ToString(), Refusal.StrangersOfAnyRole),
        Case("get_mail_thread", (w, full) => new { threadId = w.MarkedMailId, limit = 5, detail = Detail(full) }, (w, _) => w.MarkedMailId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("get_mail_thread", w => new { threadId = w.MarkedMailId, messageId = w.MarkedMailId, textFrom = 3 }, w => w.MarkedMailId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("find_application_candidates_for_inbox_message", w => new { emailId = w.MarkedMailId }, w => w.MarkedApplicationId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("find_application_candidates_for_inbox_message", w => new { emailId = w.InboxEmailId, search = McpReadWorld.MarkedChildLastName }, w => w.MarkedApplicationId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("preview_camp_email_template", w => new { campId = w.CampId, templateCode = w.TemplateCode, applicationId = w.ApplicationId }, _ => "Děkujeme za přihlášku", Refusal.OrganizerStrangers),

        // The filters of the lists: the event of tenant A named by somebody else gets nothing of it.
        Case("list_inbox_messages", (w, full) => new { applicationId = w.MarkedApplicationId, detail = Detail(full) }, (w, _) => w.MarkedMailId.ToString()),
        Case("list_inbox_messages", (w, full) => new { campId = w.CampId, unassigned = false, unread = true, archived = false, search = "Doplnění", detail = Detail(full) }, (w, _) => w.MarkedMailId.ToString()),
        Case("list_inbox_messages", (w, full) => new { unassigned = true, archived = false, detail = Detail(full) }, (w, _) => w.InboxEmailId.ToString()),
        Checked("get_inbox_unread_count", w => new { campId = w.CampId }, (_, n) => Assert.That(n["unreadCount"]?.GetValue<int>(), Is.EqualTo(1), "only the mail of the marked application belongs to the event")),
        Fixed("triage_inbox", w => new { campId = w.CampId, limit = 10 }, w => w.MarkedMailId.ToString()),
        Fixed("list_unpaid_invoices", w => new { campId = w.CampId }, w => w.InvoiceId.ToString()),
        Fixed("list_organizer_applications", w => new { campId = w.CampId, status = "Approved" }, w => w.ApplicationId.ToString()),
        Fixed("list_applications_not_ready", w => new { campId = w.CampId, kind = "InvoiceUnpaid", status = "Approved", limit = 5 }, w => w.ApplicationId.ToString(), Refusal.OrganizerStrangers),
        Fixed("list_pending_documents", w => new { campId = w.CampId }, w => w.Scenario.Shared("document")),
        Fixed("list_my_applications", w => new { campId = w.CampId, status = "Approved" }, w => w.ApplicationId.ToString()),
        Case("list_camp_participants", (w, full) => new { campId = w.CampId, status = "Approved", isPaid = false, minAge = 0, maxAge = 120, submittedFrom = "2000-01-01", submittedTo = "2100-01-01", detail = Detail(full) },
            (w, _) => w.ApplicationId.ToString(), Refusal.OrganizerStrangers),
        Case("list_camp_invoices", (w, full) => new { campId = w.CampId, isPaid = false, overdueOnly = false, detail = Detail(full) }, (w, _) => w.InvoiceId.ToString(), Refusal.OrganizerStrangers),
        Fixed("find_application", w => new { query = McpReadWorld.MarkedChildLastName, campId = w.CampId, limit = 5 }, w => w.MarkedApplicationId.ToString()),
        Fixed("get_camp_email_templates", w => new { campId = w.CampId, templateCode = w.TemplateCode }, w => w.TemplateCode, Refusal.OrganizerStrangers),

        Fixed("list_change_requests", w => new { applicationId = w.MarkedApplicationId, status = "Pending" }, w => w.ChangeRequestId.ToString(), Refusal.StrangersOfAnyRole),
        Fixed("list_camp_change_requests", w => new { campId = w.CampId, status = "Pending" }, w => w.ChangeRequestId.ToString(), Refusal.OrganizerStrangers),

        // The other parameters.
        Checked("get_invoice_numbering", w => new { campId = w.CampId, year = DateTime.UtcNow.Year }, (_, n) => NotEmpty(n, "nextInvoiceNumber"), Refusal.OrganizerStrangers),
        Checked("list_camp_invoices", w => new { campId = w.CampId, status = "Paid" }, (_, n) => Assert.That(n["total"]?.GetValue<int>(), Is.Zero, "no invoice of the event is paid"), Refusal.OrganizerStrangers),
        Checked("get_email_signature", _ => new { useDefault = true }, (_, n) => Assert.That(n["isDefault"]?.GetValue<bool>(), Is.True)),
        Fixed("get_email_signature", _ => new { useDefault = false }, _ => "Tábory z.s."),
        Fixed("search_public_camps", _ => new { search = "IT tábor", minAge = 0, maxAge = 120, dateFrom = "2000-01-01", dateTo = "2100-12-31", location = "Jihlava" }, w => w.CampId.ToString()),
    ];

    /// <summary>Every call of a tool the sweeps make: the entry of the register and its variants.</summary>
    public static IReadOnlyList<McpToolCase> CasesOf(string tool) => [Cases[tool], .. Variants.Where(v => v.Tool == tool)];

    /// <summary>A tool of the server with no entry in <see cref="Cases"/>: fails the sweep until somebody says what to call it with and what to expect.</summary>
    public static IEnumerable<string> EveryToolHasAnEntry() => Registered.Select(t => t.Name).Where(name => !Cases.ContainsKey(name));
}
