using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The reading of an attachment from the raw message (E3a review, D-098). The raw message used to be read into memory whole, parsed into a second
/// copy of its parts and decoded into a stream that doubled its way up, so a download held about four times the message; the reader now parses from
/// the stream of the file, leaves the parts where they are and decodes into one buffer of the exact size.
/// </summary>
[TestFixture]
public class InboxAttachmentReaderTests
{
    private InboxFixture _f = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private async Task<(InboundEmail Email, InboundEmailAttachment Attachment)> EmailWithAsync(byte[] raw, int partIndex = 1)
    {
        var attachment = InboxFixture.Attachment(partIndex: partIndex);
        var email = await _f.AddEmailAsync(raw: raw, attachments: [attachment]);
        return (email, attachment);
    }

    private static byte[] RawWithFile(byte[] content) => InboundMailTestData.Multipart(
        "mixed", [InboundMailTestData.TextPart("plain", "Posílám přílohu."), InboundMailTestData.FilePart("application/pdf", "velka.pdf", content)]);

    [Test]
    public async Task ABigAttachment_IsHeldInMemoryAboutOnce_NotOnceForEveryStepOfReadingIt()
    {
        var content = new byte[6 * 1024 * 1024];
        new Random(7).NextBytes(content);
        var (email, attachment) = await EmailWithAsync(RawWithFile(content));
        var reader = _f.CreateAttachmentReader();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var (bytes, error, status) = await reader.ReadAsync(email, attachment);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200), error);
            Assert.That(bytes!.AsSpan().SequenceEqual(content), Is.True, "byte for byte");
            Assert.That(
                allocated, Is.LessThan(content.Length * 3L / 2),
                $"reading the attachment allocated {allocated / (1024 * 1024.0):0.0} MB for a part of {content.Length / (1024 * 1024.0):0.0} MB: more than one copy of it");
        });
    }

    [Test]
    public async Task TheRawFile_IsOpenedAsAStream_AndClosedAfterwards()
    {
        var (email, attachment) = await EmailWithAsync(RawWithFile([1, 2, 3, 4]));

        var (bytes, _, status) = await _f.CreateAttachmentReader().ReadAsync(email, attachment);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(bytes, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
            Assert.That(_f.Opened.Single().IsDisposed, Is.True);
            _f.Storage.Verify(s => s.GetFileAsync(email.RawPath, It.IsAny<CancellationToken>()), Times.Never, "the whole file is not read into memory");
        });
    }

    [Test]
    public async Task ThePartThatIsNotThere_ClosesTheRawFileToo()
    {
        var (email, attachment) = await EmailWithAsync(InboundMailTestData.Simple(), partIndex: 5);

        var (_, error, status) = await _f.CreateAttachmentReader().ReadAsync(email, attachment);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo(InboxAttachmentReader.AttachmentMissingError));
            Assert.That(_f.Opened.Single().IsDisposed, Is.True);
        });
    }

    [Test]
    public async Task AMessageThatBreaksTheLimitsNow_IsUnreadable_AndClosesTheRawFile()
    {
        var (email, attachment) = await EmailWithAsync(RawWithFile([1, 2, 3, 4]));
        var strict = new InboxAttachmentReader(_f.Storage.Object, Options.Create(new MailProcessingSettings { MaxParts = 1 }), NullLogger<InboxAttachmentReader>.Instance);

        var (bytes, error, status) = await strict.ReadAsync(email, attachment);

        Assert.Multiple(() =>
        {
            Assert.That(bytes, Is.Null);
            Assert.That(status, Is.EqualTo(422));
            Assert.That(error, Is.EqualTo(InboxAttachmentReader.UnreadableError));
            Assert.That(_f.Opened.Single().IsDisposed, Is.True);
        });
    }

    [Test]
    public async Task AnAttachedMessage_IsTheMessageAsAnEmlFile()
    {
        string[] inner =
        [
            "Content-Type: message/rfc822",
            "Content-Disposition: attachment; filename=\"zprava.eml\"",
            "",
            "From: a@example.test",
            "To: b@example.test",
            "Subject: Inner subject",
            "Date: Wed, 02 Dec 2026 10:00:00 +0100",
            "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=utf-8",
            "",
            "Inner body"
        ];
        var raw = InboundMailTestData.Multipart("mixed", [InboundMailTestData.TextPart("plain", "Přeposlaná zpráva."), inner]);
        var (email, attachment) = await EmailWithAsync(raw);

        var (bytes, error, status) = await _f.CreateAttachmentReader().ReadAsync(email, attachment);

        Assert.That(status, Is.EqualTo(200), error);
        var text = System.Text.Encoding.UTF8.GetString(bytes!);
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Subject: Inner subject"));
            Assert.That(text, Does.Contain("Inner body"));
        });
    }
}
