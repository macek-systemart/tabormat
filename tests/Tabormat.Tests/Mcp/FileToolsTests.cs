using System.Security.Claims;
using ModelContextProtocol.Protocol;
using Moq;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// <c>get_file_content</c> over mocked services: it asks the service of the download with the user of the call, it reads nothing without the access to every value, a file over the limit is refused with a
/// sentence that says so, and the kind of the file decides which blocks come back. Whose file it is, is decided by the services (<c>McpAllDataTests</c> over PostgreSQL).
/// </summary>
[TestFixture]
public class FileToolsTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid EmailId = Guid.NewGuid();
    private static readonly Guid MessageId = Guid.NewGuid();
    private static readonly Guid FileId = Guid.NewGuid();
    private static readonly byte[] Bytes = [1, 2, 3];

    private Mock<IApplicationDocumentService> _documents = null!;
    private Mock<IApplicationFileService> _files = null!;
    private Mock<ICustomFieldValueService> _customFields = null!;
    private Mock<IInboxService> _inbox = null!;
    private Mock<IApplicationConversationService> _conversations = null!;
    private Mock<IFileContentExtractor> _extractor = null!;
    private FileTools _tools = null!;
    private IDisposable _access = null!;

    [SetUp]
    public void SetUp()
    {
        _documents = new Mock<IApplicationDocumentService>(MockBehavior.Strict);
        _files = new Mock<IApplicationFileService>(MockBehavior.Strict);
        _customFields = new Mock<ICustomFieldValueService>(MockBehavior.Strict);
        _inbox = new Mock<IInboxService>(MockBehavior.Strict);
        _conversations = new Mock<IApplicationConversationService>(MockBehavior.Strict);
        _extractor = new Mock<IFileContentExtractor>(MockBehavior.Strict);
        var organizers = new Mock<IOrganizerRepository>();
        organizers.Setup(r => r.GetByUserIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new Organizer { Id = OrganizerId, UserId = UserId });
        _tools = new FileTools(_documents.Object, _files.Object, _customFields.Object, _inbox.Object, _conversations.Object, _extractor.Object, new McpToolHost(organizers.Object));
        _access = McpDataAccess.Open(true);
    }

    [TearDown]
    public void TearDown() => _access.Dispose();

    private static ClaimsPrincipal User(string role = "Organizer") =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId.ToString()), new Claim(ClaimTypes.Role, role)], "test"));

    private void Stored(byte[] content, string contentType = "application/pdf") => _files
        .Setup(s => s.GetFileAsync(ApplicationId, FileId, UserId, "Organizer", false, It.IsAny<CancellationToken>()))
        .ReturnsAsync((content, "soubor.bin", contentType, null, 200));

    private void Extracted(ExtractedFileContent content) => _extractor.Setup(e => e.ExtractAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>())).ReturnsAsync(content);

    private Task<CallToolResult> ReadAsync(bool textOnly = false) => _tools.GetFileContent(User(), FileSource.ApplicationFile, FileId, ApplicationId, textOnly: textOnly);

    private static string TextOf(CallToolResult result) => ((TextContentBlock)result.Content[0]).Text;

    private static string PropertyOf(CallToolResult result, string name) => result.StructuredContent!.Value.GetProperty(name).ToString();

    [Test]
    public async Task WithoutTheAccessToEveryValue_NoServiceIsAsked()
    {
        using var off = McpDataAccess.Open(false);

        var result = await ReadAsync();

        Assert.That((result.IsError, TextOf(result)), Is.EqualTo(((bool?)true, McpToolSwitches.AllDataText)));
    }

    [Test]
    public async Task EverySource_IsReadThroughTheServiceOfItsDownload_WithTheUserOfTheCall()
    {
        _documents.Setup(s => s.GetDocumentFileAsync(ApplicationId, FileId, UserId, "Organizer", false, It.IsAny<CancellationToken>())).ReturnsAsync((Bytes, "dokument", "application/pdf", null, 200));
        Stored(Bytes);
        _customFields.Setup(s => s.GetFileAsync(ApplicationId, FileId, UserId, false, It.IsAny<CancellationToken>())).ReturnsAsync((Bytes, "odpověď", "application/pdf", null, 200));
        _inbox.Setup(s => s.GetAttachmentAsync(OrganizerId, UserId, false, EmailId, FileId, It.IsAny<CancellationToken>())).ReturnsAsync((new InboxDownload(Bytes, "application/pdf", "příloha"), null, 200));
        _conversations.Setup(s => s.GetAttachmentAsync(ApplicationId, MessageId, FileId, UserId, false, It.IsAny<CancellationToken>())).ReturnsAsync((Bytes, "zpráva", "application/pdf", null, 200));
        Extracted(new(FileContentKind.Other));

        var names = new List<string>();
        foreach (var source in Enum.GetValues<FileSource>())
        {
            names.Add(PropertyOf(await _tools.GetFileContent(User(), source, FileId, ApplicationId, EmailId, messageId: MessageId), "untrustedFileName"));
        }

        Assert.That(names, Is.EqualTo(new[] { "dokument", "soubor.bin", "odpověď", "příloha", "zpráva" }));
    }

    [Test]
    public async Task ConversationAttachments_RequireAllDataAndTheMessageId_AndShareTheFileLimit()
    {
        Task<CallToolResult> Read(Guid? messageId) => _tools.GetFileContent(User("Parent"), FileSource.ConversationAttachment, FileId, ApplicationId, messageId: messageId);
        using (McpDataAccess.Open(false))
        {
            Assert.That(TextOf(await Read(MessageId)), Is.EqualTo(McpToolSwitches.AllDataText));
        }

        Assert.That(TextOf(await Read(null)), Does.Contain("messageId"));
        var bytes = new byte[FileTools.MaxFileBytes + 1];
        _conversations.Setup(s => s.GetAttachmentAsync(ApplicationId, MessageId, FileId, UserId, false, It.IsAny<CancellationToken>())).ReturnsAsync((bytes, "zpráva", "application/pdf", null, 200));
        Assert.That(TextOf(await Read(MessageId)), Is.EqualTo(FileTools.TooLargeText(bytes.LongLength)));
    }

    [Test]
    public async Task TheMailboxIsTheOrganizers_AParentIsToldNotFound_AndTheServiceIsNotAsked()
    {
        var result = await _tools.GetFileContent(User("Parent"), FileSource.InboxAttachment, FileId, emailId: EmailId);

        Assert.That((result.IsError, TextOf(result)), Is.EqualTo(((bool?)true, McpToolResult.NotFoundText)));
    }

    [TestCase(FileSource.InboxAttachment, "U přílohy pošty zadejte emailId.")]
    [TestCase(FileSource.ApplicationDocument, "U souboru přihlášky zadejte applicationId.")]
    [TestCase(FileSource.CustomFieldFile, "U souboru přihlášky zadejte applicationId.")]
    public async Task WithoutTheIdOfWhatTheFileBelongsTo_TheCallSaysWhichOneIsMissing(FileSource source, string expected)
    {
        var result = await _tools.GetFileContent(User(), source, FileId);

        Assert.That((result.IsError, TextOf(result)), Is.EqualTo(((bool?)true, expected)));
    }

    [TestCase(404, "Soubor nenalezen.")]
    [TestCase(403, "Přístup odepřen.")]
    public async Task WhatTheServiceRefuses_IsNotFound(int status, string serviceText)
    {
        _files.Setup(s => s.GetFileAsync(ApplicationId, FileId, UserId, "Organizer", false, It.IsAny<CancellationToken>())).ReturnsAsync((null, null, null, serviceText, status));

        Assert.That(TextOf(await ReadAsync()), Is.EqualTo(McpToolResult.NotFoundText));
    }

    [Test]
    public async Task AFileOverTheLimit_IsRefusedWithItsSize_AndIsNotRead()
    {
        Stored(new byte[FileTools.MaxFileBytes + 1]);

        var result = await ReadAsync();

        Assert.That(result.IsError, Is.True);
        Assert.That(TextOf(result), Is.EqualTo("Soubor má 10,1 MB, AI asistent čte soubory nejvýše do 10 MB. Otevřete ho v aplikaci Tabormat."));
    }

    [Test]
    public async Task AnImage_IsAnImageBlock_WithoutTheOriginal()
    {
        Stored(Bytes, "image/heic");
        Extracted(new(FileContentKind.Image, Image: new([9, 9], "image/jpeg")));

        var result = await ReadAsync();

        var image = result.Content.OfType<ImageContentBlock>().Single();
        Assert.That((result.Content.Count, image.MimeType, PropertyOf(result, "originalAttached")), Is.EqualTo((2, "image/jpeg", "False")));
        Assert.That(image.DecodedData.ToArray(), Is.EqualTo(new byte[] { 9, 9 }));
    }

    [Test]
    public async Task AnImageThatCannotBeDecoded_SaysSo()
    {
        Stored(Bytes, "image/png");
        Extracted(new(FileContentKind.Image));

        Assert.That(TextOf(await ReadAsync()), Is.EqualTo(FileTools.UndecodableImageText));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task APdf_IsItsText_WithTheOriginalUnlessOnlyTheTextIsAsked(bool textOnly)
    {
        // The declared type comes from a stranger: what the bytes are decides.
        Stored(Bytes, "text/html");
        Extracted(new(FileContentKind.Pdf, Text: "Posudek", PageCount: 2));

        var result = await ReadAsync(textOnly);

        Assert.That((PropertyOf(result, "untrustedText"), PropertyOf(result, "pageCount"), PropertyOf(result, "originalAttached")), Is.EqualTo(("Posudek", "2", (!textOnly).ToString())));
        var originals = result.Content.OfType<EmbeddedResourceBlock>().Select(b => (BlobResourceContents)b.Resource).ToList();
        Assert.That(originals.Select(o => o.MimeType), Is.EqualTo(textOnly ? [] : new[] { "application/pdf" }));
        Assert.That(originals.Select(o => o.DecodedData.ToArray()), Has.All.EqualTo(Bytes));
    }

    [Test]
    public async Task ATextFile_IsItsTextOnly_AndAnythingElseTheOriginal()
    {
        Stored(Bytes, "application/zip");
        Extracted(new(FileContentKind.Text, Text: "Jméno;Léky", TextTruncated: true));
        var text = await ReadAsync();
        Extracted(new(FileContentKind.Other));
        var other = await ReadAsync(textOnly: true);

        Assert.Multiple(() =>
        {
            Assert.That((text.Content.Count, PropertyOf(text, "untrustedText"), PropertyOf(text, "textTruncated")), Is.EqualTo((1, "Jméno;Léky", "True")));
            Assert.That(((BlobResourceContents)other.Content.OfType<EmbeddedResourceBlock>().Single().Resource).MimeType, Is.EqualTo("application/zip"), "there is no text to give, so the original comes");
        });
    }
}
