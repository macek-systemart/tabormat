using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.ApiKeys;

/// <summary>The e-mail that a key of the REST API was made: to the sign-in address, with what the key may do and where it is revoked; never with the key itself.</summary>
[TestFixture]
public class ApiKeyNotificationServiceTests
{
    private const string KeysUrl = "https://app.tabormat.test/organizer/api";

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
        _renderer.Setup(r => r.BuildApiKeysUrl()).Returns(KeysUrl);
        _renderer.Setup(r => r.RenderAsync(ApiKeyNotificationService.TemplateCode, Guid.Empty, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback((string _, Guid _, Dictionary<string, string> variables, CancellationToken _) => _variables = variables)
            .ReturnsAsync((new RenderedEmailResponse { Subject = "Rendered subject", Body = "<p>Rendered body</p>" }, null, 200));
        _queue = new Mock<IEmailQueueService>();
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => _sent.Add(message))
            .ReturnsAsync(true);
    }

    private ApiKeyNotificationService Service() => new(_renderer.Object, _queue.Object);

    private static ApiKeyResponse Key(ApiKeyAccess access = ApiKeyAccess.Write, bool sensitive = true, DateTime? expiresAt = null) => new()
    {
        Id = Guid.NewGuid(), Name = "Účetnictví", Access = access, SensitiveData = sensitive, CreatedAt = new DateTime(2026, 12, 12, 9, 5, 0, DateTimeKind.Utc), ExpiresAt = expiresAt,
    };

    [Test]
    public async Task Notify_QueuesTheRenderedTemplate_ToTheSignInAddress_AsANotice()
    {
        var queued = await Service().NotifyCreatedAsync(" owner@example.com ", Key(expiresAt: new DateTime(2027, 6, 1, 10, 0, 0, DateTimeKind.Utc)));

        var mail = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(queued, Is.True);
            Assert.That(mail.To, Is.EqualTo("owner@example.com"));
            Assert.That(mail.TemplateCode, Is.EqualTo("api_key_created"));
            Assert.That((mail.Subject, mail.Body), Is.EqualTo(("Rendered subject", "<p>Rendered body</p>")));
            Assert.That(mail.Headers!["Auto-Submitted"], Is.EqualTo("auto-generated"));
            Assert.That(mail.Headers[InboundMailRules.NotificationHeader], Is.EqualTo(ApiKeyNotificationService.NotificationKind));
            Assert.That(_variables, Is.EqualTo(new Dictionary<string, string>
            {
                ["keyName"] = "Účetnictví",
                ["access"] = "čtení a zápis, včetně citlivých údajů",
                ["createdAt"] = "12. 12. 2026 10:05",
                ["validUntil"] = "do 1. 6. 2027 12:00",
                ["manageUrl"] = KeysUrl,
            }));
        });
    }

    [Test]
    public async Task ATemplateThatCannotBeRendered_StillSendsTheNotice_InPlainWords()
    {
        _renderer.Setup(r => r.RenderAsync(ApiKeyNotificationService.TemplateCode, Guid.Empty, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((RenderedEmailResponse?)null, "Šablona nenalezena.", 404));

        await Service().NotifyCreatedAsync("owner@example.com", Key(ApiKeyAccess.Read, sensitive: false));

        Assert.Multiple(() =>
        {
            Assert.That(_sent.Single().Subject, Is.EqualTo("Tabormat – vznikl nový klíč API"));
            Assert.That(_sent.Single().Body, Does.Contain("jen čtení, bez citlivých údajů").And.Contain("dokud ho neodvoláte").And.Contain(KeysUrl).And.Contain("změňte si heslo"));
        });
    }

    [TestCase("")]
    [TestCase("deleted-1234@deleted.tabormat.invalid", TestName = "ErasedAccount")]
    [TestCase("owner@example.com\r\nBcc: x@example.com")]
    public async Task NobodyToSendItTo_SendsNothing(string address)
    {
        Assert.Multiple(async () =>
        {
            Assert.That(await Service().NotifyCreatedAsync(address, Key()), Is.False);
            Assert.That(_sent, Is.Empty);
        });
    }
}
