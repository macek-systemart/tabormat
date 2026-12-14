using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The e-mail to a user that an AI application has been connected to the account (D-112): which application, which access, when (Prague time) and the way to
/// the page where it is disconnected; nothing that could be used to connect (no code, no token) and a fallback text when the template cannot be rendered.
/// </summary>
[TestFixture]
public class McpConnectionNotificationServiceTests
{
    private const string ManageUrl = "https://app.tabormat.test/ai-asistent";

    private Mock<IEmailTemplateRenderer> _renderer = null!;
    private Mock<IEmailQueueService> _queue = null!;
    private List<EmailMessage> _sent = null!;
    private Dictionary<string, string>? _variables;

    [SetUp]
    public void SetUp()
    {
        _sent = [];
        _variables = null;
        _renderer = new Mock<IEmailTemplateRenderer>();
        _renderer.Setup(r => r.BuildAiAssistantUrl()).Returns(ManageUrl);
        _renderer.Setup(r => r.RenderAsync(McpConnectionNotificationService.TemplateCode, Guid.Empty, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback((string _, Guid _, Dictionary<string, string> variables, CancellationToken _) => _variables = variables)
            .ReturnsAsync((new RenderedEmailResponse { Subject = "Rendered subject", Body = "<p>Rendered body</p>" }, null, 200));
        _queue = new Mock<IEmailQueueService>();
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => _sent.Add(message))
            .ReturnsAsync(true);
    }

    private McpConnectionNotificationService Service() => new(_renderer.Object, _queue.Object);

    private static readonly DateTime End = new(2027, 6, 3, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>An application that registered itself and whose code went to this computer, until a test says otherwise.</summary>
    private static McpConnectionDetails Details() => new(false, null, "127.0.0.1", true, End);

    private Task<bool> NotifyAsync(string address, string name, McpAccess access, DateTime at, McpConnectionDetails? details = null) =>
        Service().NotifyConnectedAsync(address, name, access, at, details ?? Details());

    [Test]
    public async Task Notify_QueuesTheRenderedTemplate_ToTheSignInAddress()
    {
        var queued = await NotifyAsync("user@example.com", "Claude", McpAccess.Write, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc));

        Assert.That(queued, Is.True);
        var mail = _sent.Single();
        Assert.That(mail.To, Is.EqualTo("user@example.com"));
        Assert.That(mail.TemplateCode, Is.EqualTo("mcp_connection_created"));
        Assert.That(mail.Subject, Is.EqualTo("Rendered subject"));
        Assert.That(mail.Body, Is.EqualTo("<p>Rendered body</p>"));
        Assert.That(mail.Priority, Is.EqualTo(1), "a security notice goes before the bulk");
    }

    [Test]
    public async Task Notify_TheVariablesTellTheApplicationTheAccessThePragueTimeAndWhereToDisconnect()
    {
        await NotifyAsync("user@example.com", "My assistant", McpAccess.Write, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc));

        Assert.That(_variables, Is.EqualTo(new Dictionary<string, string>
        {
            ["clientName"] = "My assistant",
            ["access"] = "čtení a zápis",
            ["connectedAt"] = "5. 12. 2026 13:05",
            ["verified"] = "neověřená",
            ["source"] = "zaregistrovala se sama",
            ["returnHost"] = "tento počítač",
            ["validUntil"] = "3. 6. 2027",
            ["manageUrl"] = ManageUrl,
        }), "12:05 UTC is 13:05 in Prague in December");
    }

    [Test]
    public async Task Notify_ASummerTime_IsShownInTheSummerOffset()
    {
        await NotifyAsync("user@example.com", "Claude", McpAccess.Read, new DateTime(2026, 7, 1, 12, 5, 0, DateTimeKind.Utc));

        Assert.That(_variables!["connectedAt"], Is.EqualTo("1. 7. 2026 14:05"));
        Assert.That(_variables["access"], Is.EqualTo("čtení"));
    }

    [Test]
    public async Task Notify_CarriesTheHeadersThatKeepItOutOfTheMailboxOfTheOrganizer()
    {
        await NotifyAsync("user@example.com", "Claude", McpAccess.Read, DateTime.UtcNow);

        var headers = _sent.Single().Headers!;
        Assert.That(headers["Auto-Submitted"], Is.EqualTo("auto-generated"));
        Assert.That(headers[InboundMailRules.NotificationHeader], Is.EqualTo("mcp-connection"), "the sign-in address may be a mailbox the platform downloads: it must not be taken for a parent's message");
    }

    [Test]
    public async Task Notify_WithoutAUsableTemplate_StillSendsAPlainNoticeWithTheLink()
    {
        _renderer.Setup(r => r.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null, "missing", 404));

        var queued = await NotifyAsync("user@example.com", "Claude", McpAccess.Write, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc));

        Assert.That(queued, Is.True);
        var mail = _sent.Single();
        Assert.That(mail.Subject, Is.EqualTo("K vašemu účtu se připojila AI aplikace"));
        Assert.That(mail.Body, Does.Contain("Claude").And.Contain("čtení a zápis").And.Contain(ManageUrl));
        Assert.That(mail.Body, Does.Contain("je neověřená a zaregistrovala se sama").And.Contain("na tento počítač").And.Contain("do 3. 6. 2027"), "the details are in the fallback too");
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("deleted-1234@tabormat.invalid", TestName = "ErasedAccount")]
    [TestCase("bad\r\nBcc: x@example.com@example.com", TestName = "ControlCharacters")]
    public async Task Notify_ToNobody_SendsNothing(string address)
    {
        var queued = await NotifyAsync(address, "Claude", McpAccess.Read, DateTime.UtcNow);

        Assert.That(queued, Is.False);
        Assert.That(_sent, Is.Empty);
    }

    [Test]
    public async Task Notify_WhenTheQueueRefuses_SaysSo()
    {
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        Assert.That(await NotifyAsync("user@example.com", "Claude", McpAccess.Read, DateTime.UtcNow), Is.False);
    }

    [Test]
    public async Task Notify_AnApplicationNameWithMarkup_IsHandedToTheRendererAsText()
    {
        // The renderer escapes every variable that is not marked as HTML; the service must not mark the name as one or add markup of its own.
        await NotifyAsync("user@example.com", "<script>alert(1)</script>", McpAccess.Read, DateTime.UtcNow);

        Assert.That(_variables!["clientName"], Is.EqualTo("<script>alert(1)</script>"));
        Assert.That(_variables.Keys, Does.Not.Contain("body").And.Not.Contain("signature"), "the HTML variables of the renderer are not used");
    }

    // --- who the application is and where the code went (D-119, D-120): a variable of its own for each, the time stays a time -------------------

    [Test]
    public async Task Notify_AVerifiedApplication_SaysWhereItIsFromWhereTheCodeWentAndUntilWhenItLasts()
    {
        var details = new McpConnectionDetails(true, "claude.ai", "claude.ai", false, End);

        await NotifyAsync("user@example.com", "Claude", McpAccess.Read, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc), details);

        Assert.That(_variables!["connectedAt"], Is.EqualTo("5. 12. 2026 13:05"), "the time is only a time, no sentence is folded into it");
        Assert.That(_variables["verified"], Is.EqualTo("ověřená"));
        Assert.That(_variables["source"], Is.EqualTo("údaje o ní jsou z adresy claude.ai"));
        Assert.That(_variables["returnHost"], Is.EqualTo("claude.ai"));
        Assert.That(_variables["validUntil"], Is.EqualTo("3. 6. 2027"));
        Assert.That(_variables["clientName"], Is.EqualTo("Claude"), "the name is the one the application gave itself, the rest is said beside it");
    }

    [Test]
    public async Task Notify_AnApplicationThatRegisteredItself_IsSaidToBeUnverified()
    {
        var details = new McpConnectionDetails(false, null, "evil.example", false, End);

        await NotifyAsync("user@example.com", "Claude", McpAccess.Write, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc), details);

        Assert.That(_variables!["verified"], Is.EqualTo("neověřená"));
        Assert.That(_variables["source"], Is.EqualTo("zaregistrovala se sama"));
        Assert.That(_variables["returnHost"], Is.EqualTo("evil.example"));
    }

    [Test]
    public async Task Notify_AnUnverifiedMetadataDocument_NamesTheHostItCameFrom()
    {
        var details = new McpConnectionDetails(false, "assistant.example", "assistant.example", false, End);

        await NotifyAsync("user@example.com", "Claude", McpAccess.Read, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc), details);

        Assert.That(_variables!["verified"], Is.EqualTo("neověřená"));
        Assert.That(_variables["source"], Is.EqualTo("údaje o ní jsou z adresy assistant.example"));
    }

    [Test]
    public async Task Notify_ACodeThatWentToThisComputer_SaysSoInsteadOfNamingAHost()
    {
        var details = new McpConnectionDetails(false, null, "127.0.0.1", true, End);

        await NotifyAsync("user@example.com", "Claude Code", McpAccess.Read, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc), details);

        Assert.That(_variables!["returnHost"], Is.EqualTo("tento počítač"));
        Assert.That(_variables.Values, Has.None.Contain("127.0.0.1"));
    }

    [Test]
    public async Task Notify_AReturnHostThatCouldNotBeRead_IsNotLeftEmpty()
    {
        var details = new McpConnectionDetails(false, null, string.Empty, false, End);

        await NotifyAsync("user@example.com", "Claude", McpAccess.Read, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc), details);

        Assert.That(_variables!["returnHost"], Is.EqualTo("neznámé místo"), "a sentence with a hole in it says nothing to the user");
    }

    [Test]
    public async Task Notify_TheEndOfTheConnection_IsShownAsAPragueDate()
    {
        // 23:30 UTC on the last day of May is already June in Prague in summer time.
        var details = new McpConnectionDetails(true, "claude.ai", "claude.ai", false, new DateTime(2027, 5, 31, 23, 30, 0, DateTimeKind.Utc));

        await NotifyAsync("user@example.com", "Claude", McpAccess.Read, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc), details);

        Assert.That(_variables!["validUntil"], Is.EqualTo("1. 6. 2027"));
    }

    [Test]
    public async Task Notify_WithoutAUsableTemplate_TheFallbackCarriesTheDetailsToo()
    {
        _renderer.Setup(r => r.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null, "missing", 404));
        var details = new McpConnectionDetails(false, null, "evil.example", false, End);

        await NotifyAsync("user@example.com", "Claude", McpAccess.Write, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc), details);

        Assert.That(_sent.Single().Body, Does.Contain("je neověřená a zaregistrovala se sama").And.Contain("evil.example").And.Contain("3. 6. 2027"));
    }

    [Test]
    public async Task Notify_EveryVariableTheTemplateHas_IsGivenAValue()
    {
        // The variables the seeded template declares (EmailTemplateConfiguration) are exactly the keys handed to the renderer: a variable without a value would be printed as it is.
        await NotifyAsync("user@example.com", "Claude", McpAccess.Read, new DateTime(2026, 12, 5, 12, 5, 0, DateTimeKind.Utc));

        Assert.That(_variables!.Keys, Is.EquivalentTo(new[] { "clientName", "access", "connectedAt", "verified", "source", "returnHost", "validUntil", "manageUrl" }));
        Assert.That(_variables.Values, Has.None.Empty);
    }

    [Test]
    public void AccessText_NamesTheTwoLevels()
    {
        Assert.That(McpConnectionNotificationService.AccessText(McpAccess.Read), Is.EqualTo("čtení"));
        Assert.That(McpConnectionNotificationService.AccessText(McpAccess.Write), Is.EqualTo("čtení a zápis"));
    }
}
