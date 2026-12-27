using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Controllers;
using Tabormat.Application.Authorization;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.ApiKeys;

/// <summary>Every operation of the API has a decision about the keys of the REST API (<see cref="ApiKeyCoverage"/>), and the public description holds exactly the allowed ones.</summary>
[TestFixture]
public class ApiKeyCoverageTests
{
    private static readonly string[] HttpMethods = ["get", "post", "put", "patch", "delete"];

    private static readonly IReadOnlyList<MethodInfo> Actions =
    [
        .. typeof(ApiKeysController).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false } && typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any()),
    ];

    private static IEnumerable<MethodInfo> Allowed => Actions.Where(action => action.GetCustomAttribute<ApiKeyAllowedAttribute>() is not null);

    [Test]
    public void EveryOperation_IsAllowedToTheKeys_OrClosedWithAReason()
    {
        Assert.That(Actions, Has.Count.GreaterThan(200));
        var undecided = Actions.Where(action => action.GetCustomAttribute<ApiKeyAllowedAttribute>() is null && !ApiKeyCoverage.Closed.ContainsKey(action.Name)).Select(action => action.Name);
        var both = Allowed.Where(action => ApiKeyCoverage.Closed.ContainsKey(action.Name)).Select(action => action.Name);
        var gone = ApiKeyCoverage.Closed.Keys.Except(Actions.Select(action => action.Name));

        Assert.Multiple(() =>
        {
            Assert.That(undecided, Is.Empty, "mark the action with [ApiKeyAllowed] (and [ApiKeySensitive]), or list it in ApiKeyCoverage.Closed with the reason");
            Assert.That(both, Is.Empty, "an operation listed as closed is marked [ApiKeyAllowed]");
            Assert.That(gone, Is.Empty, "a listed operation does not exist any more");
            Assert.That(ApiKeyCoverage.Closed.Values, Has.None.Empty);
        });
    }

    [Test]
    public void AnOperationThatWrites_NeedsAKeyThatWrites()
    {
        var wrong = Allowed
            .Where(action => action.GetCustomAttribute<ApiKeyAllowedAttribute>()!.Access
                != (action.GetCustomAttribute<HttpGetAttribute>() is not null || ApiKeyCoverage.ReadingWithBody.ContainsKey(action.Name) ? ApiKeyAccess.Read : ApiKeyAccess.Write))
            .Select(action => action.Name);

        Assert.That(wrong, Is.Empty, "a GET reads and the rest writes; a reading POST is listed in ApiKeyCoverage.ReadingWithBody with the reason");
        Assert.That(ApiKeyCoverage.ReadingWithBody.Keys.Except(Allowed.Select(action => action.Name)), Is.Empty);
    }

    [Test]
    public void AnOperationOfAParent_IsClosed()
    {
        var open = Allowed.Where(action => action.GetCustomAttributes<AuthorizeAttribute>().Any(authorize => authorize.Policy == PolicyNames.RequireParent)).Select(action => action.Name);

        Assert.That(open, Is.Empty);
    }

    /// <summary>The operations whose whole answer is a file of a family: a new download must be looked at, whether the file carries sensitive data.</summary>
    [Test]
    public void EveryDownload_IsSensitive_OrKnownToBeSafe()
    {
        string[] safe =
        [
            "DownloadCampPoster", "GetPhoto", "GetGalleryPhoto", "GetCustomPoster", "GetLogo", "GetInvoiceQrCode", // no data of a child
            "GetCheckInPdf", "DownloadTransportOverview", // the names of the children, as the list in JSON; no birth number, health or note
            "GetRestApiDocument",
        ];
        var files = Allowed.Where(ReturnsFile).ToList();

        Assert.That(files.Where(action => action.GetCustomAttribute<ApiKeySensitiveAttribute>() is null).Select(action => action.Name), Is.EquivalentTo(safe));
        Assert.That(files.Where(action => action.GetCustomAttribute<ApiKeySensitiveAttribute>() is not null).Select(action => action.Name),
            Is.EquivalentTo(Allowed.Where(action => action.GetCustomAttribute<ApiKeySensitiveAttribute>() is not null).Select(action => action.Name)));
    }

    /// <summary>
    /// What an allowed operation answers never holds an unmarked property that sounds like sensitive data. The names are a net, not a proof: a property with another name is found by the review and by
    /// the integration test that looks for the values.
    /// </summary>
    [Test]
    public void SensitiveProperties_OfTheAnswers_AreMarked()
    {
        string[] words = ["BirthNumber", "Health", "Insurance", "Restriction", "Note", "Reason", "Address", "Allerg", "Medic", "Diagnos"];
        string[] safe =
        [
            "HealthInsuranceCompanyResponse.", // the public code list
            "ApplicationChangeLogItemResponse.", // the values are left out by the service, the keys and labels stay
            "CancelInvoiceResponse.", "InvoiceDetailResponse.CancelReason", "InvoicePaymentResponse.", "RefundPaymentResponse.RefundReason", // the organizer's own accounting notes
            "ApplicationDetailResponse.RejectionReason", "UpdateApplicationStatusResponse.RejectionReason", "ApplicationFileResponse.Note", // texts of the organizer about the application
            "ApplicationEditStateResponse.ClosedReason", "UpdateStatusResponse.ReleaseNotesUrl", // texts of the application itself
            "InboxListItemResponse.FromAddress", "InboxMessageDetailResponse.FromAddress", "InboxMessageDetailResponse.ReplyAddress", // addresses of e-mail
            "InboxMessageDetailResponse.SenderVerificationReason",
            "MailThreadSummaryResponse.CounterpartyAddress", "MailThreadMessageResponse.FromAddress", "MailThreadMessageResponse.ReplyAddress", // the same of a conversation
            "MailThreadMessageResponse.SenderVerificationReason",
            "MailSettingsResponse.OwnMailboxAddress", "MailboxResponse.DisabledReason",
        ];
        var unmarked = Allowed.Where(action => action.GetCustomAttribute<ApiKeySensitiveAttribute>() is null)
            .SelectMany(action => action.GetCustomAttributes<ProducesResponseTypeAttribute>().Where(answer => answer.StatusCode < 300).Select(answer => answer.Type))
            .SelectMany(type => Reachable(type, []))
            .Distinct()
            .SelectMany(type => type.GetProperties().Where(property => property.PropertyType != typeof(bool))
                .Where(property => words.Any(word => property.Name.Contains(word, StringComparison.Ordinal)) && property.GetCustomAttribute<SensitiveDataAttribute>() is null)
                .Select(property => $"{type.Name}.{property.Name}"))
            .Where(name => !safe.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .Order()
            .ToList();

        Assert.That(unmarked, Is.Empty, "mark the property with [SensitiveData], or add it to the safe ones with the reason");
    }

    [Test]
    public void ThePublicDescription_HoldsExactlyTheAllowedOperations()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Find("src/Tabormat.Api/contract/Tabormat.Api_rest.json")));
        var described = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Where(method => HttpMethods.Contains(method.Name)).Select(method => method.Value))
            .ToDictionary(operation => operation.GetProperty("operationId").GetString()!);
        var expected = Allowed.Where(action => action.Name != nameof(RestApiDocumentController.GetRestApiDocument)).ToDictionary(action => action.Name);

        Assert.That(described.Keys, Is.EquivalentTo(expected.Keys), "run bash tools/gen-api-client.sh");
        Assert.Multiple(() =>
        {
            foreach (var (name, action) in expected)
            {
                var allowed = action.GetCustomAttribute<ApiKeyAllowedAttribute>()!;
                Assert.That(allowed.Summary, Is.Not.Empty, name);
                Assert.That(described[name].GetProperty("summary").GetString(), Is.EqualTo(allowed.Summary), name);
                Assert.That(described[name].GetProperty("x-tabormat-access").GetString(), Is.EqualTo(allowed.Access == ApiKeyAccess.Read ? "read" : "write"), name);
                Assert.That(described[name].TryGetProperty("x-tabormat-sensitive", out _), Is.EqualTo(action.GetCustomAttribute<ApiKeySensitiveAttribute>() is not null), name);
            }
        });
    }

    /// <summary>The schemas of the description show <c>hiddenFields</c> exactly where the answer can have it.</summary>
    [Test]
    public void ThePublicDescription_ShowsWhereFieldsMayBeHidden()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Find("src/Tabormat.Api/contract/Tabormat.Api_rest.json")));
        var withList = document.RootElement.GetProperty("components").GetProperty("schemas").EnumerateObject()
            .Where(schema => schema.Value.TryGetProperty("properties", out var properties) && properties.TryGetProperty(ApiKeyRedaction.HiddenFieldsProperty, out _))
            .Select(schema => schema.Name);
        var marked = typeof(SensitiveDataAttribute).Assembly.GetTypes().Where(type => type.GetProperties().Any(property => property.GetCustomAttribute<SensitiveDataAttribute>() is not null)).Select(type => type.Name);

        // A private conversation has marked properties too, but its schemas must not occur in the public document at all.
        string[] privateSchemas = [nameof(ConversationAttachmentResponse), nameof(ConversationMessageResponse), nameof(ConversationDraftResponse),
            nameof(ApplicationConversationResponse), nameof(ConversationQueueItemResponse)];
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.That(schemas.EnumerateObject().Select(s => s.Name).Intersect(privateSchemas), Is.Empty);
        Assert.That(withList.Concat(privateSchemas), Is.EquivalentTo(marked));
    }

    private static bool ReturnsFile(MethodInfo action) =>
        action.Name == nameof(RestApiDocumentController.GetRestApiDocument)
        || action.GetCustomAttributes<ProducesResponseTypeAttribute>().Any(answer => answer.StatusCode < 300 && answer.Type == typeof(Stream));

    private static IEnumerable<Type> Reachable(Type type, HashSet<Type> seen)
    {
        if (type.IsArray)
        {
            return Reachable(type.GetElementType()!, seen);
        }

        if (type.IsGenericType && type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
        {
            return type.GetGenericArguments().SelectMany(argument => Reachable(argument, seen));
        }

        if (type.Namespace?.StartsWith("Tabormat", StringComparison.Ordinal) != true || type.IsEnum || !seen.Add(type))
        {
            return [];
        }

        return type.GetProperties().SelectMany(property => Reachable(property.PropertyType, seen)).Append(type).ToList();
    }
}
