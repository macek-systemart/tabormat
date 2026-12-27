using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Components.Conversations;

// Both application details key this component by application. Leaving the tab stops all requests.
public partial class ApplicationConversation
{
    [Parameter, EditorRequired] public Guid ApplicationId { get; set; }
    [Parameter] public bool Organizer { get; set; }
    [Parameter] public bool Owner { get; set; }
    [CascadingParameter(Name = "RefreshConversations")] private Action? RefreshCounts { get; set; }

    private const string SecondaryButton = "inline-flex items-center gap-2 min-h-11 rounded-lg bg-bg-card border border-border-input px-3 text-sm font-semibold text-text-primary hover:bg-primary/10 disabled:opacity-50";
    private readonly CancellationTokenSource _stop = new();
    private readonly List<ConversationMessageResponse> _messages = [];
    private ApplicationConversationResponse? _thread;
    private ElementReference _history;
    private int _request;
    private int? _firstUnread;
    private int _marked;
    private bool _hasOlder;
    private bool _loadingOlder;
    private bool _newBelow;
    private bool _reading;
    private bool _readFailed;
    private bool _checkRead;
    private bool _resolving;
    private Guid? _downloading;
    private string? _position;
    private string? _error;
    private bool _networkError;
    private string? _actionError;

    protected override Task OnInitializedAsync() => RefreshAsync();

    private Task RetryAsync() => RefreshAsync();

    private async Task RefreshAsync(bool sent = false)
    {
        if (_stop.IsCancellationRequested) return;
        var request = ++_request;
        var token = _stop.Token;
        try
        {
            var initial = _thread is null;
            int? after = initial ? null : _messages.LastOrDefault()?.Sequence ?? 0;
            var page = await ApiClient.GetApplicationConversationAsync(ApplicationId, afterSequence: after, cancellationToken: token);
            // Open at the first unread message even when it predates the newest page. Never mark a skipped page read.
            if (initial && page is { HasOlder: true, UnreadCount: > 0 } && page.Messages[0].Sequence > page.LastReadSequence + 1)
                page = await ApiClient.GetApplicationConversationAsync(ApplicationId, afterSequence: page.LastReadSequence, cancellationToken: token);
            if (token.IsCancellationRequested || request != _request) return;

            var follow = sent || (!initial && page.Messages.Count > 0 && await JS.InvokeAsync<bool>("Tabormat.conversation.atEnd", token, _history));
            if (token.IsCancellationRequested || request != _request) return;
            _error = null;
            if (initial)
            {
                _hasOlder = page.HasOlder;
                _position = "open";
            }
            else if (follow)
            {
                _position = "latest";
                _newBelow = false;
            }
            else if (page.Messages.Count > 0)
            {
                _newBelow = true;
            }
            if (Organizer && _newBelow && page.UnreadCount != _thread?.UnreadCount) RefreshCounts?.Invoke();
            _thread = page;
            _messages.AddRange(page.Messages);
            _marked = Math.Max(_marked, page.LastReadSequence);
            if (page.UnreadCount > 0)
                _firstUnread ??= page.Messages.FirstOrDefault(m => m.Sequence > _marked && !m.IsMine)?.Sequence;
            _checkRead = true;
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || request != _request) return;
            if (ex is ApiException { StatusCode: 403 or 404 })
            {
                _thread = null;
                _messages.Clear();
            }
            (_error, _networkError) = ApiServerError.Describe(ex, "Nepodařilo se načíst zprávy.");
        }
    }

    private async Task LoadOlderAsync()
    {
        if (_loadingOlder || !_hasOlder) return;
        _loadingOlder = true;
        _actionError = null;
        var token = _stop.Token;
        try
        {
            var page = await ApiClient.GetApplicationConversationAsync(ApplicationId, beforeSequence: _messages[0].Sequence, cancellationToken: token);
            if (token.IsCancellationRequested || _thread is null) return;
            await JS.InvokeVoidAsync("Tabormat.conversation.anchor", token, _history);
            _messages.InsertRange(0, page.Messages);
            _hasOlder = page.HasOlder;
            _position = "restore";
        }
        catch (Exception ex)
        {
            _actionError = ApiServerError.Describe(ex, "Starší zprávy se nepodařilo načíst.").Message;
        }
        finally { _loadingOlder = false; }
    }

    private void ShowLatest()
    {
        _newBelow = false;
        _position = "latest";
        _checkRead = true;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender) _ = PollAsync(_stop.Token);
        if (_thread is null || _stop.IsCancellationRequested) return;
        var token = _stop.Token;
        try
        {
            if (_position is { } position)
            {
                _position = null;
                await JS.InvokeVoidAsync("Tabormat.conversation.position", token, _history, position);
            }
            if (!_checkRead || _reading || _thread is null) return;
            _checkRead = false;
            if (_thread.UnreadCount == 0 && !_newBelow && !_readFailed) return;
            _reading = true;
            try
            {
                // Only acknowledge the last message actually displayed, not the server's head or the end of a hidden tab.
                var seen = await JS.InvokeAsync<int>("Tabormat.conversation.seen", token, _history);
                if (seen == 0 || _thread is null) return;
                if (_newBelow && seen == _thread.LastSequence)
                {
                    _newBelow = false;
                    StateHasChanged();
                }
                if (seen <= _marked) return;
                await ApiClient.MarkConversationReadAsync(ApplicationId, new() { Sequence = seen }, token);
                if (token.IsCancellationRequested) return;
                _marked = seen;
                if (Organizer) RefreshCounts?.Invoke();
                if (_readFailed)
                {
                    _readFailed = false;
                    StateHasChanged();
                }
            }
            finally { _reading = false; }
        }
        catch (Exception)
        {
            if (!_readFailed && !token.IsCancellationRequested)
            {
                _readFailed = true;
                StateHasChanged();
            }
        }
    }

    private async Task PollAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(4), Clock);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                await InvokeAsync(async () =>
                {
                    if (_thread is null || _loadingOlder || _resolving || !await JS.InvokeAsync<bool>("Tabormat.conversation.visible", token, _history)) return;
                    await RefreshAsync();
                    if (!token.IsCancellationRequested) StateHasChanged();
                });
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (JSDisconnectedException) { }
    }

    private async Task AfterSendAsync()
    {
        _actionError = null;
        await RefreshAsync(sent: true);
        if (Organizer && !_stop.IsCancellationRequested) RefreshCounts?.Invoke();
    }

    private async Task ResolveAsync()
    {
        if (_resolving || _newBelow || _thread is not { CanSend: true, HasNewer: false }) return;
        _resolving = true;
        _actionError = null;
        try
        {
            await ApiClient.ResolveConversationAsync(ApplicationId, new() { Sequence = _thread.LastSequence }, _stop.Token);
            if (!_stop.IsCancellationRequested) RefreshCounts?.Invoke();
        }
        catch (ApiException ex) when (ex.StatusCode == 409)
        {
            _actionError = "Přibyla nová zpráva. Před vyřízením si ji přečtěte.";
        }
        catch (Exception ex)
        {
            _actionError = ApiServerError.Describe(ex, "Konverzaci se nepodařilo vyřídit.").Message;
        }
        finally { _resolving = false; }
        await RefreshAsync();
    }

    private async Task DownloadAsync(Guid messageId, ConversationAttachmentResponse file)
    {
        if (_downloading is not null) return;
        _downloading = file.Id;
        _actionError = null;
        try
        {
            await Downloads.DownloadFileAsync($"api/applications/{ApplicationId}/conversation/messages/{messageId}/attachments/{file.Id}", file.FileName, _stop.Token);
        }
        catch (Exception ex)
        {
            _actionError = ApiServerError.MessageOr(ex, "Přílohu se nepodařilo stáhnout. Zkuste to znovu.");
        }
        finally { _downloading = null; }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
