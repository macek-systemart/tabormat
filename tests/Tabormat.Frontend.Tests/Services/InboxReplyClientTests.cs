using System.Net;
using System.Text;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class InboxReplyClientTests
{
    private static readonly Guid OrganizerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid EmailId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private StubHttpMessageHandler _handler = null!;
    private InboxReplyClient _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _handler = new StubHttpMessageHandler();
        _sut = new InboxReplyClient(new HttpClient(_handler) { BaseAddress = new Uri("https://api.test.com/") });
    }

    [TearDown]
    public void TearDown() => _handler.Dispose();

    // The generated client sends the attachments as text fields without a file name (D-101), which the server cannot bind:
    // the reply is a multipart form with the Body field and one "attachments" file part per file, with its name and type.
    [Test]
    public async Task Send_PostsTheBodyAndEveryAttachmentAsAFilePartWithItsNameAndType()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4 test");
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF };
        _handler.RespondJson(new InboxReplyResponse { MessageId = Guid.NewGuid(), Recipient = "matka@example.test", LoggedToApplication = true });

        var outcome = await _sut.SendAsync(OrganizerId, EmailId, "Dobrý den,\nděkujeme.", [
            new BufferedFile(pdf, "potvrzení.pdf", "application/pdf"),
            new BufferedFile(png, "foto.png", "image/png"),
        ]);

        var request = _handler.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Uri!.AbsolutePath, Is.EqualTo($"/api/organizers/{OrganizerId}/inbox/{EmailId}/reply"));
            Assert.That(request.Fields["Body"], Is.EqualTo("Dobrý den,\nděkujeme."));
            Assert.That(request.Files.Select(f => (f.Name, f.FileName, f.ContentType)), Is.EqualTo(new[]
            {
                ("attachments", "potvrzení.pdf", "application/pdf"), ("attachments", "foto.png", "image/png"),
            }));
            Assert.That(request.Files[0].Content, Is.EqualTo(pdf));
            Assert.That(request.Files[1].Content, Is.EqualTo(png));
            Assert.That(outcome.Error, Is.Null);
            Assert.That(outcome.Reply!.Recipient, Is.EqualTo("matka@example.test"));
            Assert.That(outcome.Reply.LoggedToApplication, Is.True);
        });
    }

    [Test]
    public async Task Send_WithoutAttachments_PostsOnlyTheBody()
    {
        _handler.RespondJson(new InboxReplyResponse { Recipient = "otec@example.test" });

        var outcome = await _sut.SendAsync(OrganizerId, EmailId, "Děkujeme.", []);

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Requests.Single().Files, Is.Empty);
            Assert.That(outcome.Reply!.LoggedToApplication, Is.False);
        });
    }

    [Test]
    public async Task Send_AFileWithoutAContentType_IsSentAsAnOctetStream()
    {
        _handler.RespondJson(new InboxReplyResponse());

        await _sut.SendAsync(OrganizerId, EmailId, "x", [new BufferedFile([1, 2, 3], "data.bin", "")]);

        Assert.That(_handler.Requests.Single().Files.Single().ContentType, Is.EqualTo("application/octet-stream"));
    }

    // The reverse proxy refuses a body over its limit with an HTML page: the text says what the organizer can do about it.
    [Test]
    public async Task Send_TheProxyRefusesTheSize_SaysTheAttachmentsAreTooLarge()
    {
        _handler.Respond(HttpStatusCode.RequestEntityTooLarge);

        var outcome = await _sut.SendAsync(OrganizerId, EmailId, "x", []);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Reply, Is.Null);
            Assert.That(outcome.Error, Is.EqualTo(InboxReplyClient.TooLarge));
        });
    }

    [Test]
    public async Task Send_TheServerRefuses_ShowsItsCzechMessage()
    {
        _handler.Respond(HttpStatusCode.BadRequest, "{\"error\":\"Zpráva je příliš dlouhá.\"}");

        var outcome = await _sut.SendAsync(OrganizerId, EmailId, "x", []);

        Assert.That(outcome, Is.EqualTo(new InboxReplyOutcome(null, "Zpráva je příliš dlouhá.")));
    }

    [Test]
    public async Task Send_AnErrorWithoutAMessage_SaysTheReplyWasNotSent()
    {
        _handler.Respond(HttpStatusCode.BadGateway);

        var outcome = await _sut.SendAsync(OrganizerId, EmailId, "x", []);

        Assert.That(outcome, Is.EqualTo(new InboxReplyOutcome(null, InboxReplyClient.Failed)));
    }

    [Test]
    public async Task Send_NoConnection_SaysSo()
    {
        _handler.Throw(new HttpRequestException("Connection refused"));

        var outcome = await _sut.SendAsync(OrganizerId, EmailId, "x", []);

        Assert.That(outcome, Is.EqualTo(new InboxReplyOutcome(null, ApiServerError.ConnectionFailed)));
    }

    [Test]
    public async Task Send_ABodyThatIsNotTheExpectedJson_SaysSomethingWentWrong()
    {
        _handler.Respond(HttpStatusCode.OK, "<html>not json</html>");

        var outcome = await _sut.SendAsync(OrganizerId, EmailId, "x", []);

        Assert.That(outcome, Is.EqualTo(new InboxReplyOutcome(null, ApiServerError.Unexpected)));
    }
}
