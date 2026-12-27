using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Server;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The register of <see cref="McpCoverage"/> against the contract and the server (D-113, D-120): every operation of the API is a tool or an exception with a
/// reason, and every tool of the server is accounted for. A new endpoint fails here until somebody decides what an AI client gets of it.
/// </summary>
[TestFixture]
public class McpCoverageTests
{
    private static readonly string[] HttpMethods = ["get", "post", "put", "patch", "delete"];

    /// <summary>A POST that only reads (it takes a body to render something): the one kind of non-GET operation a read tool may be built on.</summary>
    private static readonly string[] ReadingPosts = ["PreviewEmailTemplate", "PreviewOrganizerEmailSignature"];

    /// <summary>Operations that return a file, and the tools allowed to stand for them: the ones that give a link to a document Tabormat generated, never its bytes.</summary>
    private static readonly string[] LinkOperations = ["DownloadCampPoster", "DownloadInvoiceFile"];

    /// <summary>The downloads of an uploaded file that <c>get_file_content</c> reads while the owner of the instance gives the AI applications access to every value.</summary>
    private static readonly string[] UploadedFileOperations = ["DownloadInboxAttachment", "GetApplicationFile", "GetConversationAttachment", "GetCustomFieldFile", "GetDocumentFile"];

    /// <summary>Multipart operations that are not uploads of a file as such: the attachments are left out of their tools (D-120).</summary>
    private static readonly string[] MultipartWithoutUpload = ["ReplyToInboxMessage"];

    private sealed record Operation(string Id, string Method, string Path, bool ReturnsFile, bool IsMultipart);

    private static readonly Lazy<IReadOnlyList<Operation>> Contract = new(LoadContract);

    private static IReadOnlyList<Operation> LoadContract()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Find("src/Tabormat.Api/contract/Tabormat.Api.json")));
        var operations = new List<Operation>();
        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var method in path.Value.EnumerateObject().Where(m => HttpMethods.Contains(m.Name)))
            {
                var returnsFile = method.Value.GetProperty("responses").EnumerateObject().Where(r => r.Name.StartsWith('2') && r.Value.TryGetProperty("content", out _))
                    .SelectMany(r => r.Value.GetProperty("content").EnumerateObject().Select(media => media.Name))
                    .Any(media => !media.Contains("json", StringComparison.OrdinalIgnoreCase) && !media.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase));
                var multipart = method.Value.TryGetProperty("requestBody", out var body) && body.TryGetProperty("content", out var content)
                    && content.EnumerateObject().Any(media => media.Name.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase));
                operations.Add(new Operation(method.Value.GetProperty("operationId").GetString()!, method.Name.ToUpperInvariant(), path.Name, returnsFile, multipart));
            }
        }

        return operations;
    }

    /// <summary>Every tool registered by the server's tool classes (the test tools of the integration project are not in this assembly).</summary>
    internal static IReadOnlyList<string> RegisteredTools() =>
    [
        .. typeof(McpEndpoints).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(name => name is not null)
            .Select(name => name!)
            .Order(),
    ];

    [Test]
    public void TheContractHasAtLeastOneHundredOperations_SoTheTestsBelowAreNotVacuous() =>
        Assert.That(Contract.Value, Has.Count.GreaterThan(150));

    [Test]
    public void EveryOperationOfTheContract_HasAnEntry()
    {
        var missing = Contract.Value.Select(o => o.Id).Where(id => !McpCoverage.Operations.ContainsKey(id)).Order().ToList();

        Assert.That(missing, Is.Empty, "decide in McpCoverage.Operations what an AI client gets of the new operation: a tool, an exception with a reason, or Planned");
    }

    [Test]
    public void NoEntryIsLeftForAnOperationThatIsNotInTheContract()
    {
        var known = Contract.Value.Select(o => o.Id).ToHashSet();

        Assert.That(McpCoverage.Operations.Keys.Where(id => !known.Contains(id)).Order(), Is.Empty);
    }

    [Test]
    public void AnException_SaysWhy_AndNamesNoTool()
    {
        var exceptions = McpCoverage.Operations.Where(e => e.Value.Kind == McpCoverageKind.Exception).ToList();

        Assert.That(exceptions, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var (id, entry) in exceptions)
            {
                Assert.That(entry.Reason, Has.Length.GreaterThan(30), $"{id}: an exception needs a reason a reviewer can weigh");
                Assert.That(entry.Tools, Is.Empty, $"{id}: an exception has no tool");
                Assert.That(entry.Milestone, Is.Null, id);
            }
        });
    }

    [Test]
    public void NothingIsPlannedAnyMore_EveryOperationIsAToolOrAnExceptionWithAReason()
    {
        // M3 delivered the write tools (D-120): what is left without a tool is a decision with a reason, not a gap waiting for a stage.
        var planned = McpCoverage.Operations.Where(e => e.Value.Kind == McpCoverageKind.Planned).Select(e => e.Key).Order().ToList();

        Assert.That(planned, Is.Empty);
        Assert.That(McpCoverage.Operations.Values.Count(e => e.Kind == McpCoverageKind.Tool), Is.GreaterThan(90));
    }

    [Test]
    public void AToolEntry_NamesOnlyRegisteredTools()
    {
        var registered = RegisteredTools().ToHashSet();
        var entries = McpCoverage.Operations.Where(e => e.Value.Kind == McpCoverageKind.Tool).ToList();

        Assert.That(entries, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var (id, entry) in entries)
            {
                Assert.That(entry.Tools, Is.Not.Empty, id);
                Assert.That(entry.Tools.Where(tool => !registered.Contains(tool)), Is.Empty, $"{id}: a tool that is not registered");
                Assert.That(entry.Reason, Is.Null, id);
            }
        });
    }

    [Test]
    public void EveryRegisteredTool_IsTheFaceOfAnOperation_OrIsListedAsACompositeOne()
    {
        var accounted = McpCoverage.Operations.Values.Where(e => e.Kind == McpCoverageKind.Tool).SelectMany(e => e.Tools).Concat(McpCoverage.ToolsWithoutOperation).ToHashSet();
        var registered = RegisteredTools();

        Assert.That(registered, Has.Count.GreaterThan(40));
        Assert.That(registered.Where(tool => !accounted.Contains(tool)), Is.Empty, "a tool nobody planned: add the operation it stands for to McpCoverage, or list it as composite");
        Assert.That(McpCoverage.ToolsWithoutOperation.Where(tool => !registered.Contains(tool)), Is.Empty);
        Assert.That(registered, Is.Unique, "two tools of the same name");
    }

    [Test]
    public void AReadTool_IsOnlyBuiltOnReadingOperations_AndAWriteToolOnlyOnWritingOnes()
    {
        var operations = Contract.Value.ToDictionary(o => o.Id);
        var writeTools = typeof(McpEndpoints).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is { ReadOnly: false })
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()!.Name!)
            .ToHashSet();

        var offenders = new List<string>();
        foreach (var (id, entry) in McpCoverage.Operations.Where(e => e.Value.Kind == McpCoverageKind.Tool))
        {
            var reading = operations[id].Method == "GET" || ReadingPosts.Contains(id);
            offenders.AddRange(entry.Tools.Where(tool => writeTools.Contains(tool) == reading)
                .Select(tool => $"{tool} on {id} ({operations[id].Method} {operations[id].Path}): {(reading ? "a write tool on a reading operation" : "a read tool on a writing operation")}"));
        }

        Assert.That(offenders, Is.Empty, "a tool that reads is built on a GET (or a POST that only renders), a tool that writes on an operation that changes something");
    }

    [Test]
    public void EveryOperationThatChangesSomething_HasAToolOrAnExceptionWithAReason()
    {
        var operations = Contract.Value.Where(o => o.Method != "GET" && !ReadingPosts.Contains(o.Id)).ToList();
        var unaccounted = operations.Where(o => McpCoverage.Operations[o.Id].Kind is not (McpCoverageKind.Tool or McpCoverageKind.Exception)).Select(o => o.Id).ToList();

        Assert.That(operations, Has.Count.GreaterThan(80));
        Assert.That(unaccounted, Is.Empty);
    }

    [Test]
    public void AnOperationThatReturnsAFile_HasNoToolButTheLinkOfADocumentTabormatMade_AndTheOneForUploadedFiles()
    {
        var operations = Contract.Value.Where(o => o.ReturnsFile).ToList();
        var offenders = operations
            .Where(o => McpCoverage.Operations[o.Id].Kind != McpCoverageKind.Exception && !LinkOperations.Contains(o.Id) && !UploadedFileOperations.Contains(o.Id))
            .Select(o => $"{o.Id} ({o.Method} {o.Path})")
            .ToList();

        Assert.That(operations, Has.Count.GreaterThan(10), "the contract should show the file downloads");
        Assert.That(offenders, Is.Empty, "an export, a backup and a printed form are never given to an AI client (D-108): an exception, or a link to a generated document");
        foreach (var link in LinkOperations)
        {
            Assert.That(McpCoverage.Operations[link].Tools.Single(), Does.EndWith("_link"));
        }

        foreach (var file in UploadedFileOperations)
        {
            Assert.That(McpCoverage.Operations[file].Tools, Is.EqualTo(new[] { FileTools.ToolName }), file);
            Assert.That(McpToolSwitches.NeedsAllData(FileTools.ToolName), Is.True, "the one tool with the content of a file is off without the access to every value");
        }
    }

    [Test]
    public void AnUploadOfAFile_IsAnException()
    {
        var uploads = Contract.Value.Where(o => o.IsMultipart && !MultipartWithoutUpload.Contains(o.Id)).ToList();
        var offenders = uploads.Where(o => McpCoverage.Operations[o.Id].Kind != McpCoverageKind.Exception).Select(o => o.Id).ToList();

        Assert.That(uploads, Has.Count.GreaterThanOrEqualTo(7));
        Assert.That(offenders, Is.Empty, "a binary upload from an AI client is not possible (D-108)");
        foreach (var id in MultipartWithoutUpload)
        {
            Assert.That(McpCoverage.Operations[id].Kind, Is.EqualTo(McpCoverageKind.Tool), $"{id}: a tool without attachments");
        }
    }

    [Test]
    public void TheExportsTheWriteOfTheChildAndTheListOfInsurers_AreExceptions()
    {
        string[] sensitive = ["ExportParticipants", "ExportParticipantsExcel", "ExportSelectedParticipantsCsv", "ExportSelectedParticipantsExcel", "ExportPrintForms", "GetPrintForm",
            "GetParentApplicationForm", "GetParentApplicationFormPdf", "UpsertChildInfo", "GetHealthInsuranceCompanies"];

        Assert.Multiple(() =>
        {
            foreach (var id in sensitive)
            {
                Assert.That(McpCoverage.Operations[id].Kind, Is.EqualTo(McpCoverageKind.Exception), id);
            }
        });
    }
}
