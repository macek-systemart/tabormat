using System.Security.Claims;
using Moq;
using Tabormat.Api.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>What every tool builds on (D-113): who the caller is, which organizer a user is, how a service answer becomes a tool result, and the text arguments.</summary>
[TestFixture]
public class McpToolHostTests
{
    private static ClaimsPrincipal Principal(Guid? userId, string? role, Guid? grant = null)
    {
        var claims = new List<Claim>();
        if (userId is { } id)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }

        if (role is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        if (grant is { } g)
        {
            claims.Add(new Claim(McpAuth.GrantIdClaim, g.ToString()));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static string TextOf(ModelContextProtocol.Protocol.CallToolResult result) => ((ModelContextProtocol.Protocol.TextContentBlock)result.Content.Single()).Text;

    [Test]
    public void TheCaller_IsReadFromTheClaims()
    {
        var userId = Guid.NewGuid();
        var grantId = Guid.NewGuid();

        var caller = McpCaller.From(Principal(userId, "Organizer", grantId));

        Assert.That(caller, Is.EqualTo(new McpCaller(userId, UserRole.Organizer, grantId)));
        Assert.That(caller!.IsAdmin, Is.False);
        Assert.That(caller.RoleName, Is.EqualTo("Organizer"));
        Assert.That(McpCaller.From(Principal(userId, "Admin"))!.IsAdmin, Is.True);
    }

    [TestCase(false, "Organizer")]
    [TestCase(true, null)]
    [TestCase(true, "Superuser")]
    public void APrincipalWithoutAUserOrAKnownRole_HasNoCaller(bool withUser, string? role) =>
        Assert.That(McpCaller.From(Principal(withUser ? Guid.NewGuid() : null, role)), Is.Null);

    [Test]
    public async Task ACallWithoutACaller_IsToldSo_AndTheBodyDoesNotRun()
    {
        var ran = false;
        var host = new McpToolHost(Mock.Of<IOrganizerRepository>());

        var result = await host.RunAsync(Principal(null, null), _ =>
        {
            ran = true;
            return Task.FromResult(McpToolResult.Ok(1));
        });

        Assert.That(ran, Is.False);
        Assert.That(result.IsError, Is.True);
        Assert.That(TextOf(result), Is.EqualTo(McpToolResult.NoUserText));
    }

    [Test]
    public async Task TheOrganizer_IsTheOneOfTheUserOfTheGrant_NeverOneFromAnArgument()
    {
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        var repository = new Mock<IOrganizerRepository>();
        repository.Setup(r => r.GetByUserIdAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(new Organizer { Id = organizerId, UserId = userId });
        var host = new McpToolHost(repository.Object);
        Guid? seen = null;

        await host.RunAsOrganizerAsync(Principal(userId, "Organizer"), (_, id) =>
        {
            seen = id;
            return Task.FromResult(McpToolResult.Ok(1));
        }, CancellationToken.None);

        Assert.That(seen, Is.EqualTo(organizerId));
        repository.Verify(r => r.GetByUserIdAsync(userId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task AUserWithoutAnOrganizerProfile_IsToldSo()
    {
        var host = new McpToolHost(Mock.Of<IOrganizerRepository>());

        var result = await host.RunAsOrganizerAsync(Principal(Guid.NewGuid(), "Organizer"), (_, _) => Task.FromResult(McpToolResult.Ok(1)), CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        Assert.That(TextOf(result), Is.EqualTo(McpToolResult.NoOrganizerText));
    }

    [TestCase(404, "Přihláška nenalezena.")]
    [TestCase(403, "Přístup odepřen.")]
    public void ANotFoundAndAForbidden_AreToldInTheSameWords_WhateverTheServiceSaid(int statusCode, string serviceText)
    {
        var result = McpToolResult.Lookup(serviceText, statusCode);

        Assert.That(result.IsError, Is.True);
        Assert.That(TextOf(result), Is.EqualTo(McpToolResult.NotFoundText), "a model must not be able to tell an item that does not exist from one that belongs to somebody else");
    }

    [TestCase(400, "Zadejte hledaný text.")]
    [TestCase(409, "Stav to nedovoluje.")]
    public void AnythingElseThanNotFoundOrForbidden_KeepsTheServiceText(int statusCode, string serviceText) =>
        Assert.That(TextOf(McpToolResult.Lookup(serviceText, statusCode)), Is.EqualTo(serviceText));

    [Test]
    public void From_ProjectsTheResponse_OrFailsLikeALookup()
    {
        var ok = McpToolResult.From(("abc", (string?)null, 200), s => new { Length = s.Length });
        var notFound = McpToolResult.From(((string?)null, "Přihláška nenalezena.", 404), s => s.Length);

        Assert.That(ok.IsError, Is.Not.EqualTo(true));
        Assert.That(ok.StructuredContent!.Value.GetProperty("length").GetInt32(), Is.EqualTo(3));
        Assert.That(notFound.IsError, Is.True);
        Assert.That(TextOf(notFound), Is.EqualTo(McpToolResult.NotFoundText));
    }

    [TestCase("2026-07-01", 2026, 7, 1)]
    [TestCase("2026-07-01T10:30:00+02:00", 2026, 7, 1)]
    public void ADate_IsReadAsUtc(string text, int year, int month, int day)
    {
        var (value, error) = McpToolHost.ParseDate(text, "from");

        Assert.That(error, Is.Null);
        Assert.That(value!.Value.Kind, Is.EqualTo(DateTimeKind.Utc), "Npgsql refuses an unspecified kind");
        Assert.That((value.Value.Year, value.Value.Month, value.Value.Day), Is.EqualTo((year, month, day)));
    }

    // The day of a submission is the day in Prague: 1 July is [30 June 22:00 UTC, 1 July 22:00 UTC) in summer, [30 November 23:00 UTC, 1 December 23:00 UTC) in winter, and
    // a day of the change of the clock is 23 hours long.
    [TestCase("2026-07-01", false, "2026-06-30T22:00:00.0000000Z")]
    [TestCase("2026-07-01", true, "2026-07-01T21:59:59.9999999Z")]
    [TestCase("2026-12-01", false, "2026-11-30T23:00:00.0000000Z")]
    [TestCase("2026-12-01", true, "2026-12-01T22:59:59.9999999Z")]
    [TestCase("2026-03-29", false, "2026-03-28T23:00:00.0000000Z")]
    [TestCase("2026-03-29", true, "2026-03-29T21:59:59.9999999Z")]
    [TestCase("2026-10-25", true, "2026-10-25T22:59:59.9999999Z")]
    public void ASubmissionDay_IsTheDayInPrague(string text, bool endOfDay, string expectedUtc)
    {
        var (value, error) = McpToolHost.ParseSubmissionDay(text, "submittedFrom", endOfDay);

        Assert.That(error, Is.Null);
        Assert.That(value!.Value.Kind, Is.EqualTo(DateTimeKind.Utc), "Npgsql refuses an unspecified kind");
        Assert.That(value.Value.ToString("O"), Is.EqualTo(expectedUtc));
    }

    [Test]
    public void AnApplicationSentAfterMidnightInPrague_IsInTheDayOfPrague_NotInTheDayOfUtc()
    {
        var sentAt = new DateTime(2026, 7, 4, 22, 30, 0, DateTimeKind.Utc); // 00:30 on 5 July in Prague
        var from = McpToolHost.ParseSubmissionDay("2026-07-05", "submittedFrom", endOfDay: false).Value!.Value;
        var to = McpToolHost.ParseSubmissionDay("2026-07-05", "submittedTo", endOfDay: true).Value!.Value;
        var dayBefore = McpToolHost.ParseSubmissionDay("2026-07-04", "submittedTo", endOfDay: true).Value!.Value;

        Assert.That(sentAt >= from && sentAt <= to, Is.True, "it was submitted on the 5th");
        Assert.That(sentAt <= dayBefore, Is.False, "and not on the 4th, which the UTC date would say");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void NoSubmissionDay_IsNoBoundAndNoError(string? text) =>
        Assert.That(McpToolHost.ParseSubmissionDay(text, "submittedFrom", false), Is.EqualTo(((DateTime?)null, (string?)null)));

    [Test]
    public void ABrokenSubmissionDay_IsTextForTheModel()
    {
        var (value, error) = McpToolHost.ParseSubmissionDay("next summer", "submittedTo", true);

        Assert.That(value, Is.Null);
        Assert.That(error, Does.Contain("submittedTo").And.Contain("RRRR-MM-DD"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void NoDate_IsNoDateAndNoError(string? text) =>
        Assert.That(McpToolHost.ParseDate(text, "from"), Is.EqualTo(((DateTime?)null, (string?)null)));

    [Test]
    public void ABrokenDate_IsTextForTheModel()
    {
        var (value, error) = McpToolHost.ParseDate("next summer", "submittedFrom");

        Assert.That(value, Is.Null);
        Assert.That(error, Does.Contain("submittedFrom").And.Contain("RRRR-MM-DD"));
    }

    [Test]
    public void CheckText_RefusesATextThatIsTooLong_AndOnlyThat()
    {
        Assert.That(McpToolHost.CheckText(null, "search", 5), Is.Null);
        Assert.That(McpToolHost.CheckText("12345", "search", 5), Is.Null);
        Assert.That(McpToolHost.CheckText("123456", "search", 5), Does.Contain("search").And.Contain("5"));
    }
}
