using System.Text;
using Tabormat.Application.Services.InboundMail;

namespace Tabormat.Tests.TestDoubles;

/// <summary>Raw inbound messages for the tests of the processing of the inbound mail (E2c) and the limits they are read with.</summary>
public static class InboundMailTestData
{
    public static readonly InboundMailLimits Limits = new(
        MaxParts: 500, MaxDepth: 20, MaxHeaders: 5_000, MaxHeaderLength: 65_536, MaxTextChars: 500_000, MaxHtmlChars: 1_000_000);

    /// <summary>The lines joined with CRLF, ending with a line break, as the bytes of a message downloaded from a mailbox.</summary>
    public static byte[] Eml(params string[] lines) => Encoding.UTF8.GetBytes(string.Join("\r\n", lines) + "\r\n");

    /// <summary>Bytes as they are: for the messages in a charset that is not UTF-8 (the lines are Latin-1 text, so every character is one byte).</summary>
    public static byte[] Latin1(params string[] lines) => Encoding.Latin1.GetBytes(string.Join("\r\n", lines) + "\r\n");

    /// <summary>A short message of a person, with the headers a mail client writes.</summary>
    public static byte[] Simple(
        string body = "Dobrý den, ptám se na tábor.",
        string subject = "Dotaz",
        string from = "Jana Nováková <jana@example.test>",
        string to = "kancelar@example.test",
        string messageId = "<simple-1@mail.example.test>",
        params string[] extraHeaders) =>
        Eml(
            [
                $"From: {from}",
                $"To: {to}",
                $"Subject: {subject}",
                "Date: Wed, 02 Dec 2026 10:00:00 +0100",
                $"Message-ID: {messageId}",
                .. extraHeaders,
                "MIME-Version: 1.0",
                "Content-Type: text/plain; charset=utf-8",
                "Content-Transfer-Encoding: 8bit",
                "",
                body,
            ]);

    /// <summary>A multipart message whose parts are the given entities, each as the lines of one part (headers, an empty line, the content).</summary>
    public static byte[] Multipart(string subtype, string[][] parts, params string[] extraHeaders)
    {
        const string boundary = "=_boundary_1";
        var lines = new List<string>
        {
            "From: Jana Nováková <jana@example.test>",
            "To: kancelar@example.test",
            "Subject: S přílohou",
            "Date: Wed, 02 Dec 2026 10:00:00 +0100",
            "Message-ID: <multi-1@mail.example.test>",
        };
        lines.AddRange(extraHeaders);
        lines.Add("MIME-Version: 1.0");
        lines.Add($"Content-Type: multipart/{subtype}; boundary=\"{boundary}\"");
        lines.Add(string.Empty);
        foreach (var part in parts)
        {
            lines.Add($"--{boundary}");
            lines.AddRange(part);
        }

        lines.Add($"--{boundary}--");
        return Eml([.. lines]);
    }

    /// <summary>The lines of a text part.</summary>
    public static string[] TextPart(string type, string text, string charset = "utf-8") =>
    [
        $"Content-Type: text/{type}; charset={charset}",
        "Content-Transfer-Encoding: 8bit",
        string.Empty,
        text,
    ];

    /// <summary>The lines of a base64 part with the given content.</summary>
    public static string[] FilePart(string contentType, string fileName, byte[] content, string disposition = "attachment", string? contentId = null)
    {
        var lines = new List<string>
        {
            $"Content-Type: {contentType}; name=\"{fileName}\"",
            "Content-Transfer-Encoding: base64",
            $"Content-Disposition: {disposition}; filename=\"{fileName}\"",
        };
        if (contentId is not null)
        {
            lines.Add($"Content-ID: <{contentId}>");
        }

        lines.Add(string.Empty);
        lines.Add(Convert.ToBase64String(content, Base64FormattingOptions.InsertLineBreaks).Replace("\r\n", "\n").Replace("\n", "\r\n"));
        return [.. lines];
    }
}
