using System.Reflection;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.Controllers;
using Tabormat.Application.Models;
using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

// Přílohy hromadného e-mailu (gdpr-email#11): nejvýš 10 souborů a 8 MB celkem, aby požadavek prošel reverzní proxy
// s limitem těla 10 MB (např. nginx s client_max_body_size 10m). Limity a převod byly v CampsController (A10).
[TestFixture]
public class BulkEmailAttachmentsTests
{
    private const long EightMegabytes = 8 * 1024 * 1024;

    private static AttachmentUpload Upload(long length, string fileName = "pokyny.pdf", string? contentType = "application/pdf") =>
        new(fileName, contentType, length, () => new MemoryStream(new byte[length]));

    private static AttachmentUpload Upload(byte[] content, string fileName, string? contentType, Action<Stream>? opened = null) =>
        new(fileName, contentType, content.Length, () =>
        {
            var stream = new MemoryStream(content);
            opened?.Invoke(stream);
            return stream;
        });

    [Test]
    public void Limits_AreTenFilesAndEightMegabytes()
    {
        Assert.That(BulkEmailAttachments.MaxCount, Is.EqualTo(10));
        Assert.That(BulkEmailAttachments.MaxTotalSize, Is.EqualTo(EightMegabytes));
    }

    [Test]
    public void BulkSendEmail_RequestSizeLimit_IsNineMegabytesToLeaveRoomForTheFormFields()
    {
        var action = typeof(CampParticipantsController).GetMethod(nameof(CampParticipantsController.BulkSendEmail))!;

        var limit = action.GetCustomAttribute<RequestSizeLimitAttribute>();

        Assert.That(limit, Is.Not.Null);
        Assert.That(((IRequestSizeLimitMetadata)limit!).MaxRequestBodySize, Is.EqualTo(9 * 1024 * 1024));
    }

    [Test]
    public void Validate_NoAttachments_Passes()
    {
        Assert.That(BulkEmailAttachments.Validate(null), Is.Null);
        Assert.That(BulkEmailAttachments.Validate([]), Is.Null);
    }

    [Test]
    public void Validate_TenAttachmentsOfExactlyEightMegabytes_Passes()
    {
        var uploads = Enumerable.Range(0, 10).Select(_ => Upload(EightMegabytes / 10)).ToList();
        uploads[0] = Upload(EightMegabytes - (EightMegabytes / 10 * 9));

        Assert.That(uploads.Sum(u => u.Length), Is.EqualTo(EightMegabytes));
        Assert.That(BulkEmailAttachments.Validate(uploads), Is.Null);
    }

    [Test]
    public void Validate_ElevenAttachments_ReturnsCzechCountMessage()
    {
        var uploads = Enumerable.Range(0, 11).Select(_ => Upload(1)).ToList();

        Assert.That(BulkEmailAttachments.Validate(uploads), Is.EqualTo("Maximální počet příloh je 10."));
    }

    [Test]
    public void Validate_OverEightMegabytesInTotal_ReturnsCzechSizeMessage()
    {
        var uploads = new List<AttachmentUpload> { Upload(EightMegabytes), Upload(1) };

        Assert.That(BulkEmailAttachments.Validate(uploads), Is.EqualTo("Celková velikost příloh nesmí překročit 8 MB."));
    }

    [Test]
    public void Validate_TooManyAndTooLarge_ReportsTheCountFirst()
    {
        var uploads = Enumerable.Range(0, 11).Select(_ => Upload(EightMegabytes)).ToList();

        Assert.That(BulkEmailAttachments.Validate(uploads), Is.EqualTo("Maximální počet příloh je 10."));
    }

    [Test]
    public async Task ToEmailAttachmentsAsync_NoAttachments_ReturnsNullNotAnEmptyList()
    {
        Assert.That(await BulkEmailAttachments.ToEmailAttachmentsAsync(null, CancellationToken.None), Is.Null);
        Assert.That(await BulkEmailAttachments.ToEmailAttachmentsAsync([], CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task ToEmailAttachmentsAsync_KeepsNameTypeAndOrder_AndEncodesTheContentInBase64()
    {
        var uploads = new List<AttachmentUpload>
        {
            Upload([1, 2, 3], "pokyny.pdf", "application/pdf"),
            Upload([4, 5, 6, 7], "mapa.png", "image/png"),
        };

        var attachments = await BulkEmailAttachments.ToEmailAttachmentsAsync(uploads, CancellationToken.None);

        Assert.That(attachments, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(attachments![0].FileName, Is.EqualTo("pokyny.pdf"));
            Assert.That(attachments[0].ContentType, Is.EqualTo("application/pdf"));
            Assert.That(attachments[0].Base64Content, Is.EqualTo("AQID"));
            Assert.That(attachments[1].FileName, Is.EqualTo("mapa.png"));
            Assert.That(attachments[1].ContentType, Is.EqualTo("image/png"));
            Assert.That(attachments[1].Base64Content, Is.EqualTo(Convert.ToBase64String(new byte[] { 4, 5, 6, 7 })));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task ToEmailAttachmentsAsync_MissingContentType_FallsBackToOctetStream(string? contentType)
    {
        var attachments = await BulkEmailAttachments.ToEmailAttachmentsAsync(
            [Upload([1], "soubor", contentType)], CancellationToken.None);

        Assert.That(attachments!.Single().ContentType, Is.EqualTo("application/octet-stream"));
    }

    [Test]
    public async Task ToEmailAttachmentsAsync_DisposesEveryOpenedStream()
    {
        var opened = new List<Stream>();
        var uploads = new List<AttachmentUpload>
        {
            Upload([1], "a.pdf", "application/pdf", opened.Add),
            Upload([2], "b.pdf", "application/pdf", opened.Add),
        };

        await BulkEmailAttachments.ToEmailAttachmentsAsync(uploads, CancellationToken.None);

        Assert.That(opened, Has.Count.EqualTo(2));
        Assert.That(opened.Select(s => s.CanRead), Is.All.False, "a disposed MemoryStream cannot be read");
    }
}
