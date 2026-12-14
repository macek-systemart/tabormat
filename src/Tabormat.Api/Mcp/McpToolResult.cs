using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The results of the MCP tools (D-108). A tool of Tabormat is a thin layer over the services of the application, and a service answers
/// <c>(result, error, statusCode)</c> with an <c>error</c> written in Czech for the person (the same text the REST API sends in <c>{ "error": … }</c>). MCP has
/// no status codes inside a call: a call that failed is a result with <c>isError</c> set, and the text in it is what the model reads and tells the user. This
/// is the one place that turns a service result into that, so no tool throws an exception for an expected failure (the SDK would put an English
/// "An error occurred invoking …" in front of the message, or hide it) and every failure speaks Czech.
/// </summary>
public static class McpToolResult
{
    public const string NoUserText = "Připojení nemá přiřazeného uživatele.";
    public const string NotFoundText = "Požadovaná položka neexistuje nebo k ní nemáte přístup.";
    public const string ForbiddenText = "K této akci nemáte oprávnění.";
    public const string ConflictText = "Akci nelze provést kvůli aktuálnímu stavu dat.";
    public const string FailedText = "Akci se nepodařilo provést.";
    public const string NoOrganizerText = "Uživatel nemá vyplněný profil pořadatele.";

    /// <summary>
    /// The options every successful result is serialized with (D-114): those of the SDK plus the converter that cleans every string (<see cref="McpText.Clean"/>).
    /// A string that is an identifier opts out with <see cref="McpVerbatimAttribute"/>; ids, dates, numbers and enums are other types and never meet it.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var verbatim = new McpVerbatimStringConverter();
        var options = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);
        options.Converters.Insert(0, new McpCleanStringConverter());
        options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(typeInfo =>
        {
            foreach (var property in typeInfo.Properties)
            {
                if (property.PropertyType == typeof(string) && property.AttributeProvider?.IsDefined(typeof(McpVerbatimAttribute), inherit: true) == true)
                {
                    property.CustomConverter = verbatim;
                }
            }
        });
        return options;
    }

    /// <summary>
    /// A successful call: the value as structured content (what the output schema of the tool describes) and the same JSON as text for clients that read only text.
    /// Every string of the value is cleaned on the way (<see cref="McpText"/>): the one place, so no tool can forget it.
    /// </summary>
    public static CallToolResult Ok<T>(T value)
    {
        var element = JsonSerializer.SerializeToElement(value, Options);
        return new CallToolResult { StructuredContent = element, Content = [new TextContentBlock { Text = element.GetRawText() }] };
    }

    /// <summary>A failed call with a text for the model: <c>isError</c>, no structured content.</summary>
    public static CallToolResult Error(string text) => new() { IsError = true, Content = [new TextContentBlock { Text = text }] };

    /// <summary>
    /// A failed call from the answer of a service: its own <paramref name="error"/> when it wrote one (it is for the person), otherwise a Czech text for the
    /// status code (<c>404</c> not found or not yours, <c>401</c> and <c>403</c> not allowed, <c>409</c> state conflict, anything else a plain failure). Never
    /// an exception text or a detail the service did not choose to say.
    /// </summary>
    public static CallToolResult Failure(string? error, int statusCode)
    {
        McpAudit.Status(statusCode);
        return Error(!string.IsNullOrWhiteSpace(error)
        ? error
        : statusCode switch
        {
            StatusCodes.Status404NotFound => NotFoundText,
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => ForbiddenText,
            StatusCodes.Status409Conflict => ConflictText,
            _ => FailedText,
        });
    }

    /// <summary>
    /// A failed call for something addressed by an id (D-113): a <c>404</c> and a <c>403</c> are told in the same words, whatever the service said, so a model
    /// (or whoever steers it) cannot tell an item that does not exist from one that belongs to somebody else: the text of the service differs between the two
    /// ("Přihláška nenalezena." and "Přístup odepřen."), and that difference would be a way to probe for ids. Everything else is <see cref="Failure"/>.
    /// </summary>
    public static CallToolResult Lookup(string? error, int statusCode)
    {
        if (statusCode is not (StatusCodes.Status404NotFound or StatusCodes.Status403Forbidden))
        {
            return Failure(error, statusCode);
        }

        McpAudit.Status(statusCode);
        return Error(NotFoundText);
    }

    /// <summary>
    /// The tool result of the answer of a service, <c>(response, error, statusCode)</c>: the response through <paramref name="project"/> (the projection that
    /// leaves out what an AI client must not read) when there is one, otherwise <see cref="Lookup"/>.
    /// </summary>
    public static CallToolResult From<T, TOut>((T? Response, string? Error, int StatusCode) answer, Func<T, TOut> project) where T : class =>
        answer.Response is { } response ? Ok(project(response)) : Lookup(answer.Error, answer.StatusCode);
}
