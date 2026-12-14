using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tabormat.Api.Hosting;

namespace Tabormat.Tests.Api;

/// <summary>D-041: the policy of the frontend allows the inline importmap of <c>index.html</c> by the hash of its content, which is computed from the page the host serves.</summary>
[TestFixture]
public class FrontendContentSecurityPolicyTests
{
    private const string ImportMap = "{\n  \"imports\": {\n    \"./_framework/blazor.webassembly.js\": \"./_framework/blazor.webassembly.abc123.js\"\n  }\n}";

    private static string Page(string importMap, string lineEnd = "\n") =>
        $"<!DOCTYPE html>{lineEnd}<head>{lineEnd}<script type=\"importmap\">{importMap.Replace("\n", lineEnd)}</script>{lineEnd}</head>";

    private static string Sha256Source(string text) => $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}'";

    [Test]
    public void ImportMapSource_IsTheHashOfTheTextBetweenTheTags()
    {
        Assert.That(FrontendContentSecurityPolicy.ImportMapSource(Page(ImportMap)), Is.EqualTo(Sha256Source(ImportMap)));
    }

    [TestCase("\r\n")]
    [TestCase("\r")]
    public void ImportMapSource_HashesLineEndsAsTheBrowserDoes(string lineEnd)
    {
        // The HTML parser turns CRLF and CR into LF before the browser hashes the element, so the page that came out of a CRLF checkout has the same hash.
        Assert.That(FrontendContentSecurityPolicy.ImportMapSource(Page(ImportMap, lineEnd)), Is.EqualTo(Sha256Source(ImportMap)));
    }

    [TestCase("<html><body></body></html>", Description = "no importmap")]
    [TestCase("<script type=\"importmap\"></script>", Description = "the placeholder of an unpublished page")]
    public void ImportMapSource_IsNullWithoutAnInlineImportMap(string page)
    {
        Assert.That(FrontendContentSecurityPolicy.ImportMapSource(page), Is.Null);
    }

    [Test]
    public void Build_AllowsScriptsOnlyFromTheOriginAndTheHashedImportMap()
    {
        var hash = Sha256Source(ImportMap);

        var policy = FrontendContentSecurityPolicy.Build(hash);

        var scriptSrc = policy.Split("; ").Single(d => d.StartsWith("script-src "));
        Assert.Multiple(() =>
        {
            Assert.That(scriptSrc, Is.EqualTo($"script-src 'self' 'wasm-unsafe-eval' {hash}"));
            Assert.That(scriptSrc.Split(' '), Does.Not.Contain("'unsafe-inline'").And.Not.Contain("'unsafe-eval'"), "the runtime needs wasm-unsafe-eval only");
            Assert.That(policy, Does.Contain("default-src 'self'"));
            Assert.That(policy, Does.Contain("connect-src 'self'").And.Contain("img-src 'self' data: blob:"), "the API is the same origin");
            Assert.That(policy, Does.Contain("frame-ancestors 'none'").And.Contain("object-src 'none'").And.Contain("base-uri 'self'"));
            Assert.That(policy, Does.Contain("style-src 'self' 'unsafe-inline'"), "Blazor components render style attributes");
        });
    }

    [Test]
    public void Build_WithoutAHash_HasNoSourceForTheImportMap()
    {
        Assert.That(FrontendContentSecurityPolicy.Build(null), Does.Contain("script-src 'self' 'wasm-unsafe-eval';"));
    }

    [Test]
    public void ForWebRoot_HashesTheIndexHtmlItServes()
    {
        var folder = Directory.CreateTempSubdirectory("tabormat-webroot-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "index.html"), Page(ImportMap, "\r\n"));
            using var provider = new PhysicalFileProvider(folder.FullName);

            var policy = FrontendContentSecurityPolicy.ForWebRoot(provider, NullLogger.Instance);

            Assert.That(policy, Is.EqualTo(FrontendContentSecurityPolicy.Build(Sha256Source(ImportMap))));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public void ForWebRoot_WithoutAFrontend_StillGivesAPolicy_AndSaysSo()
    {
        var log = new RecordingLogger();

        var policy = FrontendContentSecurityPolicy.ForWebRoot(new NullFileProvider(), log);

        Assert.That(policy, Is.EqualTo(FrontendContentSecurityPolicy.Build(null)));
        Assert.That(log.Warnings, Has.Count.EqualTo(1));
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
