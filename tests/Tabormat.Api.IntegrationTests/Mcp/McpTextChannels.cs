using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// Where the value of one argument of a write tool can show up (D-121). The class says where the value is shown, never what shape it has: a number or a date carries a message as well as a word does
/// (the fifth correction round showed it with a price, a capacity, a due date and the number of an invoice that every family read). A value whose range the caller chooses freely (a text, a number, a date) is
/// never shown to the public, to a family or in an e-mail to anybody but the organizer and the administrator until a person confirms it in the app.
/// </summary>
public enum McpTextTreatment
{
    /// <summary>The argument is a text that waits for a person: the tool saves it as a draft that the organizer reads, edits and sends with a click; <see cref="McpTextChannelSweepTests"/> carries a marker in it through a real call and finds it in no mail and nowhere a parent can read.</summary>
    Draft,

    /// <summary>The argument can take only a value of a closed set the server holds (a token the tool checks against its binding, a code of a catalog): the choice itself is all it carries, a few bits per call.</summary>
    Fixed,

    /// <summary>The argument is what the caller, a parent, enters about the own application: it is the caller's own data and goes to the same person.</summary>
    Own,

    /// <summary>The argument is seen only by the organizer or by the administrator of the platform (a filter, a note).</summary>
    Internal,

    /// <summary>The argument is a number that the server only compares with data the caller cannot write and then throws away, so that nothing the caller chose is stored or shown anywhere: no capacity at all (0 bits per call), and the reason says so. A bound that leaves a choice is not enough (the sixth correction round, D-122: "at most what is due" left about 18 bits of an amount per payment, which the family read). The sweep puts no value of its own into it (the call keeps the valid value of its base) and looks for nothing, because nothing of it is kept.</summary>
    Bounded,
}

/// <summary>What kind of value an argument is, so the sweep puts a value of that kind in (a marker, a number or a date) and looks for it in the forms a reader meets (D-121).</summary>
public enum McpValueKind
{
    Text,
    Number,
    Date,
}

/// <param name="Treatment">Where the value shows up.</param>
/// <param name="Reason">Why that is allowed, with the bound and the capacity for a bounded value.</param>
/// <param name="Kind">The kind of value the sweep puts in.</param>
/// <param name="OwnCall">The sweep drives the argument with a call of its own that the service may refuse (a format of its own: a phone, a country, a rule of the service about the child): such a call does not have to work.</param>
public sealed record McpTextChannel(McpTextTreatment Treatment, string Reason, McpValueKind Kind = McpValueKind.Text, bool OwnCall = false);

/// <summary>
/// The register of every string argument of every write tool (D-120, fourth correction round): the sweep of the text channels reads the arguments of the tools by reflection, so a tool
/// that gets a text argument fails <see cref="McpTextChannelSweepTests"/> until somebody says here where the text can go. The key is <c>tool.argument</c>, a nested one
/// <c>tool.argument[].property</c>. A text that reaches a parent or the public is never allowed, in this call or in a later one: it is replaced by a fixed choice (an enum, so it is no string
/// argument at all), saved as a draft that a person sends, or the tool (or the argument) is not offered and the text is written in the app; what remains in this list is such a draft, a value
/// with a fixed format, data of the caller and what only the organizer or the administrator sees.
/// </summary>
public static class McpTextChannels
{
    private static readonly Dictionary<string, McpTextChannel> Entries = Build();

    public static IReadOnlyDictionary<string, McpTextChannel> Register => Entries;

    private static Dictionary<string, McpTextChannel> Build()
    {
        var entries = new Dictionary<string, McpTextChannel>(StringComparer.Ordinal);

        void Add(McpTextTreatment treatment, string reason, params string[] leaves) => AddKind(treatment, reason, McpValueKind.Text, leaves);

        void AddKind(McpTextTreatment treatment, string reason, McpValueKind kind, params string[] leaves) => AddWith(treatment, reason, kind, ownCall: false, leaves);

        void AddOwnCall(McpTextTreatment treatment, string reason, McpValueKind kind, params string[] leaves) => AddWith(treatment, reason, kind, ownCall: true, leaves);

        void AddWith(McpTextTreatment treatment, string reason, McpValueKind kind, bool ownCall, string[] leaves)
        {
            foreach (var leaf in leaves)
            {
                entries.Add(leaf, new McpTextChannel(treatment, reason, kind, ownCall));
            }
        }

        Add(McpTextTreatment.Fixed, "a token the tool checks against its binding", "bulk_delete_inbox_messages.previewToken", "bulk_set_inbox_message_state.previewToken",
            "bulk_update_application_status.previewToken", "generate_invoices.previewToken", "send_invoice_reminder.previewToken", "send_invoices.previewToken",
            "send_missing_documents_reminder.previewToken");
        Add(McpTextTreatment.Fixed, "a code of the catalog the tool checks (a template code, a file extension)",
            "delete_camp_email_template.templateCode", "update_camp_required_document.allowedFileTypes[]");

        Add(McpTextTreatment.Draft, "the owner alone sees this private draft; a person reviews and sends it in the application, never an automatic proposal",
            "draft_application_conversation_reply.body");
        AddKind(McpTextTreatment.Bounded, "bound to the exact last sequence of the thread; the server rejects any other value, leaving 0 bits of choice", McpValueKind.Number,
            "draft_application_conversation_reply.lastSequence");
        Add(McpTextTreatment.Draft, "the text of the answer to a message of a family; the tool only saves it as a draft, and it reaches the parent through a click of a person in the mailbox",
            "reply_to_inbox_message.body");
        Add(McpTextTreatment.Draft, "the name and the text of a quick reply of the organizer (D-125): the tool only saves it in his own list, nobody reads it but he, and it reaches a parent only when the organizer inserts it into a message and sends it with a click; the list marks it as written by an AI assistant",
            "create_reply_snippet.name", "create_reply_snippet.body", "update_reply_snippet.name", "update_reply_snippet.body");
        Add(McpTextTreatment.Draft, "the subject and the text of a draft of a bulk e-mail (D-126): the tool only saves it as a proposal, and it reaches a parent only when the organizer reads it, edits it and sends it from the form of the bulk e-mail; the click \"Použít\" of the list of proposals refuses it",
            "draft_bulk_email.subject", "draft_bulk_email.body");
        Add(McpTextTreatment.Draft, "the text of a proposal (D-123): the tool only saves it, nobody reads it but the organizer in the app, and it reaches a parent or the public through the click \"Použít\" of a person with a JWT; the sweep proves it with the marker and with the call of every tool of the second phase",
            "propose_event_parent_info.html");
        Add(McpTextTreatment.Draft, "the text, the number or the date of a proposal (D-123): the tool only saves it, nobody reads it but the organizer in the app, and it reaches a parent or the public through the click \"Použít\" of a person with a JWT; the sweep proves it with the marker and with the call of every tool of the second phase",
            "propose_event_change.name", "propose_event_change.description", "propose_event_change.location", "propose_event_change.termsText", "propose_new_event.name", "propose_new_event.description", "propose_new_event.location", "propose_new_event.termsText", "propose_custom_field.label", "propose_custom_field.description", "propose_custom_field.validationRegex", "propose_custom_field.options[]", "propose_custom_field.validationAllowedFileTypes[]", "propose_required_document.name", "propose_required_document.description", "propose_required_document.allowedFileTypes[]", "propose_event_email_template.subject", "propose_event_email_template.body", "propose_organizer_profile.organizationName", "propose_organizer_profile.shortName", "propose_organizer_profile.contactPhone", "propose_email_signature.html", "propose_invoice_numbering.template", "propose_invoice_numbering.eventCode");
        AddOwnCall(McpTextTreatment.Draft, "an address with a format of its own in a proposal (D-123): a call with a marker is refused by the check of the address; the proposal waits for the click \"Použít\" like every other", McpValueKind.Text,
            "propose_event_change.websiteUrl", "propose_new_event.websiteUrl", "propose_organizer_profile.website", "propose_organizer_profile.contactEmail");
        AddKind(McpTextTreatment.Draft, "a number in a proposal (D-123): saved only, the value reaches a parent or the public through the click \"Použít\" (D-121)", McpValueKind.Number,
            "propose_event_change.price", "propose_event_change.capacity", "propose_new_event.price", "propose_new_event.capacity", "propose_custom_field.sortOrder", "propose_custom_field.validationMinLength", "propose_custom_field.validationMaxLength", "propose_custom_field.validationMinValue", "propose_custom_field.validationMaxValue", "propose_custom_field.validationMaxSelectCount", "propose_custom_field.validationMaxFileSizeMB", "propose_invoice_numbering.nextNumber", "propose_invoice_payment.amount");
        AddOwnCall(McpTextTreatment.Draft, "an age in a proposal (D-123): the range 0 to 99 of the check refuses a distinguished number; the proposal waits for the click \"Použít\"", McpValueKind.Number,
            "propose_event_change.minAge", "propose_event_change.maxAge", "propose_new_event.minAge", "propose_new_event.maxAge");
        AddOwnCall(McpTextTreatment.Draft, "the days an offered place is kept in a proposal (D-123, B-450): the range 1 to 14 of the check refuses a distinguished number; the proposal waits for the click \"Použít\"", McpValueKind.Number,
            "propose_event_change.waitlistOfferDays", "propose_new_event.waitlistOfferDays");
        AddKind(McpTextTreatment.Draft, "a date in a proposal (D-123): saved only, the value reaches a parent or the public through the click \"Použít\" (D-121)", McpValueKind.Date,
            "propose_event_change.startDate", "propose_event_change.endDate", "propose_event_change.registrationOpenFrom", "propose_event_change.registrationOpenTo", "propose_new_event.startDate", "propose_new_event.endDate", "propose_new_event.registrationOpenFrom", "propose_new_event.registrationOpenTo", "propose_custom_field.validationMinDate", "propose_custom_field.validationMaxDate", "propose_invoice_payment.paidAt", "propose_invoice_generation.issueDate", "propose_invoice_generation.dueDate");
        AddOwnCall(McpTextTreatment.Draft, "the validity in months of a required document in a proposal (W1, D-138): the range 1 to 120 of the check refuses a distinguished number; saved only, the value (it decides what the "
            + "parents are told about a document) reaches a parent through the click \"Použít\" (D-121)", McpValueKind.Number, "propose_required_document.validityMonths");
        AddOwnCall(McpTextTreatment.Draft, "the issue date of a document of an application in a proposal (W1, D-138): the check refuses a day in the future, so a distinguished date is refused; saved only, the organizer sees it "
            + "next to the document in the app, and it is set (and with it what the parent is told about the validity) through the click \"Použít\" of a person with a JWT (D-121)", McpValueKind.Date, "propose_document_issued_date.issuedOn");
        Add(McpTextTreatment.Fixed, "the code of an e-mail template of an event the tool checks against the templates of the event", "propose_event_email_template.templateCode");
        Add(McpTextTreatment.Fixed, "the name of an optional value to empty (C8 of the independent review of W7): the tool checks it against its own list (description, web, place, ages, dates, terms text; short name, web and telephone of "
            + "the profile) and refuses any other, so the caller chooses one of a few names, not a text; the proposal then waits for the click \"Použít\" like every other",
            "propose_event_change.clear[]", "propose_organizer_profile.clear[]");

        Add(McpTextTreatment.Own, "data a parent enters about the own child or the own guardians; it goes to the parent and to the organizer",
            "update_application_child.firstName", "update_application_child.lastName", "update_application_guardians.firstName", "update_application_guardians.lastName",
            "update_application_guardians.secondFirstName", "update_application_guardians.secondLastName", "update_application_custom_fields.values[].Value");
        AddOwnCall(McpTextTreatment.Own, "a country code, a telephone number or an e-mail address a parent enters about the own child or guardians; it goes to the parent (the print form) and to the organizer. No e-mail goes to the second guardian, "
            + "and the address is nobody's verified identity: it is a text the parent wrote (D-121)", McpValueKind.Text,
            "update_application_child.nationality", "update_application_guardians.phone", "update_application_guardians.secondPhone", "update_application_guardians.secondEmail");
        AddOwnCall(McpTextTreatment.Own, "the date of birth of the own child that a parent enters (the tool refuses it for a Czech child, whose date is in the birth number); it goes to the parent and to the organizer", McpValueKind.Date,
            "update_application_child.dateOfBirth");

        Add(McpTextTreatment.Own, "the note of a parent to the organizer and the names and relationships of the adults who may collect the own child (D-146, D-147): the parent's own data; they go to the organizer in the "
            + "application (never to a list, an export, a PDF or an e-mail, D-146), and only a parent may call the tool",
            "update_application_handover.note", "update_application_handover.authorizedPersons[].Name", "update_application_handover.authorizedPersons[].Relationship");
        AddOwnCall(McpTextTreatment.Own, "the telephone of an adult who may collect the own child that a parent enters (D-146): a format of its own, checked by the service; it goes to the organizer in the application only",
            McpValueKind.Text, "update_application_handover.authorizedPersons[].Phone");
        Add(McpTextTreatment.Own, "the corrected name of the own child and the note why, that a parent writes in a request for a correction (D-144, D-147): the request waits for the organizer in the application, "
            + "and the parent gets nothing of it back but its own words", "request_application_correction.firstName", "request_application_correction.lastName", "request_application_correction.note");
        AddOwnCall(McpTextTreatment.Own, "the corrected date of birth of the own child that a parent enters in a request for a correction (D-144, D-147): the service refuses it for a Czech child, whose date follows from the birth number; "
            + "it goes to the organizer", McpValueKind.Date, "request_application_correction.dateOfBirth");
        Add(McpTextTreatment.Draft, "the name and the place of an option of transport (D-145, D-147): the tool only saves it as a proposal, nobody reads it but the organizer in the app, and it reaches a parent through the click "
            + "\"Použít\" of a person with a JWT; the sweep proves it with the marker", "propose_transport_option.name", "propose_transport_option.place");
        AddOwnCall(McpTextTreatment.Draft, "the hour of an option of transport in a proposal (D-145, D-147): a format of its own (HH:mm), so a call with a marker is refused by the check of the hour; the proposal waits for the click \"Použít\" like every other",
            McpValueKind.Text, "propose_transport_option.time");

        Add(McpTextTreatment.Internal, "a filter of the mailbox of the organizer", "mark_all_inbox_messages_read.search");
        Add(McpTextTreatment.Internal, "the note to a file of an application: the application files list shows the note to the organizer and the administrator, never to the parent (SeesNotes)", "save_inbox_attachment_as_file.note");

        // What is not here (D-121, D-122): the price, the capacity, the ages and the dates of an event, the position and the limits of a question, the next number of an invoice, the issue date and the due date of
        // an invoice, the day of a payment and the amount of a payment of an invoice (the tool records what is still due; a bound by the debt leaves a choice of about 18 bits). A value of a free range reaches the
        // public and every family as it stands, so those arguments are not offered; a test of the catalog says so.

        return entries;
    }

    /// <summary>
    /// Every argument of a write tool whose value the caller chooses freely, as <c>tool.argument</c> (a nested one as <c>tool.argument[].Property</c>): a string, and since the fifth correction round
    /// every number and date too (int, decimal, double, a date). A bool, an enum and a Guid are a fixed choice and the selection of a record, so they are not here.
    /// </summary>
    public static IReadOnlyList<string> ValueArgumentsOfWriteTools() => [.. Arguments().Select(a => a.Leaf)];

    /// <summary>The arguments of a write tool that are a number or a date by their type (not a string that holds one): the register has to class every one of them as a number or a date.</summary>
    public static IReadOnlyList<string> NumberAndDateArgumentsOfWriteTools() => [.. Arguments().Where(a => !a.IsText).Select(a => a.Leaf)];

    private static List<(string Leaf, bool IsText)> Arguments()
    {
        var leaves = new List<(string, bool)>();
        foreach (var tool in McpToolCatalog.All.Where(t => !t.Attribute.ReadOnly).OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            foreach (var parameter in tool.Method.GetParameters().Where(p => p.ParameterType != typeof(CancellationToken) && p.ParameterType != typeof(System.Security.Claims.ClaimsPrincipal)))
            {
                leaves.AddRange(Leaves($"{tool.Name}.{parameter.Name}", parameter.ParameterType, 0));
            }
        }

        return leaves;
    }

    private static bool IsNumberOrDate(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) || type == typeof(decimal) || type == typeof(double) || type == typeof(float)
        || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly);

    /// <summary>The deepest nesting of an argument the register follows (an argument of a tool is at depth 0): a deeper one fails the register instead of being passed over.</summary>
    private const int MaxDepth = 4;

    /// <summary>
    /// The leaves of an argument of the given type, as the register reads every argument of every write tool. It passes over nothing silently (the sixth correction round, D-122): a bool, an enum and a Guid are
    /// a fixed choice and the selection of a record; a string, a number and a date are leaves; an array and a type of the application are walked; anything else (an unsigned or an unusual number, a char, a TimeSpan,
    /// a Uri, an object, a collection), a type that has derived types (an abstract class, <c>[JsonPolymorphic]</c>, <c>[JsonDerivedType]</c>: reflection sees only the declared base) and a nesting deeper than
    /// <see cref="MaxDepth"/> fail with the name of the argument, so that a new kind of argument has to be taught to this register before a tool can take it. A type of the application is walked through its public
    /// properties (an indexer is no argument and is skipped) and its public fields, which the serializer reads only with <c>[JsonInclude]</c>: the walk takes them all, which asks for a class of a field that
    /// is not bound and never lets a bound one through unseen.
    /// </summary>
    internal static IReadOnlyList<(string Leaf, bool IsText)> LeavesOfType(string path, Type type) => [.. Leaves(path, type, 0)];

    private static IEnumerable<(string Leaf, bool IsText)> Leaves(string path, Type type, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidOperationException($"{path}: nested deeper than {MaxDepth} levels, which the register of the channels does not follow; teach it (McpTextChannels.Leaves) before a tool takes such an argument.");
        }

        if (type == typeof(string) || type == typeof(JsonElement) || type == typeof(JsonElement?))
        {
            yield return (path, true);
            yield break;
        }

        if (type.IsArray)
        {
            foreach (var leaf in Leaves(path + "[]", type.GetElementType()!, depth + 1))
            {
                yield return leaf;
            }

            yield break;
        }

        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (IsNumberOrDate(underlying))
        {
            yield return (path, false);
            yield break;
        }

        if (underlying == typeof(bool) || underlying.IsEnum || underlying == typeof(Guid))
        {
            yield break;
        }

        if ((underlying.IsClass || underlying.IsValueType) && underlying.Assembly.GetName().Name!.StartsWith("Tabormat", StringComparison.Ordinal))
        {
            if (underlying.IsAbstract || underlying.IsDefined(typeof(JsonPolymorphicAttribute), inherit: false) || underlying.IsDefined(typeof(JsonDerivedTypeAttribute), inherit: false))
            {
                throw new InvalidOperationException($"{path}: the type {type} is polymorphic (abstract, or with derived types), and reflection sees only the declared one, not what a caller may send in its place; "
                    + "teach the register (McpTextChannels.Leaves) to follow the derived types before a tool takes such an argument.");
            }

            var members = underlying.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0).Select(p => (p.Name, Type: p.PropertyType))
                .Concat(underlying.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => (f.Name, Type: f.FieldType)));
            foreach (var (name, memberType) in members)
            {
                foreach (var leaf in Leaves(path + "." + name, memberType, depth + 1))
                {
                    yield return leaf;
                }
            }

            yield break;
        }

        throw new InvalidOperationException($"{path}: the type {type} is no kind of argument the register of the channels knows (a string, a number, a date, a bool, an enum, a Guid, an array or a type of the application); "
            + "teach it (McpTextChannels.Leaves) and class its leaves before a tool takes such an argument.");
    }
}
