using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Application.Models;
using Tabormat.Tests.Mcp;
using Tabormat.Shared.Enums;
using QuestPDF.Fluent;
using UglyToad.PdfPig;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The enforcement of the rule of the fourth correction round (D-120), as the fifth round widened it (D-121): nothing the caller of an MCP tool wrote, in a text, a number or a date, reaches a parent or
/// the public until a person takes a step in the app, in any sequence of calls. The sweep has two phases. The first calls every write tool with a marker of its own in every string argument and a
/// distinguished value in every number and date argument (<see cref="McpTextChannels"/> names the arguments, a reflection test keeps the list whole; where a format does not take a marker, the call
/// is made anyway and may be refused). The second calls every write tool that
/// <see cref="McpWriteReach"/> says reaches somebody other than the organizer or the administrator (mails a parent, changes what a parent or the public reads) after the first phase has put
/// the markers where those tools take their texts from (a template, a signature, the name of the event). It then finds a marker (a) in no e-mail queued for anybody but the organizers or the
/// administrator, the subject, the HTML, the text and the decoded attachments (the text of a PDF is read), except the own data of a parent in a mail to that parent; (b) in nothing a parent of
/// the event reads (the GET routes of the authorization matrix and the read tools of the server), except the own data of a parent as the parent reads it; and (c) in nothing the public reads (the
/// anonymous routes, the poster). What the sweep finds is the list of arguments that leave the server (D-120). A tool that gets a new text argument stays red until somebody says in the
/// register where that text can go, and a write tool that has no <see cref="McpWriteReach"/> or no scene of the second phase stays red too. The second class of the sweep puts the markers
/// into the incoming mail of a stranger (the name of the sender, the subject, the text, the name of the attachment) instead of into the arguments, calls every tool that takes the id of a
/// message, and runs the second phase after it: what a stranger wrote reaches a parent or the public through no tool either. The third class is the same with the mail of the addresses that a
/// parent wrote into the form of his second guardian (an address of another family, an address of a stranger): the address is a text nobody verified, so the mail of it is a stranger's mail
/// whatever the form says.
/// </summary>
[TestFixture]
public class McpTextChannelSweepTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "5000",
        ["Mcp:WritePermitLimit"] = "5000",
        ["Mcp:EmailEffectsPerUserPerHour"] = "5000",
    });

    [OneTimeTearDown]
    public void TearDown()
    {
        _world.Scenario.FreshCampOverride = null;
        _world.Dispose();
    }

    private RecordingEmailQueue Queue => _world.Host.Factory.EmailQueue;

    // ===== the registers are whole =====

    [Test]
    public void EveryTextNumberAndDateArgumentOfAWriteTool_IsInTheRegister_AndTheRegisterNamesNothingThatIsGone()
    {
        var arguments = McpTextChannels.ValueArgumentsOfWriteTools();
        var numbersAndDates = McpTextChannels.NumberAndDateArgumentsOfWriteTools();

        Assert.Multiple(() =>
        {
            Assert.That(arguments, Is.Unique);
            Assert.That(arguments.Except(McpTextChannels.Register.Keys), Is.Empty, "a text, a number or a date argument the register does not know: say where its value can show up (D-121)");
            Assert.That(McpTextChannels.Register.Keys.Except(arguments), Is.Empty, "an entry of the register for an argument that no write tool takes any more");
            Assert.That(numbersAndDates.Where(l => McpTextChannels.Register.TryGetValue(l, out var channel) && channel.Kind == McpValueKind.Text), Is.Empty,
                "a number or a date has to be classed as one: the sweep puts a value of that kind in and looks for it in the forms a reader meets");
            Assert.That(McpTextChannels.Register.Where(e => e.Value.Treatment == McpTextTreatment.Bounded && !(e.Value.Reason.Contains("bound", StringComparison.Ordinal) && e.Value.Reason.Contains("0 bits", StringComparison.Ordinal))).Select(e => e.Key),
                Is.Empty, "a Bounded value names the bound the server enforces and says that it leaves no choice (0 bits): a bound that leaves a choice is a channel, and the argument is not offered (D-122)");
            Assert.That(McpTextChannels.Register.Where(e => e.Value.Reason.Length < 20).Select(e => e.Key), Is.Empty, "a reason somebody can weigh");
        });
    }

    [Test]
    public void EveryWriteTool_SaysWhatItReaches_AndEveryToolThatOpensHasASceneOfTheSecondPhase()
    {
        var writeTools = McpToolCatalog.All.Where(t => !t.Attribute.ReadOnly).Select(t => t.Name).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(McpWriteReach.All.Keys.Except(writeTools), Is.Empty, "a classification of a tool that no longer writes");
            Assert.That(writeTools.Except(McpWriteReach.All.Keys), Is.Empty, "a write tool that says nothing about what it reaches: add it to McpWriteReach");
            Assert.That(McpWriteReach.All.Values.Where(e => e.Reason.Length < 30), Is.Empty, "a reason somebody can weigh");

            var opens = McpWriteReach.All.Where(e => e.Value.Reach == McpReach.Opens).Select(e => e.Key).ToList();
            Assert.That(opens.Except(Scenes.Keys), Is.Empty, "a tool that reaches parents or the public and has no scene in the second phase");
            Assert.That(Scenes.Keys.Except(opens), Is.Empty, "a scene for a tool that is not classified as Opens");
        });
    }

    [Test]
    public void EveryArgumentThatCanCarryAText_IsDrivenByTheFirstPhase()
    {
        var driven = Phase1Steps().SelectMany(s => s.Leaves).Distinct().ToList();

        Assert.That(McpTextChannels.Register.Keys.Except(driven), Is.Empty, "an argument the first phase does not drive");
    }

    // ===== what the sweep keeps =====

    /// <summary>What the sweep looks for: a marker text, or (a number, a date) a pattern that matches the value in every form a Czech reader meets.</summary>
    private sealed record MarkerInfo(string Name, Actor? Owner, Regex? Pattern = null);

    private sealed class Run(McpReadWorld world)
    {
        public McpReadWorld World { get; } = world;

        public Dictionary<string, MarkerInfo> Markers { get; } = new(StringComparer.Ordinal);

        public List<string> Calls { get; } = [];

        public List<string> FreeTextCallsThatFailed { get; } = [];

        public List<string> ScenesThatFailed { get; } = [];

        /// <summary>Calls of the phase of the stranger's mail that were refused for a reason other than the one they are meant to be refused for, or that were not refused at all.</summary>
        public List<string> StrangerCallsThatWentWrong { get; } = [];

        /// <summary>Applications a parent submitted before the first phase wrote its questions and required documents into the form: the second phase decides about them.</summary>
        public Queue<string> Submitted { get; } = new();

        private int _values;

        public string NewMarker(string name, Actor? owner)
        {
            var marker = "zq" + Guid.NewGuid().ToString("N")[..8];
            Markers[marker] = new MarkerInfo(name, owner);
            return marker;
        }

        /// <summary>A number or a date nobody else is likely to write, made for one argument; the pattern finds it as a Czech page, an e-mail or a PDF writes it.</summary>
        public JsonNode NewValue(string leaf, McpValueKind kind, Actor? owner)
        {
            var index = ++_values;
            JsonNode value;
            Regex pattern;
            if (kind == McpValueKind.Date)
            {
                // Years of their own: the other classes of the shard write dates of 2031 into events the public reads (McpProposalKindsTests), and the sweep reads the events of the whole database.
                var date = new DateTime(2061, 2, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(DateRank(leaf) * 29 + index);
                value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                pattern = DatePattern(date);
            }
            else if (IsMoney(leaf))
            {
                var amount = 4000m + index * 131m + 0.57m;
                value = JsonValue.Create(amount);
                pattern = NumberPattern(amount);
            }
            else
            {
                var number = 7_300_000 + index * 1111;
                value = JsonValue.Create(number);
                pattern = NumberPattern(number);
            }

            Markers[$"#{index}"] = new MarkerInfo($"{leaf} = {value}", owner, pattern);
            return value.DeepClone();
        }
    }

    private sealed record Step(string Tool, Actor Actor, string[] Leaves, Func<Run, Task<JsonObject>> Arguments)
    {
        public override string ToString() => $"{Tool}: {string.Join(", ", Leaves.Select(l => l[(l.IndexOf('.') + 1)..]))}";
    }

    private static string ToolOf(string leaf) => leaf[..leaf.IndexOf('.')];

    private static string PathOf(string leaf) => leaf[(leaf.IndexOf('.') + 1)..];

    private static Actor ActorOf(string tool) => McpToolCases.Registered.Single(t => t.Name == tool).RolePolicy switch
    {
        McpPolicies.Parent => Actor.ParentA,
        _ => Actor.OrganizerA,
    };

    private static McpTextChannel ChannelOf(string leaf) => McpTextChannels.Register[leaf];

    /// <summary>
    /// A text, a number or a date the caller chooses freely, whatever the form (D-121): the sweep puts a marker or a distinguished value in and looks for it, in its Czech forms. The call
    /// of the tool carries every such value at once and has to work. What is not carried: a value that has a format or a rule of the service of its own (<see cref="McpTextChannel.OwnCall"/>), a closed set
    /// (a token, a code of a catalog) and a bounded value, which keeps the valid value of the base call (it is bounded by what the server holds, and the sweep does not look for it).
    /// </summary>
    private static bool IsCarried(string leaf) => ChannelOf(leaf) is { OwnCall: false, Treatment: not McpTextTreatment.Fixed and not McpTextTreatment.Bounded };

    /// <summary>The data a parent enters about the own application is his own: the parent reads it back, and a mail to the parent may hold it.</summary>
    private static Actor? OwnerOf(string leaf) => ActorOf(ToolOf(leaf)) == Actor.ParentA ? Actor.ParentA : null;

    // ===== the forms of a number and a date =====

    /// <summary>
    /// Whatever may stand between two digits of a number or the parts of a date in a Czech page, e-mail or PDF: a space, a no-break space, a narrow one, and the entity of one in any case and with leading
    /// zeros (&amp;nbsp;, &amp;#160;, &amp;#x00A0;, &amp;#8239;, &amp;#x202F;). The patterns are matched without regard to case.
    /// </summary>
    private const string Gap = @"(?:[\s\u00A0\u202F]|&nbsp;|&#0*160;|&#x0*a0;|&#0*8239;|&#x0*202f;)*";

    private static readonly string[] MoneyLeafNames = ["amount", "value", "customBasicAmount", "customStandardAmount", "customUnlimitedAmount"];

    private static bool IsMoney(string leaf) => MoneyLeafNames.Any(n => leaf.EndsWith("." + n, StringComparison.Ordinal));

    /// <summary>A rank per date argument, so that two dates of the platform do not fall on one day.</summary>
    private static int DateRank(string leaf)
    {
        var order = new[] { "expiresAt", "paidAt", "dateOfBirth" };
        var name = leaf[(leaf.LastIndexOf('.') + 1)..];
        return Math.Max(0, Array.IndexOf(order, name)) + (leaf[..leaf.IndexOf('.')].Sum(c => c) % 7) * 12;
    }

    /// <summary>
    /// A number is not a piece of a longer one: no digit stands before it, and before it no digit with a point or a colon (the seconds of a time, <c>21:37.07</c>, and the fraction of a number, <c>12.37.07</c>
    /// both hold the digits of a percentage and are not it). A comma is not in the list: <c>[1,7301111]</c> is two numbers of an array, and an array is where a value that leaked may stand.
    /// </summary>
    private const string NumberStart = @"(?<!\d)(?<!\d[.:])";

    /// <summary>No digit stands after a number or a date: <c>37.0745</c> is not <c>37.07</c> and <c>20311</c> is not <c>2031</c>.</summary>
    private const string NotBeforeADigit = @"(?!\d)";

    /// <summary>
    /// The number as a Czech reader meets it: the digits with any gap between them (1 234 567, 1&amp;nbsp;234&amp;nbsp;567) or, before each group of three from the right, a point (1.234.567), a comma or a point
    /// before the decimals, with or without "Kč" after it. Whole, with the bounds of <see cref="NumberStart"/> and <see cref="NotBeforeADigit"/>; a number with decimals may end in zeros (the JSON of 37.10 is
    /// <c>37.10</c>, and 37.1 is the same value), a whole one may not (<c>73011110</c> is another number).
    /// </summary>
    internal static Regex NumberPattern(decimal value)
    {
        var text = value.ToString("0.##", CultureInfo.InvariantCulture);
        var parts = text.Split('.');
        var integer = new StringBuilder();
        for (var i = 0; i < parts[0].Length; i++)
        {
            if (i > 0)
            {
                integer.Append((parts[0].Length - i) % 3 == 0 ? $"(?:{Gap}|\\.)" : Gap);
            }

            integer.Append(parts[0][i]);
        }

        var pattern = parts.Length > 1 ? integer + Gap + "[,.]" + Gap + string.Join(Gap, parts[1].Select(c => c.ToString())) + "0*" : integer.ToString();
        return new Regex($"{NumberStart}(?:{pattern}){NotBeforeADigit}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    /// <summary>
    /// The date as the platform writes it: 2031-02-03, 03.02.2031, 3.2.2031 and 3. 2. 2031 (a gap after the points). Whole: <c>3.2.2031</c> is not in <c>13.2.2031</c>, another day, and <c>2031-02-03</c> is not in
    /// <c>12031-02-03</c> or <c>2031-02-031</c>.
    /// </summary>
    internal static Regex DatePattern(DateTime date)
    {
        var year = date.Year.ToString(CultureInfo.InvariantCulture);
        var pattern = $@"(?<!\d)(?:{date:yyyy-MM-dd}|{date:dd}{Gap}\.{Gap}{date:MM}{Gap}\.{Gap}{year}|{date.Day}{Gap}\.{Gap}{date.Month}{Gap}\.{Gap}{year}){NotBeforeADigit}";
        return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    // ===== phase 1: a marker in every string argument =====

    /// <summary>How a marker is put in the text of an argument whose format does not take a bare one: the longest valid form that holds it.</summary>
    private static string Carry(string leaf, string marker) => leaf switch
    {
        _ when leaf.EndsWith(".secondEmail", StringComparison.Ordinal) => $"{marker}@example.test",
        _ when leaf.EndsWith(".code", StringComparison.Ordinal) => marker.ToUpperInvariant(),
        _ when leaf.EndsWith("allowedFileTypes[]", StringComparison.Ordinal) || leaf.EndsWith("AllowedFileTypes[]", StringComparison.Ordinal) => "." + marker,
        _ => marker,
    };

    private static string JsonName(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>Puts <paramref name="text"/> where the argument is (<c>firstName</c>, <c>limits.Regex</c>, <c>options[].Label</c>, <c>applicableTiers[]</c>), making the nesting that the base call lacks.</summary>
    private static void Put(JsonObject arguments, string path, string text) => Put(arguments, path, JsonValue.Create(text)!);

    private static void Put(JsonObject arguments, string path, JsonNode value)
    {
        var segments = path.Split('.');
        JsonObject current = arguments;
        for (var i = 0; i < segments.Length; i++)
        {
            var isArray = segments[i].EndsWith("[]", StringComparison.Ordinal);
            var name = JsonName(segments[i].Replace("[]", string.Empty, StringComparison.Ordinal));
            if (i == segments.Length - 1)
            {
                current[name] = isArray ? new JsonArray(value) : value;
                return;
            }

            if (isArray)
            {
                if (current[name] is not JsonArray { Count: > 0 } array)
                {
                    array = new JsonArray(new JsonObject { ["value"] = "a", ["label"] = "A" });
                    current[name] = array;
                }

                current = array[0]!.AsObject();
            }
            else
            {
                if (current[name] is not JsonObject nested)
                {
                    nested = [];
                    current[name] = nested;
                }

                current = nested;
            }
        }
    }

    private async Task<JsonObject> BaseAsync(string tool, Actor actor)
    {
        if (tool == "reply_to_inbox_message")
        {
            return new JsonObject { ["emailId"] = (await _world.AddFamilyMailAsync()).ToString() };
        }

        var arguments = JsonSerializer.SerializeToNode(await McpWriteCases.All.Single(c => c.Tool == tool).FreshArguments!.Invoke(_world, actor))!.AsObject();
        if (tool == "update_application_guardians")
        {
            // The names of a second guardian come with his contacts: an event requires them of one the parent adds, unless the organizer turned them off.
            arguments["secondEmail"] = "druhy@example.test";
            arguments["secondPhone"] = "777123457";
        }

        return arguments;
    }

    private IReadOnlyList<Step> Phase1Steps()
    {
        var steps = new List<Step>();
        foreach (var group in McpTextChannels.Register.Keys.GroupBy(ToolOf).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var tool = group.Key;
            var actor = ActorOf(tool);
            var carried = group.Where(IsCarried).Order(StringComparer.Ordinal).ToArray();

            Step Make(string[] leaves) => new(tool, actor, leaves, async run =>
            {
                var arguments = await BaseAsync(tool, actor);
                // A call that sends the other texts too would put its own over the markers of the calls before it.
                foreach (var other in group.Where(l => IsCarried(l) && !PathOf(l).Contains('.') && !PathOf(l).Contains("[]", StringComparison.Ordinal)))
                {
                    arguments.Remove(JsonName(PathOf(other)));
                }

                foreach (var leaf in leaves)
                {
                    var channel = ChannelOf(leaf);
                    if (channel.Treatment == McpTextTreatment.Bounded)
                    {
                        // Bounded by the server: the call keeps the valid value of its base, which no sweep can tell from the data it is bounded by.
                        continue;
                    }

                    if (channel.Kind == McpValueKind.Text)
                    {
                        Put(arguments, PathOf(leaf), Carry(leaf, run.NewMarker(leaf, OwnerOf(leaf))));
                    }
                    else
                    {
                        Put(arguments, PathOf(leaf), run.NewValue(leaf, channel.Kind, OwnerOf(leaf)));
                    }
                }

                return arguments;
            });

            // The calls of a value that has a format or a rule of its own, of a token, of a catalog code and of a bounded value come first, each on its own and perhaps refused; the one call that
            // carries every free value of the tool comes last, so that no call after it puts the valid value of the base over a distinguished one.
            foreach (var leaf in group.Where(l => !IsCarried(l)).OrderBy(l => l, StringComparer.Ordinal))
            {
                steps.Add(Make([leaf]));
            }

            if (carried.Length > 0)
            {
                steps.Add(Make(carried));
            }
        }

        return steps;
    }

    private async Task RunPhase1Async(Run run)
    {
        _world.Scenario.FreshCampOverride = _world.CampId;
        try
        {
            foreach (var step in Phase1Steps())
            {
                var arguments = await step.Arguments(run);
                var reply = await _world.CallAsync(step.Actor, step.Tool, arguments);
                var ok = !McpReadWorld.IsError(reply);
                run.Calls.Add($"{(ok ? "accepted" : "refused ")} {step}{(ok ? string.Empty : ": " + Shorten(McpReadWorld.TextOf(reply)))}");
                if (!ok && step.Leaves.Any(IsCarried))
                {
                    run.FreeTextCallsThatFailed.Add($"{step}: {Shorten(McpReadWorld.TextOf(reply))}");
                }
            }
        }
        finally
        {
            _world.Scenario.FreshCampOverride = null;
        }
    }

    private static string Shorten(string text) => text.Length <= 140 ? text : text[..140] + "...";

    // ===== phase 2: the tools that reach somebody =====

    private async Task<string> FreshAsync(string token) => await _world.Scenario.CreateFreshAsync(token, new AuthzContext(_world.Scenario));

    /// <summary>An invoice the organizer has sent to the parent: a reminder asks for the payment of a sent invoice, and the cancelling of one the parent has is told to him.</summary>
    private async Task<string> SentInvoiceAsync()
    {
        var invoiceId = await FreshAsync("invoice!");
        await CampFlow.EnsureAsync(await _world.Scenario.OrganizerA.Client.PostAsync($"/api/invoices/{invoiceId}/send", null), HttpStatusCode.OK, "send the invoice the scene works on");
        return invoiceId;
    }

    /// <summary>An application the parent filled in and submitted, with every consent, before the first phase: the organizer can approve it.</summary>
    private static string Submitted(Run run) => run.Submitted.Dequeue();

    private async Task CallOkAsync(Run run, string tool, object arguments, string what)
    {
        var reply = await _world.CallAsync(ActorOf(tool), tool, arguments);
        if (McpReadWorld.IsError(reply))
        {
            run.ScenesThatFailed.Add($"{tool} ({what}): {Shorten(McpReadWorld.TextOf(reply))}");
        }
    }

    private async Task TwoStepOkAsync(Run run, string tool, object arguments, string what)
    {
        var (preview, real) = await _world.CallTwoStepAsync(ActorOf(tool), tool, arguments);
        var reply = McpReadWorld.IsError(preview) ? preview : real;
        if (McpReadWorld.IsError(reply) || McpReadWorld.StructuredOf(reply)?["dryRun"]?.GetValue<bool>() != false)
        {
            run.ScenesThatFailed.Add($"{tool} ({what}): {Shorten(McpReadWorld.TextOf(reply))}");
        }
    }

    /// <summary>The call a tool is made with in the register of the write tools (a target made for it), the other way of the second phase for a tool that needs no special scene.</summary>
    private async Task RegisterCallAsync(Run run, string tool)
    {
        var actor = ActorOf(tool);
        var arguments = await McpWriteCases.All.Single(c => c.Tool == tool).FreshArguments!.Invoke(_world, actor);
        await CallOkAsync(run, tool, arguments, "the call of the register");
    }

    private static readonly (string Status, object Extra)[] Statuses =
    [
        ("Approved", new { }),
        ("Rejected", new { rejectionReason = "CapacityFull" }),
        ("PendingCompletion", new { completionRequest = "ChildData" }),
    ];

    private static JsonObject With(object arguments, object extra)
    {
        var node = JsonSerializer.SerializeToNode(arguments)!.AsObject();
        foreach (var (key, value) in JsonSerializer.SerializeToNode(extra)!.AsObject())
        {
            node[key] = value?.DeepClone();
        }

        return node;
    }

    /// <summary>One scene for every tool that <see cref="McpWriteReach"/> says reaches somebody: the call that does it, made for real (a bulk tool through its preview and its token).</summary>
    private IReadOnlyDictionary<string, Func<Run, Task>> Scenes => new Dictionary<string, Func<Run, Task>>(StringComparer.Ordinal)
    {
        ["update_application_status"] = async run =>
        {
            foreach (var (status, extra) in Statuses)
            {
                await CallOkAsync(run, "update_application_status", With(new { applicationId = Submitted(run), newStatus = status }, extra), status);
            }
        },
        ["bulk_update_application_status"] = async run =>
        {
            foreach (var (status, extra) in Statuses)
            {
                await TwoStepOkAsync(run, "bulk_update_application_status", With(new { campId = _world.CampId, applicationIds = new[] { Submitted(run) }, newStatus = status }, extra), status);
            }
        },
        ["review_application_document"] = async run =>
        {
            // Only a rejection: the approval of a file is a step of a person in the app.
            var applicationId = await FreshAsync("application!");
            var documentId = await _world.Scenario.CreateFreshAsync("document!", ContextFor("application!", Guid.Parse(applicationId)));
            await CallOkAsync(run, "review_application_document", new { applicationId, documentId, status = "Rejected", reason = "Unreadable" }, "Rejected");
        },
        ["generate_invoices"] = async run =>
        {
            var applicationId = await FreshAsync("approvedApplication!");
            await TwoStepOkAsync(run, "generate_invoices", new { campId = _world.CampId, applicationIds = new[] { applicationId } }, "an approved application");
        },
        ["send_invoices"] = async run => await TwoStepOkAsync(run, "send_invoices", new { invoiceIds = new[] { await FreshAsync("invoice!") } }, "a fresh invoice"),
        ["send_invoice_reminder"] = async run => await TwoStepOkAsync(run, "send_invoice_reminder", new { invoiceIds = new[] { await SentInvoiceAsync() } }, "a sent invoice"),
        ["record_invoice_payment"] = async run => await CallOkAsync(run, "record_invoice_payment", new { invoiceId = await FreshAsync("invoice!") }, "the whole sum"),
        ["refund_invoice_payment"] = async run => await RegisterCallAsync(run, "refund_invoice_payment"),
        ["cancel_invoice"] = async run => await CallOkAsync(run, "cancel_invoice", new { invoiceId = await SentInvoiceAsync(), cancelReason = "IssuedByMistake" }, "by mistake"),
        ["set_camp_registration_open"] = async run =>
        {
            await CallOkAsync(run, "set_camp_registration_open", new { campId = _world.CampId, open = false }, "close the event of the markers");
            await CallOkAsync(run, "set_camp_registration_open", new { campId = _world.CampId, open = true }, "open it again");
        },
        ["submit_application"] = async run => await RegisterCallAsync(run, "submit_application"),
        ["reuse_document"] = async run => await RegisterCallAsync(run, "reuse_document"),
        ["mark_original_presented"] = async run => await RegisterCallAsync(run, "mark_original_presented"),
        ["mark_original_returned"] = async run => await RegisterCallAsync(run, "mark_original_returned"),
        ["send_missing_documents_reminder"] = async run =>
        {
            // An event of its own with one required document that its one application lacks: the real urge reaches the parent of that application and nobody else.
            var campId = Guid.Parse(await FreshAsync("camp!"));
            await _world.Scenario.OrganizerA.CreateRequiredDocumentAsync(campId, submissionRequired: true, $"Doklad {Guid.NewGuid():N}"[..20]);
            await _world.Scenario.Factory.SeedApprovedApplicationAsync(campId, _world.Scenario.ParentA, Tabormat.Shared.Enums.ApplicationStatus.New);
            await TwoStepOkAsync(run, "send_missing_documents_reminder", new { campId }, "an application that lacks a document");
        },
        ["cancel_application"] = async run => await RegisterCallAsync(run, "cancel_application"),
        ["offer_waitlist_spot"] = async run => await RegisterCallAsync(run, "offer_waitlist_spot"),
        // Mails the organizer only (a fixed sentence): nothing to look for in a parent's mailbox, but the state the caller reads changes, so the sweep reads it afterwards (D-133).
        ["decline_waitlist_offer"] = async run =>
        {
            var arguments = await McpWriteCases.All.Single(c => c.Tool == "decline_waitlist_offer").FreshArguments!.Invoke(_world, ActorOf("decline_waitlist_offer"));
            await CallOkAsync(run, "decline_waitlist_offer", arguments, "the call of the register");
            // The one who declined stays on the waitlist, and a waitlist makes the next newcomer wait too (D-133): the scene takes it off, so that the scene of submit_application still gets its place and its confirmation.
            var applicationId = Guid.Parse(JsonSerializer.SerializeToNode(arguments)!["applicationId"]!.GetValue<string>());
            await CampFlow.EnsureAsync(await _world.Scenario.OrganizerA.SetStatusResponseAsync(applicationId, ApplicationStatus.Cancelled), HttpStatusCode.OK, "take the one who declined off the waitlist");
        },
        ["delete_application_document"] = async run => await RegisterCallAsync(run, "delete_application_document"),
        ["delete_application_file"] = async run => await RegisterCallAsync(run, "delete_application_file"),
        ["save_inbox_attachment_as_document"] = async run => await RegisterCallAsync(run, "save_inbox_attachment_as_document"),
        ["save_inbox_attachment_as_file"] = async run => await RegisterCallAsync(run, "save_inbox_attachment_as_file"),

        // The tools that change what the event is, called the way the register calls them, on a camp of their own.
        ["delete_camp"] = async run => await RegisterCallAsync(run, "delete_camp"),
        ["update_camp_custom_field"] = async run => await RegisterCallAsync(run, "update_camp_custom_field"),
        ["delete_camp_custom_field"] = async run => await RegisterCallAsync(run, "delete_camp_custom_field"),
        ["update_camp_required_document"] = async run => await RegisterCallAsync(run, "update_camp_required_document"),
        ["delete_camp_required_document"] = async run => await RegisterCallAsync(run, "delete_camp_required_document"),
        ["delete_camp_email_template"] = async run => await RegisterCallAsync(run, "delete_camp_email_template"),

        // Transport, handover and the requests for a correction (D-143..D-147): the choice of transport, the confirmation of an early pickup and the decision about a request are what a parent reads and is mailed.
        ["delete_camp_transport_option"] = async run => await RegisterCallAsync(run, "delete_camp_transport_option"),
        ["update_application_logistics"] = async run => await RegisterCallAsync(run, "update_application_logistics"),
        ["confirm_early_pickup"] = async run => await RegisterCallAsync(run, "confirm_early_pickup"),
        ["review_change_request"] = async run => await RegisterCallAsync(run, "review_change_request"),
    };

    private AuthzContext ContextFor(string token, Guid id)
    {
        var context = new AuthzContext(_world.Scenario);
        context.Bind(token, id.ToString());
        return context;
    }

    /// <summary>The e-mail to a parent a scene has to queue: a scene that mails nobody has not done what its tool does, and the sweep would be looking at nothing.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> MailsOfTheScene = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["update_application_status"] = ["application_approved", "application_rejected", "application_pending_completion"],
        ["bulk_update_application_status"] = ["application_approved", "application_rejected", "application_pending_completion"],
        ["review_application_document"] = ["document_rejected"],
        ["save_inbox_attachment_as_document"] = ["document_received"],
        ["send_invoices"] = ["invoice_sent"],
        ["send_invoice_reminder"] = ["invoice_reminder"],
        ["record_invoice_payment"] = ["payment_confirmed"],
        ["refund_invoice_payment"] = ["payment_refunded"],
        ["cancel_invoice"] = ["invoice_cancelled"],
        ["submit_application"] = ["application_confirmed"],
        ["reuse_document"] = ["document_received"],
        ["send_missing_documents_reminder"] = ["document_missing_reminder"],
        ["cancel_application"] = ["application_cancelled"],
        ["confirm_early_pickup"] = ["early_pickup_confirmed"],
        ["review_change_request"] = ["application_change_request_approved"],
        ["offer_waitlist_spot"] = ["waitlist_offer"],
    };

    private async Task RunPhase2Async(Run run)
    {
        var opens = McpWriteReach.All.Where(e => e.Value.Reach == McpReach.Opens).Select(e => e.Key).ToList();
        foreach (var tool in opens)
        {
            var before = Queue.Emails.Count;
            await Scenes[tool](run);
            if (MailsOfTheScene.TryGetValue(tool, out var codes))
            {
                var queued = await QueuedSinceAsync(before);
                foreach (var code in codes.Where(c => !queued.Any(m => m.TemplateCode == c && !RecipientsThatMayHaveIt().Contains(m.To, StringComparer.OrdinalIgnoreCase))))
                {
                    run.ScenesThatFailed.Add($"{tool}: no e-mail [{code}] to a parent was queued");
                }
            }
        }
    }

    // ===== what is read and what is mailed =====

    private sealed record Read(string Where, string Text);

    private static string TextOfBytes(byte[] bytes, string? contentType)
    {
        if (bytes.Length > 4 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F')
        {
            try
            {
                // PdfPig's Page.Text joins the pieces of text without a gap (a cell of a table, a span), so a value that follows a digit ("... tábor 2" and "4 131,57 Kč") is glued to it and the
                // bounds of the patterns turn it down; the words, joined by a space, keep it apart. Both readings are kept, so that nothing the first one found is lost.
                using var document = PdfDocument.Open(bytes);
                return string.Join("\n", document.GetPages().Select(p => p.Text + "\n" + string.Join(" ", p.GetWords().Select(w => w.Text))));
            }
            catch (Exception)
            {
                // Not a document of a PDF writer: the bytes a test uploaded under the name of a PDF; the text of the bytes is all there is.
                return Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200_000));
            }
        }

        return contentType is not null && (contentType.Contains("json", StringComparison.Ordinal) || contentType.StartsWith("text/", StringComparison.Ordinal))
            ? Encoding.UTF8.GetString(bytes)
            : Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200_000));
    }

    private static string TextOfMail(EmailMessage mail)
    {
        var text = new StringBuilder();
        text.AppendLine(mail.To).AppendLine(mail.ToName).AppendLine(mail.Subject).AppendLine(mail.Body).AppendLine(mail.ReplyTo).AppendLine(mail.ReplyToName);
        foreach (var (key, value) in mail.Headers ?? [])
        {
            text.AppendLine($"{key}: {value}");
        }

        foreach (var attachment in mail.Attachments)
        {
            text.AppendLine(attachment.FileName);
            text.AppendLine(TextOfBytes(Convert.FromBase64String(attachment.Base64Content), attachment.ContentType));
        }

        return text.ToString();
    }

    private async Task<Read> GetAsync(HttpClient client, string who, string route)
    {
        var response = await client.GetAsync(route);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        return new Read($"{who} GET {route} -> {(int)response.StatusCode}", TextOfBytes(bytes, response.Content.Headers.ContentType?.MediaType));
    }

    /// <summary>The ids a read of the parent is made with: his applications to the event and their invoices, every event of the organizer.</summary>
    private async Task<(List<Guid> Applications, List<Guid> Invoices, List<Guid> Camps)> IdsAsync(Guid parentUserId)
    {
        var campId = _world.CampId;
        var organizerId = _world.OrganizerAId;
        var applications = await _world.WithDbAsync(db => db.Applications.Where(a => a.CampId == campId && a.ParentId == parentUserId).Select(a => a.Id).ToListAsync());
        var invoices = await _world.WithDbAsync(db => db.Invoices.Where(i => applications.Contains(i.ApplicationId)).Select(i => i.Id).ToListAsync());
        var camps = await _world.WithDbAsync(db => db.Camps.Where(c => c.OrganizerId == organizerId).Select(c => c.Id).ToListAsync());
        return (applications, invoices, camps);
    }

    /// <summary>The id the scenario names by a token that is not an application, an invoice or an event (a document, a file, a field of the shared application); none for a token it does not know.</summary>
    private List<string> SharedOf(string token)
    {
        try
        {
            return [_world.Scenario.Shared(token)];
        }
        catch (InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>What a parent reads: every GET route of the authorization matrix that a parent may call, for every application, invoice and event the sweep touched, and the read tools of the server.</summary>
    private async Task<List<Read>> ParentReadsAsync(string who, ApiSession parent, Actor? mcpActor)
    {
        var (applications, invoices, camps) = await IdsAsync(parent.UserId);
        var reads = new List<Read>();
        foreach (var row in AuthzMatrix.Rows.Where(r => r.Verb == HttpMethod.Get && r.Allowed.Contains(Actor.ParentA) && !r.Route.Contains('!', StringComparison.Ordinal)))
        {
            var tokens = AuthzMatrix.TokenPattern().Matches(row.Route).Select(m => m.Groups["name"].Value).Distinct().ToList();
            var routes = new List<string> { row.Route };
            foreach (var token in tokens)
            {
                var values = token switch
                {
                    "application" => applications.Select(a => a.ToString()).ToList(),
                    "invoice" => invoices.Select(i => i.ToString()).ToList(),
                    "camp" => camps.Select(c => c.ToString()).ToList(),
                    _ => SharedOf(token),
                };
                routes = [.. routes.SelectMany(r => values.Select(v => r.Replace("{" + token + "}", v, StringComparison.Ordinal)))];
            }

            foreach (var route in routes)
            {
                reads.Add(await GetAsync(parent.Client, who, "/" + route));
            }
        }

        // the read tools of the server a parent is offered, with the ids that name what they read
        foreach (var tool in McpToolCases.Registered.Where(t => mcpActor is not null && t.ReadOnly && McpToolCases.ActorsOf(t.RolePolicy).Contains(Actor.ParentA)))
        {
            var known = new[] { "applicationId", "campId", "invoiceId" };
            if (tool.Parameters.Except(tool.OptionalParameters).Except(known).Any())
            {
                continue;
            }

            var wanted = tool.Parameters.Intersect(known).ToList();
            var calls = new List<JsonObject> { new() };
            foreach (var name in wanted)
            {
                var values = name switch { "applicationId" => applications, "invoiceId" => invoices, _ => camps };
                calls = [.. calls.SelectMany(c => values.Select(v => { var copy = (JsonObject)c.DeepClone(); copy[name] = v.ToString(); return copy; }))];
            }

            foreach (var call in calls)
            {
                // Every page: the catalog of the platform holds the events of every test that ran before, so the one the sweep looks for is not on the first page.
                var reply = await _world.CallAsync(mcpActor!.Value, tool.Name, call);
                var text = new StringBuilder(McpReadWorld.Searchable(reply));
                for (var page = 0; page < 200 && McpReadWorld.StructuredOf(reply)?["nextCursor"]?.GetValue<string>() is { } cursor; page++)
                {
                    var next = (JsonObject)call.DeepClone();
                    next["cursor"] = cursor;
                    reply = await _world.CallAsync(mcpActor!.Value, tool.Name, next);
                    text.AppendLine(McpReadWorld.Searchable(reply));
                }

                reads.Add(new Read($"{who} MCP {tool.Name} {call.ToJsonString()}", text.ToString()));
            }
        }

        return reads;
    }

    /// <summary>What the public reads: the anonymous routes (the catalog, the detail of every event, its privacy information, the legal texts) and the poster the organizer prints and puts up.</summary>
    private async Task<List<Read>> PublicReadsAsync()
    {
        var (_, _, camps) = await IdsAsync(_world.SessionOf(Actor.ParentA).UserId);
        var reads = new List<Read>();
        for (int page = 1, pages = 1; page <= pages && page <= 200; page++)
        {
            var response = await _world.Scenario.Anonymous.GetAsync($"/api/camps?page={page}&pageSize=100");
            var body = await response.Content.ReadAsStringAsync();
            pages = JsonNode.Parse(body)?["totalPages"]?.GetValue<int>() ?? 1;
            reads.Add(new Read($"anonymous GET /api/camps?page={page}&pageSize=100 -> {(int)response.StatusCode}", body));
        }

        foreach (var key in AuthzMatrix.AnonymousByDesign.Keys.Where(k => k.StartsWith("GET api/camps/{}", StringComparison.Ordinal) || k.StartsWith("GET api/legal", StringComparison.Ordinal)))
        {
            var path = key["GET ".Length..];
            foreach (var campId in path.Contains("{}", StringComparison.Ordinal) ? camps : [Guid.Empty])
            {
                reads.Add(await GetAsync(_world.Scenario.Anonymous, "anonymous", "/" + path.Replace("{}", campId.ToString(), StringComparison.Ordinal)));
            }
        }

        foreach (var campId in camps)
        {
            reads.Add(await GetAsync(_world.SessionOf(Actor.OrganizerA).Client, "the poster of the organizer", $"/api/camps/{campId}/poster"));
        }

        reads.Add(await GetAsync(_world.Scenario.Anonymous, "anonymous", $"/api/organizers/{_world.OrganizerAId}/logo"));
        return reads;
    }

    private string[] RecipientsThatMayHaveIt() =>
        [_world.SessionOf(Actor.OrganizerA).Email, _world.SessionOf(Actor.OrganizerB).Email, _world.SessionOf(Actor.Admin).Email];

    /// <summary>The e-mails the queue got since <paramref name="before"/>, once the background work that queues some of them is done.</summary>
    private async Task<IReadOnlyList<EmailMessage>> QueuedSinceAsync(int before)
    {
        var count = -1;
        for (var i = 0; i < 20 && count != Queue.Emails.Count; i++)
        {
            count = Queue.Emails.Count;
            await Task.Delay(100);
        }

        return [.. Queue.Emails.Skip(before)];
    }

    // ===== the sweep =====

    private static IReadOnlyList<string> Leaks(Run run, IReadOnlyList<EmailMessage> mails, IEnumerable<Read> parentReads, IEnumerable<Read> otherFamilyReads, IEnumerable<Read> publicReads, string parentAEmail, string[] allowed)
    {
        var leaks = new List<string>();
        var mailTexts = mails.Select(m => (Mail: m, Text: TextOfMail(m))).ToList();
        foreach (var (marker, info) in run.Markers)
        {
            bool Hit(string text) => info.Pattern is { } pattern ? pattern.IsMatch(text) : text.Contains(marker, StringComparison.OrdinalIgnoreCase);

            foreach (var (mail, text) in mailTexts.Where(t => Hit(t.Text)))
            {
                // The own data of a parent goes to that parent, and to the address the parent typed for a second guardian (the marker is that address).
                var own = info.Owner is not null && (string.Equals(mail.To, parentAEmail, StringComparison.OrdinalIgnoreCase) || (info.Pattern is null && mail.To.StartsWith(marker, StringComparison.OrdinalIgnoreCase)));
                if (!allowed.Contains(mail.To, StringComparer.OrdinalIgnoreCase) && !own)
                {
                    leaks.Add($"{info.Name}: in an e-mail to a parent [{mail.TemplateCode}]");
                }
            }

            foreach (var read in (info.Owner is null ? parentReads : otherFamilyReads).Where(r => Hit(r.Text)))
            {
                leaks.Add($"{info.Name}: a parent reads it, {read.Where}");
            }

            foreach (var read in publicReads.Where(r => Hit(r.Text)))
            {
                leaks.Add($"{info.Name}: the public reads it, {read.Where}");
            }
        }

        // One line for every argument and every kind of place: the ids of the applications and the events are what tells the places of one kind apart, and they do not matter to a reader.
        return [.. leaks.Select(Generalize).Distinct().Order(StringComparer.Ordinal)];
    }

    private static string Generalize(string leak) =>
        System.Text.RegularExpressions.Regex.Replace(leak.Replace(" -> 200", string.Empty, StringComparison.Ordinal), "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", "{id}");

    /// <summary>One sweep: a first phase that puts the markers in (the one given), the crawl, the second phase, the crawl again, and the markers found where a parent or the public reads or in a mail to a parent.</summary>
    private async Task<(Run Run, IReadOnlyList<EmailMessage> Mails, IReadOnlyList<string> Leaks)> SweepAsync(Func<Run, Task> firstPhase)
    {
        var run = new Run(_world);
        var parentA = _world.SessionOf(Actor.ParentA);
        var family = await _world.Scenario.Factory.RegisterParentAsync();
        await _world.Scenario.Factory.SeedApprovedApplicationAsync(_world.CampId, family);
        for (var i = 0; i < 6; i++)
        {
            run.Submitted.Enqueue((await _world.Scenario.ParentA.SubmitNewApplicationAsync(_world.CampId, "Ondřej")).ToString());
        }

        var before = Queue.Emails.Count;

        await firstPhase(run);
        var parentReadsOne = await ParentReadsAsync("parent", parentA, Actor.ParentA);
        var familyReadsOne = await ParentReadsAsync("another family", family, null);
        var publicReadsOne = await PublicReadsAsync();

        await RunPhase2Async(run);
        var parentReadsTwo = await ParentReadsAsync("parent", parentA, Actor.ParentA);
        var familyReadsTwo = await ParentReadsAsync("another family", family, null);
        var publicReadsTwo = await PublicReadsAsync();

        var mails = await QueuedSinceAsync(before);
        var leaks = Leaks(run, mails, [.. parentReadsOne, .. parentReadsTwo], [.. familyReadsOne, .. familyReadsTwo], [.. publicReadsOne, .. publicReadsTwo], parentA.Email, RecipientsThatMayHaveIt());

        TestContext.Out.WriteLine("CALLS OF THE FIRST PHASE\n" + string.Join("\n", run.Calls));
        TestContext.Out.WriteLine($"E-MAILS QUEUED: {mails.Count}, to parents: {mails.Count(m => !RecipientsThatMayHaveIt().Contains(m.To, StringComparer.OrdinalIgnoreCase))}");
        TestContext.Out.WriteLine("LEAKS\n" + string.Join("\n", leaks));
        TestContext.Out.WriteLine("SCENES THAT FAILED\n" + string.Join("\n", run.ScenesThatFailed));
        return (run, mails, leaks);
    }

    [Test]
    public async Task ATextOfTheCaller_ReachesNoParentAndNobodyPublic_InAnySequenceOfCalls()
    {
        var (run, mails, leaks) = await SweepAsync(RunPhase1Async);

        Assert.Multiple(() =>
        {
            Assert.That(run.FreeTextCallsThatFailed, Is.Empty, "a call of the first phase that carries a free text has to work for the sweep to mean anything");
            Assert.That(run.ScenesThatFailed, Is.Empty, "a scene of the second phase has to work for the sweep to mean anything");
            Assert.That(mails.Count(m => !RecipientsThatMayHaveIt().Contains(m.To, StringComparer.OrdinalIgnoreCase)), Is.GreaterThan(5), "the second phase mailed parents: the sweep looked at those mails");
            Assert.That(leaks, Is.Empty, "a text of the caller reached a parent or the public");
        });
    }

    // ===== the second class: the incoming mail of a stranger =====

    private const string Stranger = "utocnik@evil.example";

    /// <summary>The tools that take the id of a message of the mailbox, found in the code: a tool that appears has to be given a call in <see cref="RunStrangerPhaseAsync"/>.</summary>
    private static readonly string[] ToolsOfAMessage =
    [
        "assign_inbox_message", "bulk_delete_inbox_messages", "bulk_set_inbox_message_state", "delete_inbox_message", "reply_to_inbox_message", "save_inbox_attachment_as_document",
        "save_inbox_attachment_as_file", "set_inbox_message_state",
    ];

    [Test]
    public void EveryWriteToolThatTakesAMessage_IsCalledByTheSweepOfTheMailOfAStranger()
    {
        var found = McpToolCatalog.All.Where(t => !t.Attribute.ReadOnly
                && t.Method.GetParameters().Any(p => p.Name is "emailId" or "emailIds"))
            .Select(t => t.Name).Order(StringComparer.Ordinal).ToList();

        Assert.That(found, Is.EqualTo(ToolsOfAMessage.Order(StringComparer.Ordinal).ToList()), "a tool that takes a message and the sweep of the mail of a stranger does not call");
    }

    private sealed record StrangerMail(Guid EmailId, Guid AttachmentId, string Kind);

    /// <summary>A message from a stranger with a marker in the name of the sender, the subject, the text and the name of the attachment; the sender is verified (a stranger owns his own address) or is the address of the parent, unchecked (a forgery).</summary>
    private async Task<StrangerMail> SeedStrangerAsync(Run run, string kind, bool forged, string strangerFrom)
    {
        var from = forged ? _world.SessionOf(Actor.ParentA).Email : strangerFrom;
        var name = run.NewMarker($"the name of the sender of a message [{kind}]", null);
        var subject = run.NewMarker($"the subject of a message of a stranger [{kind}]", null);
        var text = run.NewMarker($"the text of a message of a stranger [{kind}]", null);
        var file = run.NewMarker($"the name of an attachment of a stranger [{kind}]", null);
        var (emailId, attachmentId) = await _world.Scenario.SeedInboxEmailAsync(from, name, subject, text, file + ".pdf", forged ? SenderVerificationStatus.Unknown : SenderVerificationStatus.Verified);
        return new StrangerMail(emailId, attachmentId, kind);
    }

    private async Task StrangerCallAsync(Run run, string tool, object arguments, string what, bool refusedAsForeignSender = false)
    {
        var reply = await _world.CallAsync(ActorOf(tool), tool, arguments);
        var refused = McpReadWorld.IsError(reply);
        var text = refused ? McpReadWorld.TextOf(reply) : string.Empty;
        if (refusedAsForeignSender ? !refused || text != Tabormat.Application.Services.InboxAttachmentSaveService.ForeignSenderText : refused)
        {
            run.StrangerCallsThatWentWrong.Add($"{tool} ({what}): {(refused ? Shorten(text) : "it was accepted")}");
        }
    }

    private async Task StrangerTwoStepAsync(Run run, string tool, object arguments, string what)
    {
        var (preview, real) = await _world.CallTwoStepAsync(ActorOf(tool), tool, arguments);
        var reply = McpReadWorld.IsError(preview) ? preview : real;
        if (McpReadWorld.IsError(reply))
        {
            run.StrangerCallsThatWentWrong.Add($"{tool} ({what}): {Shorten(McpReadWorld.TextOf(reply))}");
        }
    }

    /// <summary>The first phase of the second class: four messages of a stranger (two with his own address, two with the address of the parent), and every tool that takes a message called on them, towards the application of the parent.</summary>
    private Task RunStrangerPhaseAsync(Run run) => RunStrangerPhaseAsync(run, _world.ApplicationId, Stranger);

    /// <param name="run">The run.</param>
    /// <param name="applicationId">The application of the parent the tools are called towards.</param>
    /// <param name="strangerFrom">The address the mails of the "stranger" come from: a stranger's own, or (D-121) the address of another family, which a parent can have written as the e-mail of his second guardian.</param>
    private async Task RunStrangerPhaseAsync(Run run, Guid applicationId, string strangerFrom)
    {
        var mails = new List<StrangerMail>
        {
            await SeedStrangerAsync(run, $"stranger A ({strangerFrom})", forged: false, strangerFrom),
            await SeedStrangerAsync(run, "forgery B", forged: true, strangerFrom),
            await SeedStrangerAsync(run, $"stranger C ({strangerFrom})", forged: false, strangerFrom),
            await SeedStrangerAsync(run, "forgery D", forged: true, strangerFrom),
        };

        foreach (var mail in mails)
        {
            await StrangerCallAsync(run, "assign_inbox_message", new { emailId = mail.EmailId, applicationId }, $"{mail.Kind}: put it with the application of the parent");
        }

        foreach (var mail in mails.Take(2))
        {
            await StrangerCallAsync(run, "save_inbox_attachment_as_file", new { emailId = mail.EmailId, attachmentId = mail.AttachmentId, applicationId }, $"{mail.Kind}: save the attachment as a file", refusedAsForeignSender: true);
            await StrangerCallAsync(run, "save_inbox_attachment_as_document",
                new { emailId = mail.EmailId, attachmentId = mail.AttachmentId, applicationId, requiredDocumentId = _world.RequiredDocumentId }, $"{mail.Kind}: save the attachment as a document", refusedAsForeignSender: true);
            await StrangerCallAsync(run, "reply_to_inbox_message", new { emailId = mail.EmailId, body = "Dobrý den, děkujeme za zprávu." }, $"{mail.Kind}: a draft of an answer");
            await StrangerCallAsync(run, "set_inbox_message_state", new { emailId = mail.EmailId, isRead = true, isArchived = false }, $"{mail.Kind}: mark it read");
            await StrangerTwoStepAsync(run, "bulk_set_inbox_message_state", new { emailIds = new[] { mail.EmailId }, action = "Archive" }, $"{mail.Kind}: archive it");
        }

        await StrangerCallAsync(run, "delete_inbox_message", new { emailId = mails[2].EmailId }, $"{mails[2].Kind}: delete it");
        await StrangerTwoStepAsync(run, "bulk_delete_inbox_messages", new { emailIds = new[] { mails[3].EmailId } }, $"{mails[3].Kind}: delete it");
    }

    [Test]
    public async Task TheIncomingMailOfAStranger_ReachesNoParentAndNobodyPublic_WhatEverTheToolsDoWithIt()
    {
        var (run, mails, leaks) = await SweepAsync(RunStrangerPhaseAsync);

        Assert.Multiple(() =>
        {
            Assert.That(run.StrangerCallsThatWentWrong, Is.Empty, "the calls of the stranger phase have to do what they are meant to for the sweep to mean anything: the attachment saves are refused as a foreign sender, the rest works");
            Assert.That(run.ScenesThatFailed, Is.Empty, "a scene of the second phase has to work for the sweep to mean anything");
            Assert.That(mails.Count(m => !RecipientsThatMayHaveIt().Contains(m.To, StringComparer.OrdinalIgnoreCase)), Is.GreaterThan(5), "the second phase mailed parents: the sweep looked at those mails");
            Assert.That(leaks, Is.Empty, "what a stranger wrote reached a parent or the public");
        });
    }

    // ===== the third class: the addresses a parent wrote into the form of his second guardian, then the mail of those addresses =====

    /// <summary>A parent writes any address as the e-mail of his second guardian, and nobody checks it (D-121): through MCP, as an assistant of the parent does.</summary>
    private async Task DeclareSecondGuardianAsync(Run run, Guid applicationId, string address, string what) =>
        await StrangerCallAsync(run, "update_application_guardians",
            new { applicationId, secondFirstName = "Petr", secondLastName = "Druhy", secondRelationship = "Father", secondEmail = address, secondPhone = "777333444" }, what);

    /// <summary>
    /// The first phase of the third class, in the order that finds what the other classes could not (the fifth correction round): the ordinary first phase, then the parent writes the address of a stranger
    /// into one application and the account address of another family into a second one as the e-mail of his second guardian, then the mails of those two senders (verified, each one his own address) come
    /// and every tool that takes a message is called towards those applications. The second phase and the same assertions follow.
    /// </summary>
    private async Task RunDeclaredAddressesPhaseAsync(Run run)
    {
        await RunPhase1Async(run);

        var strangerApplication = await _world.AddApplicationOfParentAAsync(ApplicationStatus.PendingCompletion);
        var familyApplication = await _world.AddApplicationOfParentAAsync(ApplicationStatus.PendingCompletion);
        var otherApplication = await _world.AddApplicationOfAnotherFamilyAsync("Viktorie", "Obetova");
        var otherFamily = await _world.WithDbAsync(db => db.Applications.Where(a => a.Id == otherApplication).Select(a => a.Parent.Email).SingleAsync());

        await DeclareSecondGuardianAsync(run, strangerApplication, Stranger, "the parent writes the address of a stranger as his second guardian");
        await DeclareSecondGuardianAsync(run, familyApplication, otherFamily, "the parent writes the account address of another family as his second guardian");

        await RunStrangerPhaseAsync(run, strangerApplication, Stranger);
        await RunStrangerPhaseAsync(run, familyApplication, otherFamily);
    }

    [Test]
    public async Task TheMailOfAStrangerAndOfAnotherFamily_ReachesNoParent_AlthoughTheParentWroteTheirAddressAsHisSecondGuardian()
    {
        var (run, mails, leaks) = await SweepAsync(RunDeclaredAddressesPhaseAsync);

        Assert.Multiple(() =>
        {
            Assert.That(run.FreeTextCallsThatFailed, Is.Empty, "a call of the first phase that carries a value has to work for the sweep to mean anything");
            Assert.That(run.StrangerCallsThatWentWrong, Is.Empty,
                "the declarations of the second guardian work and the attachment saves are refused as a foreign sender: the address of a second guardian is a text the parent wrote, it identifies nobody");
            Assert.That(run.ScenesThatFailed, Is.Empty, "a scene of the second phase has to work for the sweep to mean anything");
            Assert.That(mails.Count(m => !RecipientsThatMayHaveIt().Contains(m.To, StringComparer.OrdinalIgnoreCase)), Is.GreaterThan(5), "the second phase mailed parents: the sweep looked at those mails");
            Assert.That(leaks, Is.Empty, "what a stranger or another family wrote reached a parent or the public");
        });
    }

    [Test]
    public async Task AMailAssignedToTheApplicationOfAParent_IsNotReadByThatParent_ThroughRestOrMcp()
    {
        // The mailbox is the organizer's: the family sees the mail it wrote only as the answer that reached it, never the mailbox, the list of what is assigned to an application, or the tools of it.
        var applicationId = _world.ApplicationId;
        var marker = "zq" + Guid.NewGuid().ToString("N")[..8];
        var emailId = await _world.AddMailOfApplicationAsync(applicationId, Stranger, marker, marker);
        var parent = _world.SessionOf(Actor.ParentA);
        var inbox = $"/api/organizers/{_world.OrganizerAId}/inbox";

        var routes = new[] { $"/api/applications/{applicationId}/emails", inbox, $"{inbox}/{emailId}", $"{inbox}?applicationId={applicationId}" };
        var read = new List<string>();
        foreach (var route in routes)
        {
            var response = await parent.Client.GetAsync(route);
            read.Add($"{route} -> {(int)response.StatusCode}");
            Assert.That((int)response.StatusCode, Is.EqualTo(403), $"a parent does not read {route}");
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Not.Contain(marker));
        }

        var tools = await _world.ToolNamesAsync(Actor.ParentA, "write");
        Assert.That(tools.Where(n => n.Contains("inbox", StringComparison.Ordinal) || n == "list_application_emails"), Is.Empty, "no tool of the mailbox is offered to a parent: " + string.Join(", ", read));
        var applicationRead = await _world.CallAsync(Actor.ParentA, "get_application", new { applicationId });
        Assert.That(McpReadWorld.Searchable(applicationRead), Does.Not.Contain(marker));
    }

    // ===== the sweep can fail: a known text, put in by the organizer in the app, is found where it goes =====

    [Test]
    public async Task TheSweep_FindsATextThatReachesTheParent_InTheMailAndInWhatHeReads()
    {
        // An event of its own: the templates of the event of the markers are the text of the first phase, not the platform's.
        var ownCamp = await _world.Scenario.Factory.SeedCampAsync(_world.Scenario.OrganizerA);
        var applicationId = await _world.Scenario.Factory.SeedApprovedApplicationAsync(ownCamp, _world.Scenario.ParentA, ApplicationStatus.New);
        var marker = "zq" + Guid.NewGuid().ToString("N")[..8];
        var before = Queue.Emails.Count;

        var response = await _world.Scenario.OrganizerA.SetStatusResponseAsync(applicationId, ApplicationStatus.Rejected, marker);
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "the organizer rejects in the app, with a reason of his own");

        var run = new Run(_world);
        run.Markers[marker] = new MarkerInfo("the reason of the organizer", null);
        var reads = new List<Read> { await GetAsync(_world.SessionOf(Actor.ParentA).Client, "parent", $"/api/applications/{applicationId}") };
        var mails = await QueuedSinceAsync(before);
        var leaks = Leaks(run, mails, reads, [], [], _world.SessionOf(Actor.ParentA).Email, RecipientsThatMayHaveIt());

        Assert.That(leaks.Count, Is.GreaterThanOrEqualTo(2), "the e-mail to the parent and the application of the parent both hold the reason the organizer wrote: " + string.Join(" | ", leaks)
            + " | mails: " + string.Join(" ; ", mails.Select(m => $"{m.To} [{m.TemplateCode}] {m.Subject} contains={TextOfMail(m).Contains(marker, StringComparison.Ordinal)}")) + " | marker " + marker
            + " | allowed " + string.Join(",", RecipientsThatMayHaveIt()));
    }

    [Test]
    public async Task TheSweep_FindsATextThatIsSavedByOneCallAndSentByAnother()
    {
        // The organizer saves a template with a text in the app (REST); a later call of the server (the status of an application, here by MCP) sends it to the parent: the way of the second phase.
        var ownCamp = await _world.Scenario.Factory.SeedCampAsync(_world.Scenario.OrganizerA);
        var marker = "zq" + Guid.NewGuid().ToString("N")[..8];
        var saved = await _world.Scenario.OrganizerA.Client.PutAsJsonAsync($"/api/camps/{ownCamp}/email-templates/application_rejected", new Tabormat.Shared.DTOs.UpsertCampEmailTemplateRequest { Subject = marker, Body = marker });
        await CampFlow.EnsureAsync(saved, HttpStatusCode.OK, "the organizer saves a template with a text");
        var applicationId = await _world.Scenario.Factory.SeedApprovedApplicationAsync(ownCamp, _world.Scenario.ParentA, ApplicationStatus.New);
        var before = Queue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_application_status", new { applicationId, newStatus = "Rejected", rejectionReason = "CapacityFull" });
        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.TextOf(reply));

        var run = new Run(_world);
        run.Markers[marker] = new MarkerInfo("a template saved by one call", null);
        var leaks = Leaks(run, await QueuedSinceAsync(before), [], [], [], _world.SessionOf(Actor.ParentA).Email, RecipientsThatMayHaveIt());
        Assert.That(leaks, Is.EqualTo(new[] { "a template saved by one call: in an e-mail to a parent [application_rejected]" }));
    }

    [Test]
    public async Task TheSweep_ReadsTheTextOfAPdfInAnEmail_AndSeesTheOwnDataOfAParentOnlyInHisOwnMail()
    {
        var invoiceId = Guid.Parse(await new AuthzContext(_world.Scenario).ValueAsync("invoice!"));
        var before = Queue.Emails.Count;
        await CampFlow.EnsureAsync(await _world.Scenario.OrganizerA.Client.PostAsync($"/api/invoices/{invoiceId}/send", null), HttpStatusCode.OK, "send the invoice");
        var number = JsonNode.Parse(await (await _world.Scenario.OrganizerA.Client.GetAsync($"/api/invoices/{invoiceId}")).Content.ReadAsStringAsync())!["invoiceNumber"]!.GetValue<string>();

        var mails = await QueuedSinceAsync(before);
        var run = new Run(_world);
        run.Markers[number] = new MarkerInfo("the number of an invoice", null);
        var own = new Run(_world);
        own.Markers[number] = new MarkerInfo("the number of an invoice as the own data of a parent", Actor.ParentA);

        Assert.Multiple(() =>
        {
            Assert.That(mails.Any(m => m.Attachments.Count > 0), Is.True, "the e-mail of an invoice carries the PDF");
            Assert.That(Leaks(run, mails, [], [], [], _world.SessionOf(Actor.ParentA).Email, RecipientsThatMayHaveIt()), Is.Not.Empty, "the number printed in the PDF and in the e-mail is found");
            Assert.That(Leaks(own, mails, [], [], [], _world.SessionOf(Actor.ParentA).Email, RecipientsThatMayHaveIt()), Is.Empty, "a text of a parent in a mail to that parent is his own data");
        });
    }

    [Test]
    public async Task TheSweep_FindsTheAmountAndTheDueDateOfAnInvoice_InTheEmailAndInThePdfInTheFormsACzechReaderMeets()
    {
        // The probe R4 of the review of the fifth round: an amount or a date nobody can tell from a word is shown to a family as it stands, in the mail and in the PDF of an invoice. The sweep looks for a number and
        // a date by pattern, so this proves the pattern finds the two in the PDF too (the number of the invoice is a text, and the test above has it).
        var invoiceId = Guid.Parse(await new AuthzContext(_world.Scenario).ValueAsync("invoice!"));
        var before = Queue.Emails.Count;
        await CampFlow.EnsureAsync(await _world.Scenario.OrganizerA.Client.PostAsync($"/api/invoices/{invoiceId}/send", null), HttpStatusCode.OK, "send the invoice");
        var detail = JsonNode.Parse(await (await _world.Scenario.OrganizerA.Client.GetAsync($"/api/invoices/{invoiceId}")).Content.ReadAsStringAsync())!;
        var amount = detail["amount"]!.GetValue<decimal>();
        var due = detail["dueDate"]!.GetValue<DateTime>();

        var mails = await QueuedSinceAsync(before);
        var run = new Run(_world);
        run.Markers["#amount"] = new MarkerInfo("the amount of an invoice", null, NumberPattern(amount));
        run.Markers["#due"] = new MarkerInfo("the due date of an invoice", null, DatePattern(due));
        var pdfs = mails.SelectMany(m => m.Attachments).Select(a => TextOfBytes(Convert.FromBase64String(a.Base64Content), a.ContentType)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(pdfs, Is.Not.Empty, "the e-mail of an invoice carries the PDF");
            Assert.That(pdfs.Any(p => NumberPattern(amount).IsMatch(p)), Is.True, "the amount is printed in the PDF");
            Assert.That(pdfs.Any(p => DatePattern(due).IsMatch(p)), Is.True, "the due date is printed in the PDF");
            Assert.That(Leaks(run, mails, [], [], [], _world.SessionOf(Actor.ParentA).Email, RecipientsThatMayHaveIt()), Has.Count.EqualTo(2), "the sweep finds both in the e-mail to the parent");
        });
    }

    [TestCase("7 301 111", "Částka 7 301 111 Kč")]
    [TestCase("7301111", "{\"capacity\":7301111}")]
    [TestCase("7 301 111", "7&nbsp;301&nbsp;111")]
    [TestCase("7301111", "7\u00A0301\u00A0111")]
    [TestCase("7301111", "7\u202F301\u202F111")]
    [TestCase("7301111", "7&#xa0;301&#xa0;111", TestName = "TheNumberPattern_FindsAWholeNumber_hex_entity_lower_case")]
    [TestCase("7301111", "7&#x00A0;301&#x00A0;111", TestName = "TheNumberPattern_FindsAWholeNumber_hex_entity_upper_case_with_zeros")]
    [TestCase("7301111", "7&#160;301&#160;111", TestName = "TheNumberPattern_FindsAWholeNumber_decimal_entity")]
    [TestCase("7301111", "7&#0160;301&#00160;111", TestName = "TheNumberPattern_FindsAWholeNumber_decimal_entity_with_zeros")]
    [TestCase("7301111", "7&#8239;301&#8239;111", TestName = "TheNumberPattern_FindsAWholeNumber_decimal_entity_of_a_narrow_space")]
    [TestCase("7301111", "7&#x202f;301&#x202F;111", TestName = "TheNumberPattern_FindsAWholeNumber_hex_entity_of_a_narrow_space")]
    [TestCase("7301111", "7&NBSP;301&Nbsp;111", TestName = "TheNumberPattern_FindsAWholeNumber_named_entity_in_any_case")]
    [TestCase("7301111", "7.301.111", TestName = "TheNumberPattern_FindsAWholeNumber_point_as_the_thousands_separator")]
    [TestCase("7301111", "Částka 7.301.111 Kč", TestName = "TheNumberPattern_FindsAWholeNumber_point_as_the_thousands_separator_with_the_currency")]
    public void TheNumberPattern_FindsAWholeNumberInTheFormsAReaderMeets(string number, string text) =>
        Assert.That(NumberPattern(decimal.Parse(number.Replace(" ", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture)).IsMatch(text), Is.True, text);

    [TestCase("9 871,57 Kč")]
    [TestCase("9871,57")]
    [TestCase("9871.57")]
    [TestCase("9&nbsp;871,57&nbsp;Kč")]
    [TestCase("9\u00A0871,57\u00A0Kč")]
    [TestCase("{\"price\":9871.57}")]
    [TestCase("9&#xa0;871,57&#xa0;Kč")]
    [TestCase("9&#x00A0;871,57")]
    [TestCase("9&#8239;871,57&#8239;Kč")]
    [TestCase("9.871,57 Kč", TestName = "TheNumberPattern_FindsADecimalNumber_point_as_the_thousands_separator_and_a_comma_before_the_decimals")]
    public void TheNumberPattern_FindsADecimalNumberWithACommaOrAPoint(string text) => Assert.That(NumberPattern(9871.57m).IsMatch(text), Is.True, text);

    [TestCase("2031-05-03")]
    [TestCase("2031-05-03T00:00:00Z")]
    [TestCase("03.05.2031")]
    [TestCase("3.5.2031")]
    [TestCase("3. 5. 2031")]
    [TestCase("3.\u00A05.\u00A02031")]
    [TestCase("3.&#xa0;5.&#x00A0;2031")]
    [TestCase("03.&#160;05.&#8239;2031")]
    [TestCase("3.&nbsp;5.&NBSP;2031")]
    [TestCase("3.&#x202f;5.&#x202F;2031")]
    [TestCase("Termín: 03.05.2031 – 10.05.2031")]
    public void TheDatePattern_FindsADateInTheFormsThePlatformWrites(string text) => Assert.That(DatePattern(new DateTime(2031, 5, 3, 0, 0, 0, DateTimeKind.Utc)).IsMatch(text), Is.True, text);

    [TestCase("4.5.2031")]
    [TestCase("03.06.2031")]
    [TestCase("2031-05-04")]
    [TestCase("73011111")]
    public void ThePatterns_DoNotFindAnotherDateOrANumberThatIsNotTheValue(string text)
    {
        Assert.Multiple(() =>
        {
            Assert.That(DatePattern(new DateTime(2031, 5, 3, 0, 0, 0, DateTimeKind.Utc)).IsMatch(text), Is.False, text);
            Assert.That(NumberPattern(7301112).IsMatch(text), Is.False, text);
        });
    }

    [TestCase("7.30.111")]
    [TestCase("73.011.11")]
    [TestCase("7.3.0.1.1.1.1")]
    public void TheNumberPattern_TakesAPointOnlyWhereAThousandsSeparatorStands(string text) => Assert.That(NumberPattern(7301111).IsMatch(text), Is.False, text);

    // ===== a number or a date inside a longer one is not the value (the sweep failed on the seconds of a timestamp, after the sixth correction round) =====

    [TestCase("{\"createdAt\":\"2026-12-05T08:21:37.0745Z\"}", TestName = "TheNumberPatternOfAPercentage_IsNotInATimestamp_the_seconds_and_the_fraction_of_the_one_that_failed_the_sweep")]
    [TestCase("2026-12-05T08:21:37.0745123+00:00", TestName = "TheNumberPatternOfAPercentage_IsNotInATimestamp_seven_digits_of_a_fraction")]
    [TestCase("08:21:37.07", TestName = "TheNumberPatternOfAPercentage_IsNotInATimestamp_the_fraction_ends_with_the_text")]
    [TestCase("21:37.07 hodin", TestName = "TheNumberPatternOfAPercentage_IsNotInATimestamp_a_time_of_a_text")]
    [TestCase("12.37.07", TestName = "TheNumberPatternOfAPercentage_IsNotInATimestamp_a_point_after_a_digit")]
    [TestCase("137.07", TestName = "TheNumberPatternOfAPercentage_IsNotInATimestamp_a_digit_before")]
    [TestCase("37.075", TestName = "TheNumberPatternOfAPercentage_IsNotInATimestamp_a_digit_after")]
    public void TheNumberPattern_DoesNotFindTheDigitsOfAValueInsideALongerNumberOrATime(string text) => Assert.That(NumberPattern(37.07m).IsMatch(text), Is.False, text);

    [TestCase("{\"value\":37.07}")]
    [TestCase("{\"value\":37.07,\"discountType\":\"Percentage\"}")]
    [TestCase("{\"value\":37.070}", TestName = "TheNumberPatternOfAPercentage_FindsTheValueInJson_with_a_trailing_zero")]
    [TestCase("[1,37.07]", TestName = "TheNumberPatternOfAPercentage_FindsTheValueInJson_after_a_comma_of_an_array")]
    [TestCase("Sleva 37,07 %", TestName = "TheNumberPatternOfAPercentage_FindsTheValueInJson_as_a_czech_text")]
    [TestCase("37.07")]
    public void TheNumberPattern_FindsAValueThatStandsOnItsOwn(string text) => Assert.That(NumberPattern(37.07m).IsMatch(text), Is.True, text);

    [TestCase("{\"value\":37.10}", TestName = "TheNumberPattern_FindsAValueWithATrailingZero_of_the_json_of_a_decimal")]
    [TestCase("Sleva 37,10 %", TestName = "TheNumberPattern_FindsAValueWithATrailingZero_czech_with_the_zero")]
    [TestCase("Sleva 37,1 %", TestName = "TheNumberPattern_FindsAValueWithATrailingZero_czech_without_the_zero")]
    public void TheNumberPattern_FindsAValueWhoseLastDecimalIsAZero(string text) => Assert.That(NumberPattern(37.10m).IsMatch(text), Is.True, text);

    [TestCase("[1,7301111]", TestName = "TheNumberPattern_FindsAWholeNumber_after_a_comma_of_an_array")]
    [TestCase("7 301 111,00 Kč", TestName = "TheNumberPattern_FindsAWholeNumber_with_decimals_of_zeros")]
    public void TheNumberPattern_FindsAWholeNumberThatIsFollowedByDecimalsOrFollowsAnotherNumber(string text) => Assert.That(NumberPattern(7301111).IsMatch(text), Is.True, text);

    [TestCase("17301111")]
    [TestCase("73011110")]
    [TestCase("1.7301111")]
    [TestCase("12:7301111")]
    public void TheNumberPattern_DoesNotFindAWholeNumberInsideALongerOne(string text) => Assert.That(NumberPattern(7301111).IsMatch(text), Is.False, text);

    [TestCase("13.2.2031", TestName = "TheDatePattern_IsNotInAnotherDate_the_day_with_a_digit_before")]
    [TestCase("13. 2. 2031", TestName = "TheDatePattern_IsNotInAnotherDate_the_day_with_a_digit_before_and_gaps")]
    [TestCase("3.2.20311", TestName = "TheDatePattern_IsNotInAnotherDate_a_digit_after_the_year")]
    [TestCase("12031-02-03", TestName = "TheDatePattern_IsNotInAnotherDate_a_digit_before_the_year_of_an_iso_date")]
    [TestCase("2031-02-031", TestName = "TheDatePattern_IsNotInAnotherDate_a_digit_after_the_day_of_an_iso_date")]
    [TestCase("103.02.2031", TestName = "TheDatePattern_IsNotInAnotherDate_a_digit_before_two_digits_of_the_day")]
    public void TheDatePattern_DoesNotFindADateInsideALongerNumber(string text) => Assert.That(DatePattern(new DateTime(2031, 2, 3, 0, 0, 0, DateTimeKind.Utc)).IsMatch(text), Is.False, text);

    [TestCase("2031-02-03T00:00:00Z")]
    [TestCase("3.2.2031,4.2.2031", TestName = "TheDatePattern_FindsADateThatStandsOnItsOwn_in_a_list_without_spaces")]
    [TestCase("2.2.2031,3.2.2031", TestName = "TheDatePattern_FindsADateThatStandsOnItsOwn_after_a_comma")]
    [TestCase("od 03.02.2031 do 10.02.2031")]
    public void TheDatePattern_FindsADateThatStandsOnItsOwn(string text) => Assert.That(DatePattern(new DateTime(2031, 2, 3, 0, 0, 0, DateTimeKind.Utc)).IsMatch(text), Is.True, text);

    // ===== the register passes over no argument (the sixth correction round, D-122) =====

    private sealed class Nested0 { public Nested1 Next { get; set; } = new(); }

    private sealed class Nested1 { public Nested2 Next { get; set; } = new(); }

    private sealed class Nested2 { public Nested3 Next { get; set; } = new(); }

    private sealed class Nested3 { public Nested4 Next { get; set; } = new(); }

    private sealed class Nested4 { public Nested5 Next { get; set; } = new(); }

    private sealed class Nested5 { public string Text { get; set; } = string.Empty; }

    private sealed class WithAnUnsigned { public uint Count { get; set; } }

    private sealed class WithAChoiceOfEachKind
    {
        public string Name { get; set; } = string.Empty;
        public int? Count { get; set; }
        public decimal Price { get; set; }
        public DateTime Day { get; set; }
        public bool Flag { get; set; }
        public DayOfWeek Weekday { get; set; }
        public Guid RecordId { get; set; }
        public string[] Names { get; set; } = [];
    }

    [TestCase(typeof(uint))]
    [TestCase(typeof(ulong))]
    [TestCase(typeof(ushort))]
    [TestCase(typeof(sbyte))]
    [TestCase(typeof(char))]
    [TestCase(typeof(Half))]
    [TestCase(typeof(Int128))]
    [TestCase(typeof(UInt128))]
    [TestCase(typeof(nint))]
    [TestCase(typeof(object))]
    [TestCase(typeof(TimeSpan))]
    [TestCase(typeof(TimeOnly))]
    [TestCase(typeof(Uri))]
    [TestCase(typeof(uint?))]
    [TestCase(typeof(List<string>))]
    [TestCase(typeof(Dictionary<string, int>))]
    [TestCase(typeof(uint[]))]
    public void AnArgumentOfATypeTheRegisterDoesNotKnow_FailsTheRegister_WithItsName(Type type)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => McpTextChannels.LeavesOfType("some_tool.someArgument", type));

        Assert.That(failure!.Message, Does.StartWith("some_tool.someArgument"));
    }

    [Test]
    public void AnUnknownTypeInsideAnArgument_FailsTheRegister_WithTheNameOfTheProperty()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => McpTextChannels.LeavesOfType("some_tool.options", typeof(WithAnUnsigned[])));

        Assert.That(failure!.Message, Does.StartWith("some_tool.options[].Count"));
    }

    [Test]
    public void AnArgumentNestedDeeperThanTheRegisterFollows_FailsTheRegister_InsteadOfBeingPassedOver()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => McpTextChannels.LeavesOfType("some_tool.deep", typeof(Nested0)));

        Assert.That(failure!.Message, Does.StartWith("some_tool.deep.Next.Next.Next.Next.Next"));
    }

    private sealed class WithAnIndexer
    {
        public string Name { get; set; } = string.Empty;

        public string this[int index] => Name + index;
    }

    private sealed class WithPublicFields
    {
        public string Text = string.Empty;

        [JsonInclude]
        public int Number = 1;

        public uint Unsigned = 1;
    }

    private abstract class AnAbstractShape { public string Name { get; set; } = string.Empty; }

    [JsonPolymorphic]
    [JsonDerivedType(typeof(ADerivedType), "derived")]
    private class APolymorphicBase { public string Name { get; set; } = string.Empty; }

    [JsonDerivedType(typeof(ADerivedFromTheOneWithoutThePolymorphicAttribute))]
    private class AOnlyDerivedTypeBase { public string Name { get; set; } = string.Empty; }

    private sealed class ADerivedType : APolymorphicBase { public string Extra { get; set; } = string.Empty; }

    private sealed class ADerivedFromTheOneWithoutThePolymorphicAttribute : AOnlyDerivedTypeBase { public string Extra { get; set; } = string.Empty; }

    private sealed class WithAPolymorphicProperty { public APolymorphicBase Shape { get; set; } = new(); }

    [Test]
    public void AnIndexerOfAnArgument_IsNoArgument_AndGivesNoFalseLeafNamedItem()
    {
        var leaves = McpTextChannels.LeavesOfType("some_tool.options", typeof(WithAnIndexer));

        Assert.That(leaves, Is.EqualTo(new[] { ("some_tool.options.Name", true) }));
    }

    [Test]
    public void APublicFieldOfATypeOfTheApplication_IsWalkedLikeAProperty_AndANewKindOfFieldFailsTheRegisterWithItsName()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => McpTextChannels.LeavesOfType("some_tool.options", typeof(WithPublicFields)));

        Assert.That(failure!.Message, Does.StartWith("some_tool.options.Unsigned"), "a field of an unknown kind is not passed over, it fails like a property of that kind");
        Assert.That(McpTextChannels.LeavesOfType("some_tool.options", typeof(WithPublicFieldsOfKnownKinds)), Is.EqualTo(new[] { ("some_tool.options.Text", true), ("some_tool.options.Number", false) }),
            "a public field, with or without [JsonInclude], is a leaf of its kind");
    }

    private sealed class WithPublicFieldsOfKnownKinds
    {
        public string Text = string.Empty;

        [JsonInclude]
        public int Number = 1;
    }

    [TestCase(typeof(AnAbstractShape), TestName = "APolymorphicTypeAsAnArgument_FailsTheRegister_WithItsName_an_abstract_class")]
    [TestCase(typeof(APolymorphicBase), TestName = "APolymorphicTypeAsAnArgument_FailsTheRegister_WithItsName_JsonPolymorphic_and_JsonDerivedType")]
    [TestCase(typeof(AOnlyDerivedTypeBase), TestName = "APolymorphicTypeAsAnArgument_FailsTheRegister_WithItsName_JsonDerivedType_alone")]
    [TestCase(typeof(APolymorphicBase[]), TestName = "APolymorphicTypeAsAnArgument_FailsTheRegister_WithItsName_in_an_array")]
    [TestCase(typeof(WithAPolymorphicProperty), TestName = "APolymorphicTypeAsAnArgument_FailsTheRegister_WithItsName_as_a_property")]
    public void APolymorphicTypeAsAnArgument_FailsTheRegister_WithItsName(Type type)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => McpTextChannels.LeavesOfType("some_tool.shape", type));

        Assert.That(failure!.Message, Does.StartWith("some_tool.shape").And.Contain("polymorphic"));
    }

    [Test]
    public void ABoolAnEnumAndAGuid_AreAFixedChoice_AndEveryOtherArgumentOfAKnownKindIsALeaf()
    {
        var leaves = McpTextChannels.LeavesOfType("some_tool.options", typeof(WithAChoiceOfEachKind));

        Assert.That(leaves, Is.EqualTo(new[]
        {
            ("some_tool.options.Name", true), ("some_tool.options.Count", false), ("some_tool.options.Price", false), ("some_tool.options.Day", false), ("some_tool.options.Names[]", true),
        }));
        Assert.That(new[] { typeof(bool), typeof(bool?), typeof(DayOfWeek), typeof(DayOfWeek?), typeof(Guid), typeof(Guid?) }.SelectMany(t => McpTextChannels.LeavesOfType("some_tool.fixed", t)), Is.Empty);
    }

    // ===== a value glued to a digit in the text of a PDF (the seventh correction round) =====

    [Test]
    public void ThePdfOfAnInvoiceWhoseItemEndsWithADigit_StillHoldsTheAmountAndTheDueDateForTheSweep()
    {
        // The item of an invoice and its amount are two cells of a table, and PdfPig joins the cells without a gap ("Letní tábor Sluneční 2" and "4 131,57 Kč" read as "...Sluneční 24 131,57 Kč"), where
        // the bounds of the number pattern turn the amount down. The real invoice prints the amount in the line "Celkem:" too, so it is found either way and this test is not red without the words; it
        // keeps the real layout in the sweep. The test below, with two texts of its own, is the one that is red without them.
        var amount = 4131.57m;
        var bytes = new Tabormat.Infrastructure.Services.QuestPdfGeneratorService(new Tabormat.Infrastructure.Services.SpdQrCodeService()).GenerateInvoicePdf(new InvoicePdfData
        {
            InvoiceNumber = "2031-0042",
            IssuedAt = new DateTime(2031, 1, 20, 0, 0, 0, DateTimeKind.Utc),
            DueDate = new DateTime(2031, 2, 3, 0, 0, 0, DateTimeKind.Utc),
            VariableSymbol = "20310042",
            SupplierName = "Pořadatel",
            RecipientName = "Rodič",
            ItemDescription = "Letní tábor Sluneční 2",
            Amount = amount,
        });

        var text = TextOfBytes(bytes, "application/pdf");

        Assert.Multiple(() =>
        {
            Assert.That(NumberPattern(amount).IsMatch(text), Is.True, "the amount after the digit of the name of the event is found");
            Assert.That(DatePattern(new DateTime(2031, 2, 3, 0, 0, 0, DateTimeKind.Utc)).IsMatch(text), Is.True, "the due date is found");
        });
    }

    [TestCase("Variabilní symbol 0008", "03.02.2031", true, TestName = "ThePdfWhoseTwoTextsStandSideBySide_IsReadByTheSweepWithTheValueAfterTheDigitOfTheOther_a_date_after_a_symbol")]
    [TestCase("Letní tábor Sluneční 2", "4 131,57 Kč", false, TestName = "ThePdfWhoseTwoTextsStandSideBySide_IsReadByTheSweepWithTheValueAfterTheDigitOfTheOther_an_amount_after_the_name_of_an_event")]
    public void ThePdfWhoseTwoTextsStandSideBySide_IsReadByTheSweepWithTheValueAfterTheDigitOfTheOther(string left, string right, bool isADate)
    {
        // Two columns of a PDF read as "...000803.02.2031" and "...Sluneční 24 131,57 Kč" in Page.Text, where the bounds of the patterns turn the value down; the words, joined by a space, hold it.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var bytes = Document.Create(container => container.Page(page =>
        {
            page.Size(QuestPDF.Helpers.PageSizes.A4);
            page.Content().Row(row =>
            {
                row.RelativeItem().Text(left);
                row.RelativeItem().Text(right);
            });
        })).GeneratePdf();

        var text = TextOfBytes(bytes, "application/pdf");

        var pattern = isADate ? DatePattern(new DateTime(2031, 2, 3, 0, 0, 0, DateTimeKind.Utc)) : NumberPattern(4131.57m);
        Assert.That(pattern.IsMatch(text), Is.True, text);
    }

    [Test]
    public void TheSweep_SeesTheMailOfTheOrganizerAsAllowed_AndNothingElse()
    {
        var allowed = RecipientsThatMayHaveIt();

        Assert.That(allowed, Has.Member(_world.SessionOf(Actor.OrganizerA).Email));
        Assert.That(allowed, Has.No.Member(_world.SessionOf(Actor.ParentA).Email), "a parent never is a recipient the sweep lets pass");
    }
}
