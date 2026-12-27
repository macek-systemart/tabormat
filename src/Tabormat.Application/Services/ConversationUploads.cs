using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

public sealed record ConversationUpload(string Name, string ContentType, byte[] Content);

public static class ConversationUploads
{
    public static async Task<(List<ConversationUpload>? Files, string? Error)> ReadAsync(
        IReadOnlyList<AttachmentUpload>? attachments, CancellationToken cancellationToken)
    {
        if (attachments is null or { Count: 0 }) return ([], null);
        if (attachments.Count > ConversationLimits.MaxAttachments)
            return (null, "Ke zprávě lze přiložit nejvýše 5 souborů.");
        if (attachments.Any(f => f.Length <= 0))
            return (null, "Příloha nesmí být prázdná.");
        if (attachments.Any(f => f.Length > ConversationLimits.MaxTotalBytes) || attachments.Sum(f => f.Length) > ConversationLimits.MaxTotalBytes)
            return (null, "Přílohy jedné zprávy mohou mít dohromady nejvýše 8 MB.");

        List<ConversationUpload> files = [];
        foreach (var upload in attachments)
        {
            var name = InboundFileNames.Sanitize(upload.FileName, files.Count + 1, null);
            var extension = Path.GetExtension(name);
            if (!ApplicationFileTypes.IsAllowed(extension))
                return (null, "Tento typ přílohy není povolen.");

            // The declared lengths bound both allocation and reads. Never copy an unbounded stream, even with a small claimed size.
            await using var stream = upload.OpenReadStream();
            var bytes = new byte[(int)upload.Length];
            if (await stream.ReadAtLeastAsync(bytes, bytes.Length, false, cancellationToken) != bytes.Length ||
                await stream.ReadAsync(new byte[1], cancellationToken) != 0)
                return (null, "Velikost přílohy neodpovídá uvedené délce.");
            if (!ApplicationFileTypes.HasMatchingContent(extension, bytes))
                return (null, "Obsah přílohy neodpovídá její příponě.");
            files.Add(new(name, ApplicationFileTypes.ContentTypeOf(extension), bytes));
        }
        return (files, null);
    }
}
