using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IInboxAttachmentReader"/>
public class InboxAttachmentReader : IInboxAttachmentReader
{
    public const string RawMissingError = "Soubor zprávy už není uložen.";
    public const string AttachmentMissingError = "Příloha ve zprávě nenalezena.";
    public const string UnreadableError = "Přílohu se nepodařilo přečíst.";

    private readonly IFileStorageService _files;
    private readonly IOptions<MailProcessingSettings> _processing;
    private readonly ILogger<InboxAttachmentReader> _logger;

    public InboxAttachmentReader(IFileStorageService files, IOptions<MailProcessingSettings> processing, ILogger<InboxAttachmentReader> logger)
    {
        _files = files;
        _processing = processing;
        _logger = logger;
    }

    public async Task<(byte[]? Content, string? Error, int StatusCode)> ReadAsync(
        InboundEmail email, InboundEmailAttachment attachment, CancellationToken cancellationToken = default)
    {
        // A stream, not the bytes of the file: a message of megabytes is not held in memory whole, and the parts are parsed in place and not copied
        // (the review of E3a found about four copies of the message held per download). The stream stays open while the part is decoded.
        var (raw, _, rawStatus) = await _files.OpenFileAsync(email.RawPath, cancellationToken);
        if (raw is null)
        {
            _logger.LogWarning("The raw file of inbound e-mail {EmailId} cannot be read (status {StatusCode})", email.Id, rawStatus);
            return (null, RawMissingError, 404);
        }

        await using (raw)
        {
            try
            {
                // The same reader and limits as the processor's: the part index of the attachment means the same part (D-096).
                var message = InboundMailReader.Read(raw, _processing.Value.Limits, cancellationToken);
                var part = InboundMimeParts.FindPart(message, attachment.PartIndex);
                if (part is null)
                {
                    _logger.LogWarning("Attachment {AttachmentId} of inbound e-mail {EmailId} is not in its raw message", attachment.Id, email.Id);
                    return (null, AttachmentMissingError, 404);
                }

                // Decoded twice, the first time only to count: the result is one array of the exact size, not a stream that doubles its way up and
                // is copied out at the end. The size is bounded by the raw message, which the download limits.
                var content = new byte[checked((int)InboundMimeParts.DecodedSize(part, cancellationToken))];
                using var output = new MemoryStream(content);
                InboundMimeParts.WriteDecodedTo(part, output, cancellationToken);
                return (content, null, 200);
            }
            catch (InboundMailRejectedException ex)
            {
                _logger.LogWarning("The raw message of inbound e-mail {EmailId} no longer reads ({Category})", email.Id, ex.Category);
                return (null, UnreadableError, 422);
            }
        }
    }
}
