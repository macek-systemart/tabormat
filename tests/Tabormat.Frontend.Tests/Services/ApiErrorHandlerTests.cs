using System.Text.Json;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class ApiErrorHandlerTests
{
    private const string NetworkMessage = "Nepodařilo se připojit k serveru.";
    private const string DefaultMessage = "Nastala neočekávaná chyba. Zkuste to prosím znovu.";

    private FakeNotificationService _notifications = null!;
    private ApiErrorHandler _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _notifications = new FakeNotificationService();
        _sut = new ApiErrorHandler(_notifications);
    }

    // ===== GetErrorMessage(int): the Czech status table =====

    [TestCase(400, "Neplatný vstup.")]
    [TestCase(401, "Nejste přihlášeni. Přihlaste se prosím znovu.")]
    [TestCase(403, "K této akci nemáte oprávnění.")]
    [TestCase(404, "Požadovaný záznam nebyl nalezen.")]
    [TestCase(409, "Konflikt – záznam byl mezitím změněn.")]
    [TestCase(422, "Neplatná data. Zkontrolujte formulář.")]
    [TestCase(429, "Příliš mnoho požadavků. Zkuste to později.")]
    [TestCase(500, "Chyba serveru. Zkuste to prosím znovu.")]
    [TestCase(502, "Server je dočasně nedostupný.")]
    [TestCase(503, "Server je dočasně nedostupný.")]
    [TestCase(0, DefaultMessage)]
    [TestCase(200, DefaultMessage)]
    [TestCase(418, DefaultMessage)]
    [TestCase(501, DefaultMessage)]
    [TestCase(504, DefaultMessage)]
    public void GetErrorMessage_StatusCode_ReturnsTheCzechMessage(int statusCode, string expected)
    {
        Assert.That(_sut.GetErrorMessage(statusCode), Is.EqualTo(expected));
    }

    // ===== GetErrorMessage(Exception) =====

    private static IEnumerable<TestCaseData> ProblemDetailsMessages()
    {
        yield return Problem("detail", 400, new() { Status = 400, Detail = "E-mail je povinný." }, "E-mail je povinný.");
        yield return Problem("detail over title", 400, new() { Status = 400, Detail = "Specifická chyba", Title = "Obecný titul" }, "Specifická chyba");
        yield return Problem("title without detail", 400, new() { Status = 400, Title = "Neplatný požadavek" }, "Neplatný požadavek");
        yield return Problem("blank detail falls back to title", 400, new() { Status = 400, Detail = "   ", Title = "Záložní titul" }, "Záložní titul");
        yield return Problem("no detail or title: status", 404, new() { Status = 404 }, "Požadovaný záznam nebyl nalezen.");
        yield return Problem("blank detail and title: status", 409, new() { Status = 409, Detail = "", Title = "" }, "Konflikt – záznam byl mezitím změněn.");
        yield return Problem("whitespace title: status", 500, new() { Status = 500, Title = "   " }, "Chyba serveru. Zkuste to prosím znovu.");
        yield return Problem("no status in body: exception status", 403, new() { Status = null }, "K této akci nemáte oprávnění.");
        yield return Problem("no body: exception status", 500, null, "Chyba serveru. Zkuste to prosím znovu.");
    }

    private static TestCaseData Problem(string name, int status, ProblemDetails? body, string expected) =>
        new TestCaseData(new ApiException<ProblemDetails>("Error", status, "", new Dictionary<string, IEnumerable<string>>(), body!, null!), expected)
            .SetArgDisplayNames(name);

    [TestCaseSource(nameof(ProblemDetailsMessages))]
    public void GetErrorMessage_ProblemDetails_DetailThenTitleThenStatus(Exception exception, string expected)
    {
        Assert.That(_sut.GetErrorMessage(exception), Is.EqualTo(expected));
    }

    // Controllers answer service errors as { "error": "…" }; the client keeps that member in Extensions.
    [Test]
    public void GetErrorMessage_ServiceErrorBody_ReturnsTheServerMessage()
    {
        var exception = ApiErrorResponses.ServiceError(409, "Účastník s tímto jménem již existuje.");

        Assert.That(_sut.GetErrorMessage(exception), Is.EqualTo("Účastník s tímto jménem již existuje."));
    }

    // A plain ApiException (status not declared in the contract) uses the same status table as GetErrorMessage(int).
    [TestCase(404, "Požadovaný záznam nebyl nalezen.")]
    [TestCase(504, DefaultMessage)]
    public void GetErrorMessage_PlainApiException_UsesTheStatusTable(int status, string expected)
    {
        Assert.That(_sut.GetErrorMessage(PlainApiException(status)), Is.EqualTo(expected));
    }

    private static IEnumerable<TestCaseData> OtherExceptions()
    {
        yield return new TestCaseData(new HttpRequestException("Connection refused"), NetworkMessage, true).SetArgDisplayNames("HttpRequestException");
        yield return new TestCaseData(new TaskCanceledException("Timeout"), NetworkMessage, true).SetArgDisplayNames("TaskCanceledException");
        yield return new TestCaseData(new InvalidOperationException("boom"), DefaultMessage, false).SetArgDisplayNames("InvalidOperationException");
        yield return new TestCaseData(PlainApiException(500), "Chyba serveru. Zkuste to prosím znovu.", false).SetArgDisplayNames("ApiException");
        yield return new TestCaseData(ApiErrorResponses.ServiceError(400, "Chyba"), "Chyba", false).SetArgDisplayNames("ApiException<ProblemDetails>");
    }

    [TestCaseSource(nameof(OtherExceptions))]
    public void GetErrorMessage_And_IsNetworkError_PerExceptionType(Exception exception, string expectedMessage, bool isNetwork)
    {
        Assert.Multiple(() =>
        {
            Assert.That(_sut.GetErrorMessage(exception), Is.EqualTo(expectedMessage));
            Assert.That(_sut.IsNetworkError(exception), Is.EqualTo(isNetwork));
        });
    }

    [TestCase("""{"Error": "Chybí fakturační údaje"}""", 400, "Chybí fakturační údaje")]
    [TestCase("""{"detail": "Organizátor nemá vyplněné údaje."}""", 400, "Organizátor nemá vyplněné údaje.")]
    [TestCase("Internal Server Error", 500, "Chyba serveru. Zkuste to prosím znovu.")]
    [TestCase(null, 404, "Požadovaný záznam nebyl nalezen.")]
    [TestCase("", 403, "K této akci nemáte oprávnění.")]
    public void GetErrorMessage_FileDownloadException_ServerMessageOrStatus(string? body, int status, string expected)
    {
        Assert.That(_sut.GetErrorMessage(new FileDownloadException(status, body)), Is.EqualTo(expected));
    }

    // ===== HandleError: one error toast with the GetErrorMessage text =====

    [Test]
    public void HandleError_ShowsOneErrorToastWithTheMappedMessage()
    {
        _sut.HandleError(new FileDownloadException(400, """{"error": "Přihlášky nejsou ve stavu ke generování."}"""));
        _sut.HandleError(new HttpRequestException("offline"));

        Assert.That(_notifications.History, Is.EqualTo(new[]
        {
            (ToastLevel.Error, "Přihlášky nejsou ve stavu ke generování."),
            (ToastLevel.Error, NetworkMessage)
        }));
    }

    // O18: the title of a model-validation problem is the same English sentence for every field; the message of the
    // first failing field (Czech, from the DTO) says what to fix.
    [Test]
    public void GetErrorMessage_ValidationProblem_IsTheFirstFieldMessage_NotTheEnglishTitle()
    {
        var exception = ApiErrorResponses.ValidationProblem(("Subject", "Předmět je povinný."), ("Body", "Text e-mailu je povinný."));

        Assert.That(_sut.GetErrorMessage(exception), Is.EqualTo("Předmět je povinný."));
    }

    // A message of the service ({ "error": … }) still wins; a problem without field messages keeps title and status.
    [Test]
    public void GetErrorMessage_ValidationProblemWithoutFieldMessages_KeepsTheTitle()
    {
        var exception = ApiErrorResponses.ValidationProblem();

        Assert.That(_sut.GetErrorMessage(exception), Is.EqualTo("One or more validation errors occurred."));
    }

    // ===== GetValidationErrors =====

    // Real ASP.NET Core validation response: "errors" sits at the root of the problem JSON.
    [Test]
    public void GetValidationErrors_FromAspNetValidationResponse_ReturnsFieldMessages()
    {
        const string json =
            "{\"type\":\"https://tools.ietf.org/html/rfc9110#section-15.5.1\",\"title\":\"One or more validation errors occurred.\"," +
            "\"status\":400,\"errors\":{\"Street\":[\"Ulice je povinná.\"],\"Příjmení\":[\"Příjmení je povinné.\",\"Příjmení je příliš dlouhé.\"]},\"traceId\":\"00-abc-01\"}";
        var problem = JsonSerializer.Deserialize<ProblemDetails>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var exception = new ApiException<ProblemDetails>("Bad Request", 400, json, new Dictionary<string, IEnumerable<string>>(), problem, null!);

        var errors = _sut.GetValidationErrors(exception);

        Assert.That(errors, Is.EqualTo(new Dictionary<string, string[]>
        {
            ["Street"] = ["Ulice je povinná."],
            ["Příjmení"] = ["Příjmení je povinné.", "Příjmení je příliš dlouhé."]
        }));
    }

    private static IEnumerable<TestCaseData> NoValidationErrors()
    {
        yield return new TestCaseData(new InvalidOperationException("Error")).SetArgDisplayNames("not an API exception");
        yield return new TestCaseData(PlainApiException(400)).SetArgDisplayNames("plain ApiException");
        yield return new TestCaseData(WithExtensions(null)).SetArgDisplayNames("no body");
        yield return new TestCaseData(WithExtensions(new())).SetArgDisplayNames("no errors member");
        yield return new TestCaseData(WithExtensions(new() { ["errors"] = null! })).SetArgDisplayNames("errors null");
        yield return new TestCaseData(WithExtensions(new() { ["errors"] = JsonSerializer.Deserialize<JsonElement>("{}") })).SetArgDisplayNames("errors empty");
        yield return new TestCaseData(WithExtensions(new() { ["errors"] = "not a json object" })).SetArgDisplayNames("errors a string");
    }

    [TestCaseSource(nameof(NoValidationErrors))]
    public void GetValidationErrors_NoUsableErrors_ReturnsEmpty(Exception exception)
    {
        Assert.That(_sut.GetValidationErrors(exception), Is.Empty);
    }

    // ===== Helpers =====

    private static ApiException<ProblemDetails> WithExtensions(Dictionary<string, object>? extensions) =>
        new("Error", 400, "", new Dictionary<string, IEnumerable<string>>(),
            extensions is null ? null! : new ProblemDetails { Status = 400, Extensions = extensions }, null!);

    private static ApiException PlainApiException(int statusCode) =>
        new("Error", statusCode, "", new Dictionary<string, IEnumerable<string>>(), null!);
}
