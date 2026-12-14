using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>
/// A quick reply of the organizer (D-125). <c>Name</c> and <c>Body</c> are what the organizer or an assistant typed; <c>WrittenByAiAssistant</c> says an assistant wrote or last changed the text;
/// <c>Warnings</c> are what the same text would be warned of in a draft (a bank account or an address that is not the organizer's): tell the organizer, who reads it only as he inserts it.
/// </summary>
public sealed record ReplySnippetView(Guid Id, string Name, string Body, bool WrittenByAiAssistant, IReadOnlyList<string> UnknownVariables, IReadOnlyList<ReplySnippetWarningView> Warnings, DateTime UpdatedAt);

/// <summary>One warning about the text of a quick reply: <c>Code</c> is stable (foreign_account, foreign_link, ...), <c>Message</c> is what the organizer is told, in Czech.</summary>
public sealed record ReplySnippetWarningView(string Code, string Message);

/// <summary>The quick replies of the organizer in the order he keeps them, the variables a text may use, and how many he may keep.</summary>
public sealed record ReplySnippetList(IReadOnlyList<ReplySnippetView> Snippets, IReadOnlyList<string> Variables, int MaxCount);

/// <summary>
/// The tools with which an organizer's assistant keeps his quick replies (D-125): plain texts with variables that the organizer inserts into an answer from the mailbox, a bulk e-mail or a draft.
/// An assistant may write them directly (unlike the texts of an event): a quick reply reaches a parent only when a person inserts it into a message and sends it, and the list and the insertion mark
/// a text an assistant wrote ("vytvořil AI asistent"). Organizers only; the administrator never touches the replies of an organizer.
/// </summary>
[McpServerToolType]
public sealed class ReplySnippetTools(IReplySnippetService snippets, IMcpAuditService audit, McpToolHost host, ReplySnippetWarnings warnings)
{
    private const string VariablesSentence = "The text may use the variables {{childName}}, {{guardianName}}, {{campName}}, {{campTerm}}, {{missingItems}} (the list of what the application still lacks) and {{applicationUrl}}; "
        + "they are filled in for the application when the organizer inserts the reply. A name in double braces that is none of these stays as it is.";

    private static ReplySnippetView ViewOf(ReplySnippetResponse snippet) =>
        new(snippet.Id, snippet.Name, snippet.Body, snippet.AiClientName is not null, [.. snippet.UnknownVariables], [.. snippet.Warnings.Select(w => new ReplySnippetWarningView(w.Code, w.Message))], snippet.UpdatedAt);

    /// <summary>
    /// A reply is only saved here, and the organizer reads it when he inserts it, so the soft guard judges nothing but the birth number. A character he cannot see is another matter: he would send
    /// what the text hides (a mark that reverses the direction of what follows, a zero-width character inside a word) without ever having read it, so such a text is refused, as it is in a text
    /// that goes out at once (<see cref="McpOutboundTextGuard.HiddenCharacterText"/>).
    /// </summary>
    private static CallToolResult? RefuseHiddenCharacter(string? name, string? body)
    {
        if (McpOutboundTextGuard.HiddenRunesOf(name).Count == 0 && McpOutboundTextGuard.HiddenRunesOf(body).Count == 0)
        {
            return null;
        }

        McpAudit.Refused(McpAuditReasons.HiddenCharacter, StatusCodes.Status400BadRequest);
        return McpToolResult.Error(McpOutboundTextGuard.HiddenCharacterText);
    }

    [McpServerTool(Name = "list_reply_snippets", Title = "Rychlé odpovědi", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ReplySnippetList))]
    [Description("Lists the quick replies of the organizer in the order he keeps them: a name and a plain text with variables, and whether an assistant wrote it. " + VariablesSentence
        + " A quick reply never reaches a parent by itself: the organizer inserts it into a message and sends it." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListReplySnippets(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            var answer = await snippets.ListAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken);
            if (answer.Response is { } listed)
            {
                await warnings.FillAsync(listed.Items, organizerId, caller.UserId, caller.IsAdmin, cancellationToken);
            }

            return McpToolResult.From(answer, list => new ReplySnippetList([.. list.Items.Select(ViewOf)], ReplyVariables.Names, list.MaxCount));
        }, cancellationToken);

    [McpServerTool(Name = "create_reply_snippet", Title = "Přidat rychlou odpověď", ReadOnly = false, Idempotent = false, Destructive = false, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ReplySnippetView))]
    [McpSoftTextGuard]
    [Description("Adds a quick reply at the end of the organizer's list: a name (up to 100 characters) and a plain text (up to 10000 characters, no signature: it is added when a message is sent). " + VariablesSentence
        + " The reply is marked in the app as written by an AI assistant. It never reaches a parent by itself: the organizer reads it and inserts it into a message he sends." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> CreateReplySnippet(
        ClaimsPrincipal user,
        [Description("The name of the reply in the list, 1 to 100 characters.")] string name,
        [Description("The text of the reply, 1 to 10000 characters, plain text with the variables.")] string body,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            McpAudit.Target("ReplySnippet", null);
            if (RefuseHiddenCharacter(name, body) is { } refused)
            {
                return refused;
            }

            var clientName = await audit.ClientNameAsync(caller.GrantId, cancellationToken);
            var answer = await snippets.CreateAsync(organizerId, caller.UserId, caller.IsAdmin, name ?? string.Empty, body ?? string.Empty, clientName, cancellationToken);
            if (answer.Response is { } created)
            {
                McpAudit.Target("ReplySnippet", created.Id);
                await warnings.FillAsync([created], organizerId, caller.UserId, caller.IsAdmin, cancellationToken);
            }

            return McpToolResult.From(answer, ViewOf);
        }, cancellationToken);

    [McpServerTool(Name = "update_reply_snippet", Title = "Upravit rychlou odpověď", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ReplySnippetView))]
    [McpSoftTextGuard]
    [Description("Changes the name, the text or both of a quick reply; send only what changes, what you leave out stays. It replaces what the organizer wrote, so ask him first when the reply is his. " + VariablesSentence
        + " The reply is then marked as written by an AI assistant. It never reaches a parent by itself." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> UpdateReplySnippet(
        ClaimsPrincipal user,
        [Description("Id of the quick reply (list_reply_snippets).")] Guid snippetId,
        [Description("The new name, 1 to 100 characters; leave it out to keep the name.")] string? name = null,
        [Description("The new text, 1 to 10000 characters; leave it out to keep the text.")] string? body = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            McpAudit.Target("ReplySnippet", snippetId);
            if (RefuseHiddenCharacter(name, body) is { } refused)
            {
                return refused;
            }

            var clientName = await audit.ClientNameAsync(caller.GrantId, cancellationToken);
            var answer = await snippets.UpdateAsync(organizerId, snippetId, caller.UserId, caller.IsAdmin, name, body, clientName, cancellationToken);
            if (answer.Response is { } updated)
            {
                await warnings.FillAsync([updated], organizerId, caller.UserId, caller.IsAdmin, cancellationToken);
            }

            return McpToolResult.From(answer, ViewOf);
        }, cancellationToken);

    [McpServerTool(Name = "delete_reply_snippet", Title = "Smazat rychlou odpověď", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false, UseStructuredContent = true,
        OutputSchemaType = typeof(ActionDone))]
    [Description("Deletes a quick reply of the organizer for good. This cannot be taken back: ask the organizer first.")]
    [Authorize(Policy = McpPolicies.Write)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> DeleteReplySnippet(
        ClaimsPrincipal user, [Description("Id of the quick reply (list_reply_snippets).")] Guid snippetId, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            McpAudit.Target("ReplySnippet", snippetId);
            var (deleted, error, statusCode) = await snippets.DeleteAsync(organizerId, snippetId, caller.UserId, caller.IsAdmin, cancellationToken);
            return deleted ? McpToolResult.Ok(new ActionDone("The quick reply was deleted.", snippetId)) : McpToolResult.Lookup(error, statusCode);
        }, cancellationToken);
}
