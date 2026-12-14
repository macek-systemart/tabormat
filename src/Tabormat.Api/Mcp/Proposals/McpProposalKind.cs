using System.Text.Json;
using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;

namespace Tabormat.Api.Mcp.Proposals;

/// <summary>
/// One field of a proposal an assistant may set: the name in the request of the REST call, the label the user reads and whether the value is HTML. A <b>selector</b> says which of several
/// things of the target the proposal is about (the question of an event, the template of an event): it is part of the proposal but not a change, so the user is not shown it as one. A <b>count</b>
/// field is a list whose items mean nothing to the user (ids), so he is shown how many there are. A field that <b>has variables</b> is a text with <c>{{variables}}</c> of <see cref="Tabormat.Shared.ReplyVariables"/>
/// that the application fills in for each recipient: a name that is none of them stays as it was written, so the user is warned of it (D-126). An HTML field whose <b>mode</b> is another field of the
/// request (<c>HtmlModeField</c>: a template is either a page or a plain text) is HTML only when that field is true once the proposal is laid over the present state: the card shows, and the guard
/// judges, the text as the recipient reads it in that mode, not as a page that a sanitizer has cut (C1 of the independent review of W7). <b>ValueLabels</b> say how a fixed choice is shown to the user
/// (<c>Training</c> is "Soustředění" in the form), so the card reads like the form does. A field that <b>is text</b> (or HTML) is a free text people read (a name, a description, a page, the options
/// of a question): the only kind of value the automatic use of proposals sets without a person (that setting lifts the rule of the texts, D-120; docs/DECISIONS.md, „Návrhy AI použít automaticky“). Money, numbers, dates, switches and
/// fixed choices are not text and keep the click of a person (D-121), so a new field is not set automatically until it is marked.
/// </summary>
public sealed record McpProposalField(string Name, string Label, bool IsHtml = false, bool IsSelector = false, bool IsCount = false, bool HasVariables = false, string? HtmlModeField = null,
    IReadOnlyDictionary<string, string>? ValueLabels = null, bool IsText = false)
{
    /// <summary>Whether the automatic use of proposals may set this field: a text or HTML (see the record).</summary>
    public bool IsAutoApplicable => IsText || IsHtml;
}

/// <summary>The present state of the target of a proposal: the values of the request the REST call would take, and the name of the target in the words of the user.</summary>
public sealed record McpProposalState(JsonObject Values, string? TargetName);

/// <summary>
/// One kind of proposal of an AI assistant (D-123): what it can set, how the present state of its target is read and how a change is made. A kind makes the change only through the
/// service the REST call uses, with the user that clicked "Použít", so the proposal has no way around the authorization, the validation or the cleaning of the application.
/// </summary>
public interface IMcpProposalKind
{
    /// <summary>The code of the kind, stored with the proposal (<c>camp_parent_info</c>).</summary>
    string Kind { get; }

    /// <summary>The kind in the words of the user.</summary>
    string Title { get; }

    /// <summary>What the proposal is about (<c>Camp</c>, <c>Invoice</c>, <c>Organizer</c>); null for a kind that creates a thing.</summary>
    string? TargetType { get; }

    /// <summary>The fields a proposal of this kind may set; a field outside the list is refused.</summary>
    IReadOnlyList<McpProposalField> Fields { get; }

    /// <summary>True for a kind that makes a new thing: there is no present value to compare with, so the user is shown no "before".</summary>
    bool Creates { get; }

    /// <summary>
    /// The present state of the target for <paramref name="caller"/> (the ownership is checked here or by the service this reads from: a target of another user is a 404), or an error.
    /// <paramref name="delta"/> is what the proposal sets; a kind reads its selectors from it (which question of the event), nothing else.
    /// </summary>
    Task<(McpProposalState? State, string? Error, int StatusCode)> LoadAsync(Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken);

    /// <summary>The error of the values a proposal would set once laid over the present state (the same validation the REST call has), or null.</summary>
    string? Validate(JsonObject merged);

    /// <summary>Makes the change the values describe, as <paramref name="caller"/> through the service of the REST call; the id of what was created, or an error.</summary>
    Task<(Guid? CreatedId, string? Error, int StatusCode)> ApplyAsync(Guid? targetId, JsonObject merged, Caller caller, CancellationToken cancellationToken);

    /// <summary>The page of the application (a path of the front end) where the target or the result is.</summary>
    string? LinkOf(Guid? targetId, Guid? createdId);

    /// <summary>
    /// Why the click "Použít" of the generic list does not make this proposal, or null for a kind it does. It is asked before anything is read or claimed, so a refused click leaves the proposal
    /// exactly as it was (the draft of a message is sent by a person from its own form, D-126).
    /// </summary>
    string? ApplyRefusal => null;

    /// <summary>
    /// Whether a proposal of this kind may be used at once when the owner of the instance turned on the automatic use of proposals: never for money, invoices, the
    /// drafts of messages, a new event, the date of a document, the profile of the organization or what the application asks parents (its questions and required documents; a person
    /// decides those), so a kind that the click of the list does not make is not made automatically either. Of a kind that may, only its text fields are set automatically (<see cref="McpProposalField.IsAutoApplicable"/>).
    /// </summary>
    bool AutoApplicable => ApplyRefusal is null;

    /// <summary>For a kind that is the draft of a message: how many recipients the proposal reaches now (read as <paramref name="caller"/>), so the user sees it before he sends; null for the other kinds.</summary>
    Task<int?> RecipientCountAsync(Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken) => Task.FromResult<int?>(null);
}

/// <summary>
/// A kind built on the request of a REST call: the present state is that request filled in with the values of the target, a proposal lays its fields over it, and what comes out is
/// validated and passed to the same service. A kind then has only to say how to read the target and which service to call.
/// </summary>
public abstract class McpProposalKind<TRequest> : IMcpProposalKind where TRequest : class
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public abstract string Kind { get; }

    public abstract string Title { get; }

    public abstract string? TargetType { get; }

    public abstract IReadOnlyList<McpProposalField> Fields { get; }

    public virtual bool Creates => false;

    /// <summary>The request the REST call would take if nothing changed, and the name of the target; or an error (404 for a target of another user).</summary>
    protected abstract Task<(TRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken);

    /// <summary>Calls the service of the REST call with the request.</summary>
    protected abstract Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(Guid? targetId, TRequest request, Caller caller, CancellationToken cancellationToken);

    public abstract string? LinkOf(Guid? targetId, Guid? createdId);

    /// <summary>
    /// Declared here, as <see cref="RecipientCountAsync"/> is, because the service holds its kinds as <see cref="IMcpProposalKind"/>: a member that a kind only declares on its own class is not the one of the
    /// interface, so the default of the interface would answer and the refusal would never be asked.
    /// </summary>
    public virtual string? ApplyRefusal => null;

    /// <summary>Declared here for the same reason as <see cref="ApplyRefusal"/>: a kind that overrides it must be the one the service asks.</summary>
    public virtual bool AutoApplicable => ApplyRefusal is null;

    public virtual Task<int?> RecipientCountAsync(Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken) => Task.FromResult<int?>(null);

    /// <summary>
    /// For a kind whose proposal is a draft of its own (the options of a question as their labels): the request of the REST call the draft becomes at the click,
    /// or the error that keeps it from becoming one. It is validated with the draft as soon as the proposal is made, so a value the REST call refuses (an empty
    /// option, one longer than the REST call takes) is refused to the assistant at once instead of failing at "Použít". Null for a kind whose request is the one
    /// of the REST call.
    /// </summary>
    protected virtual (object? Request, string? Error) RestRequestOf(TRequest draft) => (null, null);

    public async Task<(McpProposalState? State, string? Error, int StatusCode)> LoadAsync(Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (request, name, error, status) = await ReadAsync(targetId, delta, caller, cancellationToken);
        if (request is null)
        {
            return (null, error, status);
        }

        return (new McpProposalState(JsonSerializer.SerializeToNode(request, Json)!.AsObject(), name), null, 200);
    }

    public string? Validate(JsonObject merged)
    {
        var (request, error) = Read(merged);
        return request is null ? error ?? UnexpectedShapeText : ValidateRequest(request);
    }

    public async Task<(Guid? CreatedId, string? Error, int StatusCode)> ApplyAsync(Guid? targetId, JsonObject merged, Caller caller, CancellationToken cancellationToken)
    {
        var (request, error) = Read(merged);
        if (request is null)
        {
            return (null, error ?? UnexpectedShapeText, 400);
        }

        if (ValidateRequest(request) is { } invalid)
        {
            return (null, invalid, 400);
        }

        return await WriteAsync(targetId, request, caller, cancellationToken);
    }

    private const string UnexpectedShapeText = "Hodnoty návrhu nemají očekávaný tvar.";

    /// <summary>The validation of the draft and of the request of the REST call it becomes (<see cref="RestRequestOf"/>), the same at the proposal and at the click.</summary>
    private string? ValidateRequest(TRequest request)
    {
        if (McpInputValidator.Validate(request) is { } invalid)
        {
            return invalid;
        }

        var (rest, restError) = RestRequestOf(request);
        return restError ?? McpInputValidator.Validate(rest);
    }

    private static (TRequest? Request, string? Error) Read(JsonObject merged)
    {
        try
        {
            return (merged.Deserialize<TRequest>(Json), null);
        }
        catch (JsonException)
        {
            return (null, UnexpectedShapeText);
        }
    }
}
