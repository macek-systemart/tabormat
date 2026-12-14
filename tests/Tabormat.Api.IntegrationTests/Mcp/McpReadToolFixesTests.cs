using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What the read tools do with their filters and their text, through the MCP endpoint (D-114): the day of a submission is the day in Prague, a status that is no status
/// is refused, <c>find_application</c> applies the event and the limit before it cuts and has no next page, and the triage of the mailbox reads the whole start of a mail.
/// One organizer with its own events, so the counts are exactly what each test seeded.
/// </summary>
[TestFixture]
public class McpReadToolFixesTests
{
    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;
    private string _access = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "5000", ["Mcp:LinkPermitLimit"] = "500" });
        _organizer = await _host.Factory.RegisterOrganizerAsync();
        _access = (await new OAuthClientHelper(_host).ObtainTokensAsync(_organizer)).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private async Task<RawMcp.Reply> CallAsync(string tool, object arguments) =>
        await RawMcp.PostAsync(_host.NoRedirect, _access, RawMcp.CallTool(tool, arguments));

    private static JsonArray Items(RawMcp.Reply reply)
    {
        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        return McpReadWorld.StructuredOf(reply)!["items"]!.AsArray();
    }

    private async Task<Guid> NewApplicationAsync(Guid campId, ApplicationStatus status = ApplicationStatus.Approved, DateTime? submittedAt = null, int? ageYears = null,
        string? childLastName = null)
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var id = await _host.Factory.SeedApprovedApplicationAsync(campId, parent, status);
        await _host.Factory.WithDbAsync(async db =>
        {
            if (submittedAt is { } at)
            {
                await db.Applications.Where(a => a.Id == id).ExecuteUpdateAsync(set => set.SetProperty(a => a.SubmittedAt, at));
            }

            if (ageYears is { } age)
            {
                var born = DateTime.UtcNow.Date.AddYears(-age).AddDays(-30);
                await db.ChildInfos.Where(c => c.ApplicationId == id).ExecuteUpdateAsync(set => set.SetProperty(c => c.DateOfBirth, born));
            }

            if (childLastName is not null)
            {
                await db.ChildInfos.Where(c => c.ApplicationId == id).ExecuteUpdateAsync(set => set.SetProperty(c => c.LastName, childLastName));
            }

            return 0;
        });
        return id;
    }

    private static DateTime Utc(string text) => DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);

    private static string[] ApplicationIds(JsonArray items) => [.. items.Select(i => i!["applicationId"]!.GetValue<string>())];

    // --- list_camp_participants: the filters ---------------------------------------------------------------------------------------

    [Test]
    public async Task Participants_SubmittedFromAndTo_AreDaysInPrague_TheWholeDay()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var afterMidnight = await NewApplicationAsync(campId, submittedAt: Utc("2026-07-04T22:30:00Z")); // 00:30 on 5 July in Prague
        var lateEvening = await NewApplicationAsync(campId, submittedAt: Utc("2026-07-05T21:30:00Z")); // 23:30 on 5 July in Prague
        var nextDay = await NewApplicationAsync(campId, submittedAt: Utc("2026-07-05T22:30:00Z")); // 00:30 on 6 July
        var dayBefore = await NewApplicationAsync(campId, submittedAt: Utc("2026-07-04T21:30:00Z")); // 23:30 on 4 July

        var theFifth = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, submittedFrom = "2026-07-05", submittedTo = "2026-07-05" })));
        var fromTheFifth = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, submittedFrom = "2026-07-05" })));
        var untilTheFifth = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, submittedTo = "2026-07-05" })));

        Assert.That(theFifth, Is.EquivalentTo(new[] { afterMidnight.ToString(), lateEvening.ToString() }), "the 5th in Prague, from its first minute to its last");
        Assert.That(fromTheFifth, Is.EquivalentTo(new[] { afterMidnight.ToString(), lateEvening.ToString(), nextDay.ToString() }));
        Assert.That(untilTheFifth, Is.EquivalentTo(new[] { afterMidnight.ToString(), lateEvening.ToString(), dayBefore.ToString() }));
    }

    [Test]
    public async Task Participants_StatusFilter_IsByTheNameOfTheStatus_AndABrokenOneIsRefusedWithTheServiceText()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var approved = await NewApplicationAsync(campId, ApplicationStatus.Approved);
        await NewApplicationAsync(campId, ApplicationStatus.New);
        await NewApplicationAsync(campId, ApplicationStatus.Rejected);

        var ofApproved = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, status = "approved" })));
        var broken = await CallAsync("list_camp_participants", new { campId, status = "banana" });

        Assert.That(ofApproved, Is.EqualTo(new[] { approved.ToString() }));
        Assert.That(McpReadWorld.IsError(broken), Is.True);
        Assert.That(McpReadWorld.TextOf(broken), Is.EqualTo("Neplatná hodnota filtru stavu."));
    }

    [Test]
    public async Task Participants_AgeAndPaidFilters_NarrowTheList()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var older = await NewApplicationAsync(campId, ageYears: 10);
        var younger = await NewApplicationAsync(campId, ageYears: 5);

        var atLeastEight = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, minAge = 8 })));
        var atMostSix = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, maxAge = 6 })));
        var unpaid = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, isPaid = false })));
        var paid = ApplicationIds(Items(await CallAsync("list_camp_participants", new { campId, isPaid = true })));

        Assert.That(atLeastEight, Is.EqualTo(new[] { older.ToString() }));
        Assert.That(atMostSix, Is.EqualTo(new[] { younger.ToString() }));
        Assert.That(unpaid, Is.EquivalentTo(new[] { older.ToString(), younger.ToString() }));
        Assert.That(paid, Is.Empty, "nothing is paid");
    }

    // --- a draft is the parent's own --------------------------------------------------------------------------------------------------

    [Test]
    public async Task ADraftOfAParent_IsInvisibleToTheOrganizerInEveryTool_AndStillReadByTheParent()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var parent = await _host.Factory.RegisterParentAsync();
        var parentAccess = (await new OAuthClientHelper(_host).ObtainTokensAsync(parent)).Access;
        var surname = $"Koncept{Guid.NewGuid():N}"[..14];
        var draftId = await _host.Factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var draft = new Tabormat.Domain.Entities.Application
            {
                Id = Guid.NewGuid(), CampId = campId, ParentId = parent.UserId, Status = ApplicationStatus.New, SubmittedAt = null, CreatedAt = now, UpdatedAt = now,
            };
            db.Applications.Add(draft);
            db.ChildInfos.Add(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = draft.Id, FirstName = "Rozepsaná", LastName = surname, DateOfBirth = now.Date.AddYears(-9), CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync();
            return draft.Id;
        });
        var submitted = await NewApplicationAsync(campId);

        var found = await CallAsync("find_application", new { query = surname });
        var participants = await CallAsync("list_camp_participants", new { campId });
        var applications = await CallAsync("list_organizer_applications", new { campId });
        var asked = await CallAsync("get_application", new { applicationId = draftId });
        var child = await CallAsync("get_application_child", new { applicationId = draftId });
        var ofParent = await RawMcp.PostAsync(_host.NoRedirect, parentAccess, RawMcp.CallTool("get_application", new { applicationId = draftId }));
        var listOfParent = await RawMcp.PostAsync(_host.NoRedirect, parentAccess, RawMcp.CallTool("list_my_applications", new { campId }));

        Assert.That(Items(found), Is.Empty, "a draft is not found by the name of its child");
        Assert.That(ApplicationIds(Items(participants)), Is.EqualTo(new[] { submitted.ToString() }), "the participants are the submitted applications");
        Assert.That(Items(applications).Select(i => i!["applicationId"]!.GetValue<string>()), Is.EqualTo(new[] { submitted.ToString() }));
        foreach (var reply in new[] { asked, child })
        {
            Assert.That(McpReadWorld.IsError(reply), Is.True);
            Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText), "a draft reads like an application that does not exist");
        }

        Assert.That(McpReadWorld.IsError(ofParent), Is.False, McpReadWorld.Searchable(ofParent));
        Assert.That(McpReadWorld.Searchable(ofParent), Does.Contain(draftId.ToString()), "the parent reads his own draft");
        Assert.That(Items(listOfParent).Select(i => i!["applicationId"]!.GetValue<string>()), Does.Contain(draftId.ToString()));
    }

    // --- paging: a list read page by page is the list read in one piece --------------------------------------------------------------

    /// <summary>The ids of a list tool read to its end by following <c>nextCursor</c>, <paramref name="limit"/> items at a time.</summary>
    private async Task<string[]> WalkAsync(string access, string tool, Dictionary<string, object?> arguments, string idProperty, int limit)
    {
        var ids = new List<string>();
        string? cursor = null;
        for (var calls = 0; calls < 200; calls++)
        {
            var call = new Dictionary<string, object?>(arguments) { ["limit"] = limit };
            if (cursor is not null)
            {
                call["cursor"] = cursor;
            }

            var reply = await RawMcp.PostAsync(_host.NoRedirect, access, RawMcp.CallTool(tool, call));
            ids.AddRange(Items(reply).Select(i => i![idProperty]!.GetValue<string>()));
            cursor = McpReadWorld.StructuredOf(reply)!["nextCursor"]?.GetValue<string>();
            if (cursor is null)
            {
                return [.. ids];
            }
        }

        Assert.Fail($"{tool} never reached the last page");
        return [];
    }

    [Test]
    public async Task Participants_ReadOneByOne_AreTheSameListAsInOnePiece_EvenWhenTheyShareTheSameMoment()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var moment = DateTime.UtcNow.AddDays(-2);
        var seeded = new List<string>();
        for (var i = 0; i < 12; i++)
        {
            seeded.Add((await NewApplicationAsync(campId, submittedAt: moment)).ToString());
        }

        await _host.Factory.WithDbAsync(db => db.Applications.Where(a => a.CampId == campId).ExecuteUpdateAsync(set => set.SetProperty(a => a.CreatedAt, moment)));
        var arguments = new Dictionary<string, object?> { ["campId"] = campId };

        var inOnePiece = await WalkAsync(_access, "list_camp_participants", arguments, "applicationId", 50);
        var oneByOne = await WalkAsync(_access, "list_camp_participants", arguments, "applicationId", 1);
        var byFive = await WalkAsync(_access, "list_camp_participants", arguments, "applicationId", 5);

        Assert.That(inOnePiece, Is.EquivalentTo(seeded));
        Assert.That(oneByOne, Is.EqualTo(inOnePiece), "no row twice, none missing, the same order: the id breaks the tie of the time");
        Assert.That(byFive, Is.EqualTo(inOnePiece));
    }

    [Test]
    public async Task Participants_ReadOneByOneWithAnAgeFilter_AreTheSameListAsInOnePiece()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var moment = DateTime.UtcNow.AddDays(-2);
        for (var i = 0; i < 8; i++)
        {
            await NewApplicationAsync(campId, submittedAt: moment, ageYears: 9);
        }

        await _host.Factory.WithDbAsync(db => db.Applications.Where(a => a.CampId == campId).ExecuteUpdateAsync(set => set.SetProperty(a => a.CreatedAt, moment)));
        var arguments = new Dictionary<string, object?> { ["campId"] = campId, ["minAge"] = 8 };

        var inOnePiece = await WalkAsync(_access, "list_camp_participants", arguments, "applicationId", 50);
        var oneByOne = await WalkAsync(_access, "list_camp_participants", arguments, "applicationId", 1);

        Assert.That(inOnePiece, Has.Length.EqualTo(8));
        Assert.That(oneByOne, Is.EqualTo(inOnePiece), "the filter that reads the whole list and pages it in memory keeps the order too");
    }

    [Test]
    public async Task Camps_ReadOneByOne_AreTheSameListAsInOnePiece_EvenWhenTheyShareTheSameMoment()
    {
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        var access = (await new OAuthClientHelper(_host).ObtainTokensAsync(organizer)).Access;
        var moment = DateTime.UtcNow.AddDays(-2);
        var seeded = new List<string>();
        for (var i = 0; i < 12; i++)
        {
            seeded.Add((await _host.Factory.SeedCampAsync(organizer)).ToString());
        }

        var organizerId = organizer.OrganizerId!.Value;
        await _host.Factory.WithDbAsync(db => db.Camps.Where(c => c.OrganizerId == organizerId).ExecuteUpdateAsync(set => set.SetProperty(c => c.CreatedAt, moment)));
        var arguments = new Dictionary<string, object?>();

        var inOnePiece = await WalkAsync(access, "list_organizer_camps", arguments, "id", 50);
        var oneByOne = await WalkAsync(access, "list_organizer_camps", arguments, "id", 1);

        Assert.That(inOnePiece, Is.EquivalentTo(seeded));
        Assert.That(oneByOne, Is.EqualTo(inOnePiece));
    }

    [Test]
    public async Task Invoices_ReadOneByOne_AreTheSameListAsInOnePiece_EvenWhenTheyShareTheSameMoment()
    {
        await _host.Factory.CompleteBillingAsync(_organizer);
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var seeded = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            var applicationId = await NewApplicationAsync(campId);
            seeded.Add((await _organizer.GenerateInvoiceAsync(applicationId)).InvoiceId.ToString());
        }

        var moment = DateTime.UtcNow.AddDays(-1);
        await _host.Factory.WithDbAsync(db => db.Invoices.Where(i => i.Application.CampId == campId).ExecuteUpdateAsync(set => set.SetProperty(i => i.CreatedAt, moment)));
        var arguments = new Dictionary<string, object?> { ["campId"] = campId };

        var inOnePiece = await WalkAsync(_access, "list_camp_invoices", arguments, "id", 50);
        var oneByOne = await WalkAsync(_access, "list_camp_invoices", arguments, "id", 1);

        Assert.That(inOnePiece, Is.EquivalentTo(seeded));
        Assert.That(oneByOne, Is.EqualTo(inOnePiece));
    }

    [Test]
    public async Task Paging_ALimitAboveTheMaximum_IsRefused_AndACursorKeepsItsOwnPageSize()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        await NewApplicationAsync(campId);
        await NewApplicationAsync(campId);

        var tooMany = await CallAsync("list_camp_participants", new { campId, limit = 51 });
        var none = await CallAsync("list_camp_participants", new { campId, limit = 0 });
        var exactlyTheMaximum = await CallAsync("list_camp_participants", new { campId, limit = 50 });
        var first = await CallAsync("list_camp_participants", new { campId, limit = 1 });
        var cursor = McpReadWorld.StructuredOf(first)!["nextCursor"]!.GetValue<string>();
        var otherSize = await CallAsync("list_camp_participants", new { campId, cursor, limit = 2 });
        var sameSize = await CallAsync("list_camp_participants", new { campId, cursor, limit = 1 });

        Assert.That(McpReadWorld.IsError(tooMany), Is.True);
        Assert.That(McpReadWorld.TextOf(tooMany), Is.EqualTo(McpPaging.BadLimitText));
        Assert.That(McpReadWorld.TextOf(none), Is.EqualTo(McpPaging.BadLimitText));
        Assert.That(Items(exactlyTheMaximum), Has.Count.EqualTo(2));
        Assert.That(McpReadWorld.IsError(otherSize), Is.True, "a client that changes the page size in the middle of a list would skip or repeat rows");
        Assert.That(McpReadWorld.TextOf(otherSize), Is.EqualTo(McpPaging.BadCursorText));
        Assert.That(Items(sameSize), Has.Count.EqualTo(1));
    }

    // --- list_camp_invoices: the status --------------------------------------------------------------------------------------------

    [Test]
    public async Task Invoices_AStatusThatIsNoStatus_IsRefusedWithTheAllowedValues_NotAnswerWithEveryInvoice()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);

        var broken = await CallAsync("list_camp_invoices", new { campId, status = "banana" });
        var valid = await CallAsync("list_camp_invoices", new { campId, status = "partiallypaid" });

        Assert.That(McpReadWorld.IsError(broken), Is.True);
        Assert.That(McpReadWorld.TextOf(broken), Does.Contain("PartiallyPaid").And.Contain("Overdue").And.Contain("Cancelled"));
        Assert.That(Items(valid), Is.Empty);
    }

    // --- find_application ---------------------------------------------------------------------------------------------------------

    [Test]
    public async Task FindApplication_AppliesTheEventAndTheLimitBeforeItCuts_AndOffersNoNextPage()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var otherCampId = await _host.Factory.SeedCampAsync(_organizer);
        var last = $"Hledan{Guid.NewGuid():N}"[..14];
        var a = await NewApplicationAsync(campId, childLastName: last, submittedAt: DateTime.UtcNow.AddDays(-20));
        var b = await NewApplicationAsync(campId, childLastName: last, submittedAt: DateTime.UtcNow.AddDays(-19));
        for (var i = 0; i < 22; i++)
        {
            await NewApplicationAsync(otherCampId, childLastName: last, submittedAt: DateTime.UtcNow.AddDays(-1).AddMinutes(-i));
        }

        var ofTheEvent = await CallAsync("find_application", new { query = last, campId });
        var limited = await CallAsync("find_application", new { query = last, campId, limit = 1 });
        var everywhere = await CallAsync("find_application", new { query = last, limit = 20 });

        Assert.That(ApplicationIds(Items(ofTheEvent)), Is.EqualTo(new[] { b.ToString(), a.ToString() }), "both of the event, though 22 newer ones of another event match");
        Assert.That(ApplicationIds(Items(limited)), Is.EqualTo(new[] { b.ToString() }), "the newest of the event, as many as asked");
        Assert.That(Items(everywhere), Has.Count.EqualTo(20));
        foreach (var reply in new[] { ofTheEvent, limited, everywhere })
        {
            Assert.That(McpReadWorld.StructuredOf(reply)!["nextCursor"], Is.Null, "a tool that takes no cursor offers no next page");
        }
    }

    [Test]
    public async Task FindApplication_TakesNoCursor_SoItOffersNoNextPage()
    {
        var tools = (await RawMcp.PostAsync(_host.NoRedirect, _access, RawMcp.Rpc("tools/list"))).Json()!["result"]!["tools"]!.AsArray();
        var properties = tools.Single(t => t!["name"]!.GetValue<string>() == "find_application")!["inputSchema"]!["properties"]!.AsObject();

        Assert.That(properties.Select(p => p.Key), Does.Not.Contain("cursor"));
        Assert.That(properties.Select(p => p.Key), Is.SupersetOf(new[] { "query", "campId", "limit" }));
    }

    [Test]
    public async Task FindApplication_FindsBySecondGuardian_AndNotInAnotherOrganizersEvent()
    {
        var campId = await _host.Factory.SeedCampAsync(_organizer);
        var id = await NewApplicationAsync(campId);
        var surname = $"Druhy{Guid.NewGuid():N}"[..12];
        await _host.Factory.WithDbAsync(async db =>
        {
            db.SecondaryGuardians.Add(new SecondaryGuardian
            {
                Id = Guid.NewGuid(), ApplicationId = id, FirstName = "Ludvík", LastName = surname, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
            return 0;
        });
        var stranger = await _host.Factory.RegisterOrganizerAsync();
        var strangerAccess = (await new OAuthClientHelper(_host).ObtainTokensAsync(stranger)).Access;

        var found = await CallAsync("find_application", new { query = surname });
        var foreign = await RawMcp.PostAsync(_host.NoRedirect, strangerAccess, RawMcp.CallTool("find_application", new { query = surname, campId }));

        Assert.That(ApplicationIds(Items(found)), Is.EqualTo(new[] { id.ToString() }), "the second guardian is a guardian the description speaks of");
        Assert.That(Items(foreign), Is.Empty, "the event of another organizer finds nothing");
    }

    // --- triage_inbox ---------------------------------------------------------------------------------------------------------------

    private async Task<Guid> NewMailAsync(ApiSession organizer, string from, string subject, string body, DateTime receivedAt, bool automatic = false)
    {
        var organizerId = organizer.OrganizerId!.Value;
        return await _host.Factory.WithDbAsync(async db =>
        {
            var message = new InboundMessage
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, Source = InboundMessageSource.Imap, Size = 100, RawPath = $"mail/raw/it/{Guid.NewGuid():N}.eml",
                ReceivedAt = receivedAt, Status = InboundMessageStatus.Processed, ProcessedAt = receivedAt,
            };
            var email = new InboundEmail
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, InboundMessageId = message.Id, Source = InboundMessageSource.Imap,
                MessageIdHeader = $"{Guid.NewGuid():N}@it.example.test", FromAddress = from, FromName = "Odesílatel", To = "tabor@poradatel.example.test",
                Subject = subject, TextBody = body, Preview = InboundPreview.Of(body), ReceivedAt = receivedAt, RawPath = message.RawPath, Size = 100,
                RawSha256 = new string('c', 64), IsAutomatic = automatic,
            };
            db.InboundMessages.Add(message);
            db.InboundEmails.Add(email);
            await db.SaveChangesAsync();
            return email.Id;
        });
    }

    [Test]
    public async Task Triage_ReadsTheStartOfTheTextBeyondThePreview_AndLooksUpTheSendersOnce()
    {
        // A fresh organizer, so the unread mail of the whole fixture is exactly this.
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        var access = (await new OAuthClientHelper(_host).ObtainTokensAsync(organizer)).Access;
        var campId = await _host.Factory.SeedCampAsync(organizer);
        var parent = await _host.Factory.RegisterParentAsync();
        var applicationId = await _host.Factory.SeedApprovedApplicationAsync(campId, parent);
        var now = DateTime.UtcNow;

        Task<Guid> Mail(string from, string subject, string body, int minutesAgo, bool automatic = false) =>
            NewMailAsync(organizer, from, subject, body, now.AddMinutes(-minutesAgo), automatic);

        var longGreeting = string.Concat(Enumerable.Repeat("Dobrý den, píšu vám kvůli táboru a dalším věcem. ", 6)); // well over 140 characters
        var health = await Mail(parent.Email, "Dotaz", longGreeting + "Moje dítě má alergii na ořechy.", minutesAgo: 1);
        var stranger = await Mail("neznamy@example.test", "Platba", "Poslal jsem platbu.", minutesAgo: 2);
        var plain = await Mail(parent.Email, "Info", "Dobrý den.", minutesAgo: 3);
        var automatic = await Mail(parent.Email, "Potvrzení", "Automatická zpráva.", minutesAgo: 4, automatic: true);

        var reply = await RawMcp.PostAsync(_host.NoRedirect, access, RawMcp.CallTool("triage_inbox", new { }));

        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        var items = McpReadWorld.StructuredOf(reply)!["items"]!.AsArray().ToDictionary(i => i!["id"]!.GetValue<string>(), i => i!.AsObject());
        Assert.That(items.Keys, Is.EquivalentTo(new[] { health, stranger, plain, automatic }.Select(id => id.ToString())));

        var healthItem = items[health.ToString()];
        Assert.That(healthItem["intents"]!.AsArray().Select(i => i!.GetValue<string>()), Does.Contain("health"), "the word is far behind the 140 characters of the preview");
        Assert.That(healthItem["priority"]!.GetValue<string>(), Is.EqualTo("high"));
        Assert.That(items[stranger.ToString()]["intents"]!.AsArray().Select(i => i!.GetValue<string>()), Does.Contain("payment"));

        string[] SuggestedIds(Guid mailId) => [.. items[mailId.ToString()]["suggestedApplications"]!.AsArray().Select(s => s!["applicationId"]!.GetValue<string>())];
        Assert.That(SuggestedIds(health), Is.EqualTo(new[] { applicationId.ToString() }), "the sender is the parent of the application");
        Assert.That(SuggestedIds(plain), Is.EqualTo(new[] { applicationId.ToString() }), "the second mail of the same sender gets the same answer");
        Assert.That(SuggestedIds(stranger), Is.Empty, "an address that is nobody's");
        Assert.That(SuggestedIds(automatic), Is.Empty, "an automatic message is not matched to a sender");
        Assert.That(items[automatic.ToString()]["priority"]!.GetValue<string>(), Is.EqualTo("low"));
        Assert.That(McpReadWorld.StructuredOf(reply)!["items"]!.AsArray().First()!["id"]!.GetValue<string>(), Is.EqualTo(health.ToString()), "the urgent one first");
    }
}
