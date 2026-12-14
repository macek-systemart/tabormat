using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The calls of the quick replies of an organizer (D-125): the list answers <see cref="Items"/> and <see cref="Suggested"/> (or throws <see cref="ListException"/>), "create", "update", "delete" and
/// "reorder" change the list and record the request (or throw <see cref="SaveException"/>), "render" answers <see cref="Rendered"/> for the snippet and records the application it was asked for.
/// </summary>
public class FakeReplySnippetsApiClient : FakeTabormatApiClientBase
{
    public List<ReplySnippetResponse> Items { get; } = [];

    public List<SuggestedReplySnippetResponse> Suggested { get; } = [];

    public int MaxCount { get; set; } = 30;

    public Exception? ListException { get; set; }

    public Exception? SaveException { get; set; }

    public Exception? RenderException { get; set; }

    public int ListCalls { get; private set; }

    public List<SaveReplySnippetRequest> Created { get; } = [];

    public List<(Guid Id, SaveReplySnippetRequest Request)> Updated { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public List<List<Guid>> Reorders { get; } = [];

    /// <summary>Every render call: the snippet and the application (null when the picker asked for none).</summary>
    public List<(Guid SnippetId, Guid? ApplicationId)> Renders { get; } = [];

    /// <summary>What the server answers to a render; the default is the text of the snippet with its variables filled in by the test (<c>{{childName}}</c> becomes "Anička").</summary>
    public Func<ReplySnippetResponse, string> Rendered { get; set; } = snippet => snippet.Body.Replace("{{childName}}", "Anička", StringComparison.Ordinal);

    public static ReplySnippetResponse Snippet(string name = "Posudek přijat", string body = "Dobrý den, posudek dítěte {{childName}} jsme přijali.", string? ai = null, int sortOrder = 0) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Body = body,
        SortOrder = sortOrder,
        AiClientName = ai,
        UpdatedAt = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc),
    };

    public override Task<ReplySnippetListResponse> GetReplySnippetsAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        ListCalls++;
        return ListException is null
            ? Task.FromResult(new ReplySnippetListResponse { Items = [.. Items], Suggested = [.. Suggested], MaxCount = MaxCount })
            : Task.FromException<ReplySnippetListResponse>(ListException);
    }

    public override Task<ReplySnippetResponse> CreateReplySnippetAsync(Guid organizerId, SaveReplySnippetRequest body, CancellationToken cancellationToken = default)
    {
        if (SaveException is not null)
        {
            return Task.FromException<ReplySnippetResponse>(SaveException);
        }

        Created.Add(body);
        var created = Snippet(body.Name, body.Body, sortOrder: Items.Count);
        Items.Add(created);
        return Task.FromResult(created);
    }

    public override Task<ReplySnippetResponse> UpdateReplySnippetAsync(Guid organizerId, Guid snippetId, SaveReplySnippetRequest body, CancellationToken cancellationToken = default)
    {
        if (SaveException is not null)
        {
            return Task.FromException<ReplySnippetResponse>(SaveException);
        }

        Updated.Add((snippetId, body));
        var snippet = Items.First(s => s.Id == snippetId);
        snippet.Name = body.Name;
        snippet.Body = body.Body;
        snippet.AiClientName = null;
        return Task.FromResult(snippet);
    }

    public override Task DeleteReplySnippetAsync(Guid organizerId, Guid snippetId, CancellationToken cancellationToken = default)
    {
        if (SaveException is not null)
        {
            return Task.FromException(SaveException);
        }

        Deleted.Add(snippetId);
        Items.RemoveAll(s => s.Id == snippetId);
        return Task.CompletedTask;
    }

    public override Task<ReplySnippetListResponse> ReorderReplySnippetsAsync(Guid organizerId, ReorderReplySnippetsRequest body, CancellationToken cancellationToken = default)
    {
        if (SaveException is not null)
        {
            return Task.FromException<ReplySnippetListResponse>(SaveException);
        }

        Reorders.Add([.. body.Ids]);
        var ordered = body.Ids.Select(id => Items.First(s => s.Id == id)).ToList();
        Items.Clear();
        Items.AddRange(ordered);
        return Task.FromResult(new ReplySnippetListResponse { Items = [.. Items], Suggested = [.. Suggested], MaxCount = MaxCount });
    }

    public override Task<RenderedReplySnippetResponse> RenderReplySnippetAsync(Guid organizerId, Guid snippetId, RenderReplySnippetRequest body, CancellationToken cancellationToken = default)
    {
        Renders.Add((snippetId, body.ApplicationId));
        if (RenderException is not null)
        {
            return Task.FromException<RenderedReplySnippetResponse>(RenderException);
        }

        return Task.FromResult(new RenderedReplySnippetResponse { Text = Rendered(Items.First(s => s.Id == snippetId)) });
    }
}
