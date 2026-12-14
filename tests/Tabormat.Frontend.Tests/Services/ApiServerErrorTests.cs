using System.Net;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class ApiServerErrorTests
{
    private const string ParentWithoutEmail =
        "Rodiči nelze odeslat e-mail: jeho účet byl smazán nebo nemá platnou e-mailovou adresu.";

    // Pins the real client: a declared status code (400 for api/Invoices/{id}/send) answered with { "error": "…" }
    // reaches the page as ApiException<ProblemDetails> without Detail and with an empty Response – the message is
    // only in ProblemDetails.Extensions. Handlers that read Result.Detail (or Response) showed their generic text.
    [Test]
    public async Task RealClient_DeclaredStatusWithErrorBody_MessageIsReadFromProblemDetailsExtensions()
    {
        var client = CreateClient(HttpStatusCode.BadRequest, $"{{\"error\":\"{ParentWithoutEmail}\"}}");

        var ex = await CatchAsync(() => client.SendInvoiceAsync(Guid.NewGuid()));

        var problemEx = ex as ApiException<ProblemDetails>;
        Assert.That(problemEx, Is.Not.Null);
        Assert.That(problemEx!.Result.Detail, Is.Null);
        Assert.That(problemEx.Response, Is.Empty);
        Assert.That(ApiServerError.MessageOr(ex, "Odeslání faktury se nezdařilo."), Is.EqualTo(ParentWithoutEmail));
    }

    [Test]
    public async Task RealClient_UndeclaredStatusWithErrorBody_MessageIsReadFromRawResponse()
    {
        // 409 is not in the contract of api/Invoices/{id}/send: the client throws a plain ApiException with the body.
        var client = CreateClient(HttpStatusCode.Conflict, "{\"error\":\"Faktura je stornovaná.\"}");

        var ex = await CatchAsync(() => client.SendInvoiceAsync(Guid.NewGuid()));

        Assert.That(ex, Is.TypeOf<ApiException>());
        Assert.That(ApiServerError.MessageOr(ex, "Odeslání faktury se nezdařilo."), Is.EqualTo("Faktura je stornovaná."));
    }

    [Test]
    public void ProblemDetailsWithDetail_ReturnsDetail()
    {
        var ex = new ApiException<ProblemDetails>("Bad Request", 400, string.Empty, null!,
            new ProblemDetails { Status = 400, Detail = "Před otevřením registrace vyplňte zásady." }, null!);

        Assert.That(ApiServerError.MessageOr(ex, "fallback"), Is.EqualTo("Před otevřením registrace vyplňte zásady."));
    }

    [Test]
    public void ShapedLikeTheClient_ServiceError_ReturnsMessage()
    {
        Assert.That(ApiServerError.TryGetMessage(ApiErrorResponses.ServiceError(400, ParentWithoutEmail)),
            Is.EqualTo(ParentWithoutEmail));
    }

    // ASP.NET validation problems carry only an English title – the caller's Czech fallback is shown instead.
    [Test]
    public void ValidationProblemWithoutDetailOrError_ReturnsFallback()
    {
        var ex = new ApiException<ProblemDetails>("Bad Request", 400, string.Empty, null!,
            new ProblemDetails { Status = 400, Title = "One or more validation errors occurred." }, null!);

        Assert.That(ApiServerError.MessageOr(ex, "Uložení se nezdařilo."), Is.EqualTo("Uložení se nezdařilo."));
    }

    [Test]
    public void FileDownloadExceptionWithErrorBody_ReturnsMessage()
    {
        var ex = new FileDownloadException(404, "{\"error\":\"Faktura nenalezena.\"}");

        Assert.That(ApiServerError.MessageOr(ex, "fallback"), Is.EqualTo("Faktura nenalezena."));
    }

    [TestCase("")]
    [TestCase("<html>Bad gateway</html>")]
    [TestCase("{\"error\":\"   \"}")]
    public void ResponseWithoutUsableMessage_ReturnsFallback(string body)
    {
        var ex = new ApiException("Bad Gateway", 502, body, null!, null!);

        Assert.That(ApiServerError.MessageOr(ex, "Server je dočasně nedostupný."), Is.EqualTo("Server je dočasně nedostupný."));
    }

    [Test]
    public void NonApiException_ReturnsFallback()
    {
        Assert.That(ApiServerError.MessageOr(new InvalidOperationException("boom"), "Nastala chyba."), Is.EqualTo("Nastala chyba."));
    }

    // The global handler (toasts of the effects, downloads …) reads the same message instead of "Neplatný vstup.".
    [Test]
    public async Task ApiErrorHandler_RealClientServiceError_ReturnsServerMessage()
    {
        var client = CreateClient(HttpStatusCode.BadRequest, $"{{\"error\":\"{ParentWithoutEmail}\"}}");
        var ex = await CatchAsync(() => client.SendReminderAsync(Guid.NewGuid()));

        var handler = new ApiErrorHandler(new FakeNotificationService());

        Assert.That(handler.GetErrorMessage(ex), Is.EqualTo(ParentWithoutEmail));
    }

    // A5/A10: actions that show what the server refused read it with TryGetMessageWithValidation: the service error or
    // the messages of the invalid fields. 400 of api/Applications/{applicationId}/status is a declared status code (the client
    // throws ApiException<ProblemDetails>), 500 is not (plain ApiException with the raw body): both shapes read the same.
    [TestCase(HttpStatusCode.BadRequest, "{\"error\":\"Platbu lze zaznamenat pouze u čekající faktury.\"}", "Platbu lze zaznamenat pouze u čekající faktury.")]
    [TestCase(HttpStatusCode.BadRequest, "{\"title\":\"Chyba\",\"detail\":\"Podrobnost chyby.\"}", "Podrobnost chyby.")]
    [TestCase(HttpStatusCode.BadRequest, "{\"title\":\"One or more validation errors occurred.\",\"errors\":{\"Name\":[\"Název je povinný\"],\"Email\":[\"Neplatný e-mail\",\"Název je povinný\"]}}",
        "Název je povinný Neplatný e-mail")]
    [TestCase(HttpStatusCode.BadRequest, "", null)]
    [TestCase(HttpStatusCode.BadRequest, "<html>502</html>", null)]
    [TestCase(HttpStatusCode.BadRequest, "{\"title\":\"x\",\"errors\":{}}", null)]
    [TestCase(HttpStatusCode.InternalServerError, "{\"error\":\"Platbu lze zaznamenat pouze u čekající faktury.\"}", "Platbu lze zaznamenat pouze u čekající faktury.")]
    [TestCase(HttpStatusCode.InternalServerError, "{\"title\":\"One or more validation errors occurred.\",\"errors\":{\"Name\":[\"Název je povinný\"],\"Email\":[\"Neplatný e-mail\",\"Název je povinný\"]}}",
        "Název je povinný Neplatný e-mail")]
    [TestCase(HttpStatusCode.InternalServerError, "<html>502</html>", null)]
    [TestCase(HttpStatusCode.InternalServerError, "{\"title\":\"x\",\"errors\":{}}", null)]
    public async Task TryGetMessageWithValidation_ReadsTheServiceErrorOrTheValidationMessages(HttpStatusCode status, string body, string? expected)
    {
        var client = CreateClient(status, body);
        var ex = await CatchAsync(() => client.UpdateApplicationStatusAsync(Guid.NewGuid(), new UpdateApplicationStatusRequest()));

        Assert.Multiple(() =>
        {
            Assert.That(ApiServerError.TryGetMessageWithValidation(ex), Is.EqualTo(expected));
            Assert.That(ApiServerError.MessageWithValidationOr(ex, "Uložení se nezdařilo."), Is.EqualTo(expected ?? "Uložení se nezdařilo."));
        });
    }

    [Test]
    public void TryGetMessageWithValidation_NonApiException_IsNull()
    {
        Assert.That(ApiServerError.TryGetMessageWithValidation(new HttpRequestException("offline")), Is.Null);
    }

    // The shape the fakes of the page tests throw (ApiErrorResponses.ValidationProblem) is the shape the client throws.
    [Test]
    public void TryGetMessageWithValidation_ShapedLikeTheClient_JoinsTheFieldMessages()
    {
        var ex = ApiErrorResponses.ValidationProblem(("Name", "Název je povinný"), ("Email", "Neplatný e-mail"));

        Assert.That(ApiServerError.TryGetMessageWithValidation(ex), Is.EqualTo("Název je povinný Neplatný e-mail"));
    }

    // A21: Describe is the four catch blocks the pages copied (ProblemDetails → server message, other API answer →
    // the caller's text, network → connection message with IsNetworkError, anything else → unexpected).
    [Test]
    public void Describe_ProblemDetailsAnswer_IsTheServersMessage()
    {
        Assert.That(ApiServerError.Describe(ApiErrorResponses.ServiceError(409, ParentWithoutEmail), "Nepodařilo se načíst data."),
            Is.EqualTo((ParentWithoutEmail, false)));
    }

    [Test]
    public void Describe_ProblemDetailsWithoutAMessage_IsTheCallersText()
    {
        var ex = new ApiException<ProblemDetails>("Server Error", 500, string.Empty, null!, new ProblemDetails { Status = 500 }, null!);

        Assert.That(ApiServerError.Describe(ex, "Nepodařilo se načíst data."), Is.EqualTo(("Nepodařilo se načíst data.", false)));
    }

    // The copied blocks never read the raw body of a plain ApiException: the caller's text stays.
    [Test]
    public void Describe_OtherApiAnswer_IsTheCallersText_EvenWithABody()
    {
        var ex = new ApiException("Conflict", 409, "{\"error\":\"Faktura je stornovaná.\"}", null!, null);

        Assert.That(ApiServerError.Describe(ex, "Nepodařilo se načíst faktury."), Is.EqualTo(("Nepodařilo se načíst faktury.", false)));
    }

    [Test]
    public void Describe_ConnectionFailure_IsANetworkError()
    {
        Assert.Multiple(() =>
        {
            // One text for a failed connection across the frontend (D-070; „Nepodařilo se spojit se serverem.“ before).
            Assert.That(ApiServerError.Describe(new HttpRequestException("offline"), "x"),
                Is.EqualTo(("Nepodařilo se připojit k serveru.", true)));
            Assert.That(ApiServerError.ConnectionFailed, Is.EqualTo("Nepodařilo se připojit k serveru."));
        });
    }

    // Like the copied blocks: a timeout (TaskCanceledException) is not a network error here, unlike IApiErrorHandler.
    [Test]
    public void Describe_AnythingElse_IsUnexpected()
    {
        Assert.Multiple(() =>
        {
            // One text for an unexpected error across the frontend (D-070; „Neočekávaná chyba.“ and others before).
            Assert.That(ApiServerError.Describe(new InvalidOperationException(), "x"),
                Is.EqualTo(("Nastala neočekávaná chyba. Zkuste to prosím znovu.", false)));
            Assert.That(ApiServerError.Describe(new TaskCanceledException(), "x"),
                Is.EqualTo(("Nastala neočekávaná chyba. Zkuste to prosím znovu.", false)));
        });
    }

    private static TabormatApiClient CreateClient(HttpStatusCode status, string body)
    {
        var handler = new StubHttpMessageHandler();
        handler.Respond(status, body);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.test/") };
        return new TabormatApiClient(http);
    }

    private static async Task<Exception> CatchAsync(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception ex)
        {
            return ex;
        }

        throw new AssertionException("The call was expected to fail.");
    }
}
