using Serilog.Core;
using Serilog.Events;
using Tabormat.Api.Middleware;
using Tabormat.ServiceDefaults;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The id of an OAuth authorization request is a segment of the path of the consent endpoints and a secret while the request is open (D-108): the paths that
/// reach a log line, a span or an exception log carry a placeholder instead, and nothing else about the path changes.
/// </summary>
[TestFixture]
public class RequestPathRedactionTests
{
    private const string Id = "ci3xcKt16yuLqF8wfJ42B0__VLgVWOiR4rL29SHUOiM";

    [TestCase($"/api/oauth/requests/{Id}", "/api/oauth/requests/{redacted}")]
    [TestCase($"/api/oauth/requests/{Id}/approve", "/api/oauth/requests/{redacted}/approve")]
    [TestCase($"/api/oauth/requests/{Id}/deny", "/api/oauth/requests/{redacted}/deny")]
    [TestCase($"/API/OAuth/Requests/{Id}/approve", "/API/OAuth/Requests/{redacted}/approve", TestName = "CaseInsensitive")]
    [TestCase($"/api/oauth/requests/{Id}/", "/api/oauth/requests/{redacted}/", TestName = "TrailingSlash")]
    [TestCase("/api/oauth/requests/", "/api/oauth/requests/{redacted}", TestName = "NothingAfterThePrefix")]
    [TestCase("/api/oauth/requests/a/b/c", "/api/oauth/requests/{redacted}/b/c")]
    public void Redact_HidesTheIdOfTheRequest(string path, string expected) =>
        Assert.That(RequestPathRedaction.Redact(path), Is.EqualTo(expected));

    [TestCase($"/api/mcp/links/tmatl_{Id}", "/api/mcp/links/{redacted}")]
    [TestCase($"/API/MCP/Links/tmatl_{Id}", "/API/MCP/Links/{redacted}", TestName = "CaseInsensitive_Link")]
    [TestCase($"/API/MCP/LINKS/tmatl_{Id}", "/API/MCP/LINKS/{redacted}", TestName = "UpperCase_Link")]
    [TestCase("/api/mcp/links/", "/api/mcp/links/{redacted}", TestName = "NothingAfterThePrefix_Link")]
    public void Redact_HidesTheTokenOfASignedDocumentLink(string path, string expected) =>
        Assert.That(RequestPathRedaction.Redact(path), Is.EqualTo(expected));

    [TestCase($"GET /api/mcp/links/tmatl_{Id} HTTP/1.1", "GET /api/mcp/links/{redacted} HTTP/1.1")]
    [TestCase($"http://localhost:5269/api/mcp/links/tmatl_{Id}", "http://localhost:5269/api/mcp/links/{redacted}")]
    [TestCase($"GET /API/MCP/LINKS/tmatl_{Id} HTTP/1.1", "GET /API/MCP/LINKS/{redacted} HTTP/1.1", TestName = "UpperCase_LinkInAText")]
    public void RedactText_HidesTheTokenOfASignedDocumentLink_WhereverItStandsInAText(string text, string expected) =>
        Assert.That(RequestPathRedaction.RedactText(text), Is.EqualTo(expected));

    // The one-time link to a backup of the instance opens all of its data while it lives.
    [TestCase($"/api/backups/download/tmatb_{Id}", "/api/backups/download/{redacted}")]
    [TestCase($"/API/Backups/Download/tmatb_{Id}", "/API/Backups/Download/{redacted}", TestName = "CaseInsensitive_Backup")]
    public void Redact_HidesTheTokenOfALinkToABackup(string path, string expected) =>
        Assert.That(RequestPathRedaction.Redact(path), Is.EqualTo(expected));

    [TestCase($"GET /api/backups/download/tmatb_{Id} HTTP/1.1", "GET /api/backups/download/{redacted} HTTP/1.1")]
    [TestCase($"http://localhost:5269/api/backups/download/tmatb_{Id}", "http://localhost:5269/api/backups/download/{redacted}")]
    public void RedactText_HidesTheTokenOfALinkToABackup_WhereverItStandsInAText(string text, string expected) =>
        Assert.That(RequestPathRedaction.RedactText(text), Is.EqualTo(expected));

    [TestCase("/api/oauth/requests")]
    [TestCase("/api/backups")]
    [TestCase("/api/backups/download-link")]
    [TestCase("/api/mcp/grants/0c1c5ad0-0000-0000-0000-000000000000")]
    [TestCase("/oauth/token")]
    [TestCase("/oauth/authorize")]
    [TestCase("/mcp")]
    [TestCase("/.well-known/oauth-protected-resource/mcp")]
    [TestCase("/api/camps/42")]
    [TestCase("/")]
    [TestCase("/xapi/oauth/requests/abc", TestName = "OnlyThePrefixOfThePath")]
    public void Redact_LeavesOtherPathsAlone(string path) => Assert.That(RequestPathRedaction.Redact(path), Is.EqualTo(path));

    [TestCase(null)]
    [TestCase("")]
    public void Redact_EmptyPath_IsEmpty(string? path) => Assert.That(RequestPathRedaction.Redact(path), Is.Empty);

    // --- the id wherever it stands in a text ----------------------------------------------------------------------------------

    [TestCase($"http://localhost:5269/api/oauth/requests/{Id}/approve", "http://localhost:5269/api/oauth/requests/{redacted}/approve")]
    [TestCase($"GET /api/oauth/requests/{Id}?x=1 HTTP/1.1", "GET /api/oauth/requests/{redacted}?x=1 HTTP/1.1")]
    [TestCase($"\"/api/oauth/requests/{Id}\" and '/api/oauth/requests/{Id}'", "\"/api/oauth/requests/{redacted}\" and '/api/oauth/requests/{redacted}'", TestName = "Quoted")]
    [TestCase($"a /api/oauth/requests/{Id}/x b /api/oauth/requests/{Id}#f c", "a /api/oauth/requests/{redacted}/x b /api/oauth/requests/{redacted}#f c", TestName = "Twice")]
    [TestCase($"/API/OAUTH/REQUESTS/{Id}", "/API/OAUTH/REQUESTS/{redacted}", TestName = "CaseInsensitive")]
    [TestCase("/api/oauth/requests/", "/api/oauth/requests/{redacted}", TestName = "EndsAfterThePrefix")]
    [TestCase($"Executing RedirectResult, redirecting to \"http://localhost:15081/pripojeni-ai#request={Id}\".", "Executing RedirectResult, redirecting to \"http://localhost:15081/pripojeni-ai#request={redacted}\".", TestName = "ConsentPageFragment")]
    [TestCase($"http://localhost:15081/pripojeni-ai#request={Id}&other=1", "http://localhost:15081/pripojeni-ai#request={redacted}&other=1", TestName = "ConsentPageFragmentBeforeAnotherPair")]
    [TestCase($"/api/oauth/requests/{Id} then #request={Id}", "/api/oauth/requests/{redacted} then #request={redacted}", TestName = "BothKindsInOneText")]
    [TestCase($"Executing RedirectResult, redirecting to \"http://localhost:15081/auth/google#ticket={Id}\".", "Executing RedirectResult, redirecting to \"http://localhost:15081/auth/google#ticket={redacted}\".", TestName = "GoogleTicketFragment")]
    public void RedactText_HidesTheIdWhereverThePathStands(string text, string expected) =>
        Assert.That(RequestPathRedaction.RedactText(text), Is.EqualTo(expected));

    [TestCase("nothing to hide here")]
    [TestCase("/api/oauth/request/abc")]
    [TestCase("/api/mcp/grants/0c1c5ad0")]
    [TestCase("")]
    public void RedactText_LeavesOtherTextAlone(string text) => Assert.That(RequestPathRedaction.RedactText(text), Is.EqualTo(text));

    [Test]
    public void RedactText_Null_IsEmpty() => Assert.That(RequestPathRedaction.RedactText(null), Is.Empty);

    // --- the Serilog enricher -------------------------------------------------------------------------------------------------

    private static LogEvent EventWith(string name, LogEventPropertyValue value) =>
        new(DateTimeOffset.UtcNow, LogEventLevel.Information, null, MessageTemplate.Empty, [new LogEventProperty(name, value)]);

    private sealed class Factory : ILogEventPropertyFactory
    {
        public LogEventProperty CreateProperty(string name, object? value, bool destructureObjects = false) => new(name, new ScalarValue(value));
    }

    [Test]
    public void Enricher_RedactsTheRequestPathPropertyThatTheScopeOfTheHostingAdds()
    {
        var logEvent = EventWith("RequestPath", new ScalarValue($"/api/oauth/requests/{Id}/approve"));

        new RequestPathRedactionEnricher().Enrich(logEvent, new Factory());

        Assert.That(((ScalarValue)logEvent.Properties["RequestPath"]).Value, Is.EqualTo("/api/oauth/requests/{redacted}/approve"));
    }

    [Test]
    public void Enricher_LeavesOtherPathsAndValuesThatAreNotTextAlone()
    {
        var path = EventWith("RequestPath", new ScalarValue("/api/camps/42"));
        var notText = EventWith("RequestPath", new ScalarValue(42));

        foreach (var logEvent in new[] { path, notText })
        {
            new RequestPathRedactionEnricher().Enrich(logEvent, new Factory());
        }

        Assert.That(((ScalarValue)path.Properties["RequestPath"]).Value, Is.EqualTo("/api/camps/42"));
        Assert.That(((ScalarValue)notText.Properties["RequestPath"]).Value, Is.EqualTo(42));
    }

    [Test]
    public void Enricher_RedactsAnyPropertyThatCarriesThePath_UnderWhateverNameALibraryGivesIt()
    {
        // The hosting logs "Request starting ... {Path}" once the level lets it, our middleware logs {Path}, an exception handler may log a whole URL.
        var logEvent = new LogEvent(DateTimeOffset.UtcNow, LogEventLevel.Verbose, null, MessageTemplate.Empty,
        [
            new LogEventProperty("Path", new ScalarValue($"/api/oauth/requests/{Id}/approve")),
            new LogEventProperty("Url", new ScalarValue($"http://localhost:5269/api/oauth/requests/{Id}?x=1")),
            new LogEventProperty("Nested", new StructureValue([new LogEventProperty("Where", new ScalarValue($"GET /api/oauth/requests/{Id} failed"))])),
            new LogEventProperty("List", new SequenceValue([new ScalarValue("fine"), new ScalarValue($"/api/oauth/requests/{Id}/deny")])),
            new LogEventProperty("Map", new DictionaryValue([new KeyValuePair<ScalarValue, LogEventPropertyValue>(new ScalarValue("k"), new ScalarValue($"/api/oauth/requests/{Id}"))])),
            new LogEventProperty("Fine", new ScalarValue("/api/camps/42")),
        ]);

        new RequestPathRedactionEnricher().Enrich(logEvent, new Factory());

        var rendered = string.Join("\n", logEvent.Properties.Select(p => $"{p.Key}={p.Value}"));
        Assert.That(rendered, Does.Not.Contain(Id), "no property of any shape keeps the id");
        Assert.That(((ScalarValue)logEvent.Properties["Path"]).Value, Is.EqualTo("/api/oauth/requests/{redacted}/approve"));
        Assert.That(((ScalarValue)logEvent.Properties["Url"]).Value, Is.EqualTo("http://localhost:5269/api/oauth/requests/{redacted}?x=1"));
        Assert.That(((ScalarValue)logEvent.Properties["Fine"]).Value, Is.EqualTo("/api/camps/42"));
    }

    [Test]
    public void Enricher_ARenderedMessageFromRedactedProperties_HoldsNoId()
    {
        var template = new Serilog.Parsing.MessageTemplateParser().Parse("Request starting {Method} {Path}");
        var logEvent = new LogEvent(DateTimeOffset.UtcNow, LogEventLevel.Information, null, template,
            [new LogEventProperty("Method", new ScalarValue("POST")), new LogEventProperty("Path", new ScalarValue($"/api/oauth/requests/{Id}/approve"))]);

        new RequestPathRedactionEnricher().Enrich(logEvent, new Factory());

        Assert.That(logEvent.RenderMessage(), Is.EqualTo("Request starting \"POST\" \"/api/oauth/requests/{redacted}/approve\""));
    }

    [Test]
    public void Enricher_AnEventWithoutARequest_IsUntouched()
    {
        var logEvent = new LogEvent(DateTimeOffset.UtcNow, LogEventLevel.Information, null, MessageTemplate.Empty, []);

        Assert.DoesNotThrow(() => new RequestPathRedactionEnricher().Enrich(logEvent, new Factory()));
        Assert.That(logEvent.Properties, Is.Empty);
    }
}
