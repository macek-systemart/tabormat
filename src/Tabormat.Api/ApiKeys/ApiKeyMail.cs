using System.Security.Claims;
using Tabormat.Api.Mcp;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.ApiKeys;

/// <summary>
/// A received e-mail for a key without the sensitive data. It does not get the HTML of the message (<see cref="SensitiveDataAttribute"/>), so of a message that has nothing else it reads the text of the HTML,
/// like the AI assistant. Every endpoint that returns the body of a received e-mail passes its answer through here.
/// </summary>
internal static class ApiKeyMail
{
    public static InboxMessageDetailResponse ForCaller(this InboxMessageDetailResponse message, ClaimsPrincipal caller)
    {
        if (ApiKeyAuth.HidesSensitiveData(caller))
        {
            message.TextBody = TextOf(message.TextBody, message.SafeHtml) ?? string.Empty;
        }

        return message;
    }

    public static MailThreadResponse ForCaller(this MailThreadResponse thread, ClaimsPrincipal caller)
    {
        if (ApiKeyAuth.HidesSensitiveData(caller))
        {
            foreach (var message in thread.Messages.Items)
            {
                message.TextBody = TextOf(message.TextBody, message.SafeHtml);
            }
        }

        return thread;
    }

    private static string? TextOf(string? text, string? html) =>
        string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(html) ? McpUntrusted.HtmlToText(html) : text;
}
