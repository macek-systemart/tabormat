using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The e-mail that the automatic use of AI proposals was turned on: to the sign-in address of who did it, with the time in Prague and the way to the page where it is
/// turned off, marked as a notice (the mailbox guard drops it); a fallback text when the template cannot be rendered, nothing to an erased account.
/// </summary>
[TestFixture]
public class AiAutoApplyNotificationServiceTests
{
    private const string AssistantUrl = "https://app.tabormat.test/ai-asistent";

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
        _renderer.Setup(r => r.BuildAiAssistantUrl()).Returns(AssistantUrl);
        _renderer.Setup(r => r.RenderAsync(AiAutoApplyNotificationService.TemplateCode, Guid.Empty, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback((string _, Guid _, Dictionary<string, string> variables, CancellationToken _) => _variables = variables)
            .ReturnsAsync((new RenderedEmailResponse { Subject = "Rendered subject", Body = "<p>Rendered body</p>" }, null, 200));
        _queue = new Mock<IEmailQueueService>();
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => _sent.Add(message))
            .ReturnsAsync(true);
    }

    private AiAutoApplyNotificationService Service() => new(_renderer.Object, _queue.Object);

    private static readonly DateTime At = new(2026, 12, 12, 9, 5, 0, DateTimeKind.Utc);

    [Test]
    public async Task Notify_QueuesTheRenderedTemplate_ToTheSignInAddress_AsANotice()
    {
        var queued = await Service().NotifyEnabledAsync(" owner@example.com ", At);

        var mail = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(queued, Is.True);
            Assert.That(mail.To, Is.EqualTo("owner@example.com"));
            Assert.That(mail.TemplateCode, Is.EqualTo("ai_auto_apply_enabled"));
            Assert.That((mail.Subject, mail.Body), Is.EqualTo(("Rendered subject", "<p>Rendered body</p>")));
            Assert.That(mail.Headers!["Auto-Submitted"], Is.EqualTo("auto-generated"));
            Assert.That(mail.Headers[InboundMailRules.NotificationHeader], Is.EqualTo(AiAutoApplyNotificationService.NotificationKind));
            Assert.That(_variables, Is.EqualTo(new Dictionary<string, string>
            {
                ["enabledAt"] = "12. 12. 2026 10:05",
                ["settingsUrl"] = AssistantUrl + "/nastroje",
            }));
        });
    }

    [Test]
    public async Task ATemplateThatCannotBeRendered_StillSendsTheNotice_InPlainWords()
    {
        _renderer.Setup(r => r.RenderAsync(AiAutoApplyNotificationService.TemplateCode, Guid.Empty, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((RenderedEmailResponse?)null, "Šablona nenalezena.", 404));

        await Service().NotifyEnabledAsync("owner@example.com", At);

        var mail = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(mail.Subject, Is.EqualTo("Tabormat – návrhy AI se teď použijí automaticky"));
            Assert.That(mail.Body, Does.Contain("12. 12. 2026 10:05").And.Contain(AssistantUrl + "/nastroje").And.Contain("změňte si heslo"));
        });
    }

    [TestCase("")]
    [TestCase("deleted-1234@deleted.tabormat.invalid", TestName = "ErasedAccount")]
    [TestCase("owner@example.com\r\nBcc: x@example.com")]
    public async Task NobodyToSendItTo_SendsNothing(string address)
    {
        Assert.Multiple(async () =>
        {
            Assert.That(await Service().NotifyEnabledAsync(address, At), Is.False);
            Assert.That(_sent, Is.Empty);
        });
    }
}
