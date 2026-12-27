using System.Reflection;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Application;

public class ConversationUploadsTests
{
    private static AttachmentUpload Upload(string name, byte[] bytes, long? length = null) =>
        new(name, "text/html", length ?? bytes.Length, () => new MemoryStream(bytes));

    [Test]
    public async Task KeepsOnlySafeNamesAndServerTypes()
    {
        var bytes = "%PDF-1.4 example"u8.ToArray();
        var (files, error) = await ConversationUploads.ReadAsync([Upload("../folder\\file\u202e\r\n.pdf", bytes)], default);
        Assert.That(error, Is.Null);
        var file = files!.Single();
        Assert.That(file.Name, Is.EqualTo("file.pdf"));
        Assert.That(file.ContentType, Is.EqualTo("application/pdf"));
        Assert.That(file.Content, Is.EqualTo(bytes));
    }

    [Test]
    public async Task RefusesOverBudgetBeforeOpeningAnyStream()
    {
        static AttachmentUpload File(long length) => new("a.txt", null, length, () => throw new AssertionException("Stream opened"));
        foreach (var uploads in new[]
        {
            new[] { File(0) }, new[] { File(long.MaxValue), File(long.MaxValue) },
            new[] { File(ConversationLimits.MaxTotalBytes), File(1) }, Enumerable.Repeat(File(1), ConversationLimits.MaxAttachments + 1).ToArray()
        })
        {
            var (files, error) = await ConversationUploads.ReadAsync(uploads, default);
            Assert.That(files, Is.Null);
            Assert.That(error, Is.Not.Empty);
        }
    }

    [TestCase("a.pdf", 4)]
    [TestCase("a.svg", 4)]
    [TestCase("a.txt", 3)]
    [TestCase("a.txt", 5)]
    public async Task RefusesSpoofedTypeOrLengthEvenAfterAValidFile(string name, long length)
    {
        var valid = Upload("a.txt", "text"u8.ToArray());
        var invalid = Upload(name, "text"u8.ToArray(), length);
        var (files, error) = await ConversationUploads.ReadAsync([valid, invalid], default);
        Assert.That(files, Is.Null);
        Assert.That(error, Is.Not.Empty);
    }

    [TestCase(typeof(ConversationMessageResponse), nameof(ConversationMessageResponse.Body))]
    [TestCase(typeof(ConversationDraftResponse), nameof(ConversationDraftResponse.Body))]
    [TestCase(typeof(ConversationAttachmentResponse), nameof(ConversationAttachmentResponse.FileName))]
    [TestCase(typeof(ApplicationConversationResponse), nameof(ApplicationConversationResponse.Draft))]
    [TestCase(typeof(ConversationQueueItemResponse), nameof(ConversationQueueItemResponse.ChildName))]
    public void PrivateFieldsAreMarkedSensitive(Type type, string field) =>
        Assert.That(type.GetProperty(field)!.GetCustomAttribute<SensitiveDataAttribute>(), Is.Not.Null);
}
