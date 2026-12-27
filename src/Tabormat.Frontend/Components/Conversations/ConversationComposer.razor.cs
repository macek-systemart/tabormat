using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Tabormat.Frontend.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Components.Conversations;

public partial class ConversationComposer
{
    [Parameter, EditorRequired] public Guid ApplicationId { get; set; }
    [Parameter] public ConversationDraftResponse? Draft { get; set; }
    [Parameter] public int LastSequence { get; set; }
    [Parameter] public bool HasNewer { get; set; }
    [Parameter] public EventCallback OnSent { get; set; }
    [Parameter] public EventCallback OnConflict { get; set; }

    private const int DemoLimit = 2 * 1024 * 1024;
    private static readonly string[] DemoTypes = ["pdf", "jpg", "jpeg", "png"];
    private readonly CancellationTokenSource _stop = new();
    private readonly List<BufferedFile> _attachments = [];
    private ElementReference _editor;
    private string _body = string.Empty;
    private Guid? _draftVersion;
    private Guid? _clientMessageId;
    private int _picker;
    private bool _demo;
    private bool _showDraft;
    private bool _ready;
    private bool _reading;
    private bool _sending;
    private bool _conflict;
    private string? _error;

    private bool Busy => !_ready || _reading || _sending;
    private bool DraftOutdated => _draftVersion.HasValue && (_conflict || Draft?.Version != _draftVersion || Draft?.LastSequence != LastSequence);
    private bool CanSend => !Busy && !DraftOutdated && !HasNewer && _body.Length <= ConversationLimits.BodyLength
        && (!string.IsNullOrWhiteSpace(_body) || _attachments.Count > 0);
    private string[] Extensions => _demo ? DemoTypes : CustomFieldFileDefaults.AllowedFileTypes;
    private string Accept => string.Join(',', Extensions.Select(extension => $".{extension}"));

    protected override async Task OnInitializedAsync()
    {
        var features = await Features.GetAsync();
        _demo = features.Demo is not null;
        _showDraft = !_demo && features.McpAvailable;
        _ready = true;
    }

    private async Task UseDraft()
    {
        if (Busy || !_showDraft || Draft is null || Draft.LastSequence != LastSequence || _body.Length > 0) return;
        _body = Draft.Body;
        _draftVersion = Draft.Version;
        Edited();
        await _editor.FocusAsync();
    }

    private async Task DiscardDraft()
    {
        _body = string.Empty;
        _draftVersion = null;
        _conflict = false;
        Edited();
        await _editor.FocusAsync();
    }

    // A retry keeps the original id until the user actually changes the payload. Editing an AI reply keeps its version.
    private void Edited()
    {
        _clientMessageId = null;
        _error = null;
    }

    private void Remove(BufferedFile file)
    {
        _attachments.Remove(file);
        Edited();
    }

    private async Task PickFilesAsync(InputFileChangeEventArgs args)
    {
        if (Busy) return;
        _reading = true;
        try
        {
            if (args.FileCount + _attachments.Count > ConversationLimits.MaxAttachments)
            {
                _error = "Ke zprávě můžete přiložit nejvýše 5 souborů.";
                return;
            }
            var files = args.GetMultipleFiles(ConversationLimits.MaxAttachments);
            if (files.Any(f => f.Size == 0 || !Extensions.Contains(Path.GetExtension(f.Name).TrimStart('.'), StringComparer.OrdinalIgnoreCase)
                || (_demo && f.Size > DemoLimit)))
            {
                _error = _demo ? "V ukázce lze přiložit jen PDF, JPEG nebo PNG do 2 MB."
                    : $"Soubor nesmí být prázdný. Podporované přípony: {string.Join(", ", Extensions)}.";
                return;
            }
            var remaining = ConversationLimits.MaxTotalBytes - _attachments.Sum(f => f.Data.Length);
            if (files.Sum(file => file.Size) > remaining)
            {
                _error = "Přílohy dohromady nesmí překročit 8 MB.";
                return;
            }

            // InputFile invalidates earlier selections on each change. Keep the bounded bytes for adding files and retrying.
            var token = _stop.Token;
            var buffered = new List<BufferedFile>();
            foreach (var file in files)
            {
                await using var stream = file.OpenReadStream(_demo ? Math.Min(remaining, DemoLimit) : remaining, token);
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, token);
                remaining -= (int)buffer.Length;
                buffered.Add(new(buffer.ToArray(), file.Name, file.ContentType));
            }
            _attachments.AddRange(buffered);
            Edited();
        }
        catch (Exception)
        {
            _error = "Soubor se nepodařilo načíst. Vyberte ho znovu.";
        }
        finally
        {
            _reading = false;
            _picker++;
        }
    }

    // NSwag sends IFormFileCollection as text fields. Multipart file parts keep the original filenames.
    private MultipartFormDataContent Content()
    {
        _clientMessageId ??= Guid.NewGuid();
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(_clientMessageId.Value.ToString()), "ClientMessageId");
        content.Add(new StringContent(_body), "Body");
        if (_draftVersion.HasValue) content.Add(new StringContent(_draftVersion.Value.ToString()), "DraftVersion");
        foreach (var file in _attachments)
        {
            var part = new ByteArrayContent(file.Data);
            part.Headers.ContentType = MediaTypeHeaderValue.TryParse(file.ContentType, out var type) ? type : new("application/octet-stream");
            content.Add(part, "attachments", file.FileName);
        }
        return content;
    }

    private async Task SendAsync()
    {
        if (!CanSend) return;
        _sending = true;
        _error = null;
        var token = _stop.Token;
        try
        {
            using var content = Content();
            using var result = await Http.PostAsync($"api/applications/{ApplicationId}/conversation/messages", content, token);
            if (!result.IsSuccessStatusCode)
            {
                var text = await result.Content.ReadAsStringAsync(token);
                _error = ApiServerError.FromResponseBody(text) ?? (result.StatusCode switch
                {
                    HttpStatusCode.RequestEntityTooLarge => "Přílohy jsou příliš velké.",
                    HttpStatusCode.TooManyRequests => "Příliš mnoho zpráv. Zkuste to za chvíli.",
                    HttpStatusCode.Conflict => "Konverzace se mezitím změnila. Zprávu se nepodařilo odeslat.",
                    _ => "Zprávu se nepodařilo odeslat. Zkuste to znovu."
                });
                if (result.StatusCode == HttpStatusCode.Conflict)
                {
                    _conflict = _draftVersion.HasValue;
                    await OnConflict.InvokeAsync();
                }
                return;
            }
            if (await result.Content.ReadFromJsonAsync<ConversationMessageResponse>(token) is null || token.IsCancellationRequested)
            {
                _error = "Odeslání se nepodařilo ověřit. Zkuste to znovu.";
                return;
            }
        }
        catch (Exception)
        {
            _error = "Odeslání se nepodařilo ověřit. Zkuste to znovu.";
            return;
        }
        finally
        {
            _sending = false;
            if (_error is not null && !token.IsCancellationRequested)
                await JS.InvokeVoidAsync("Tabormat.focusIfLost", token, _editor);
        }

        _attachments.Clear();
        _body = string.Empty;
        _draftVersion = null;
        Edited();
        await _editor.FocusAsync();
        await OnSent.InvokeAsync();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
