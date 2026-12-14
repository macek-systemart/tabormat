using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The files that make the image: what the build context and the publish folder must never contain, and the health check of the image, which has to
/// follow the port the API listens on. A drift here breaks nothing at build time, only a running (or leaking) image, so the files are read here.
/// </summary>
[TestFixture]
public class ImageFilesTests
{
    private static string Read(string path) => File.ReadAllText(RepositoryFiles.Find(path));

    // The generated keys of a local run (<DataPath>/secrets.json) are JSON, and the web SDK takes every JSON file of the project as content.
    [Test]
    public void TheDataFolderOfALocalRun_IsNeitherInTheBuildContextNorInThePublishFolder()
    {
        var ignored = Read(".dockerignore").Split('\n').Select(l => l.Trim()).ToList();
        var project = Read("src/Tabormat.Api/Tabormat.Api.csproj");

        Assert.Multiple(() =>
        {
            Assert.That(ignored, Does.Contain("src/Tabormat.Api/data/"), "the build context");
            Assert.That(ignored, Does.Not.Contain("**/data/"), "a pattern for every data folder would also drop code that is called data");
            Assert.That(project, Does.Match(@"<Content Update=""data/\*\*""\s+CopyToPublishDirectory=""Never""\s*/>"), "the publish folder");
        });
    }

    [Test]
    public void TheImageSetsThePortByAspNetCoreHttpPorts_NotByUrls_WhichWouldOverrideIt()
    {
        var dockerfile = Read("Dockerfile");

        Assert.Multiple(() =>
        {
            Assert.That(dockerfile, Does.Match(@"(?m)^\s+ASPNETCORE_HTTP_PORTS=8080\b"));
            Assert.That(dockerfile, Does.Not.Contain("ASPNETCORE_URLS="));
        });
    }

    [TestCase("{port}", Description = "the port of the API")]
    [TestCase("{port};{other}", Description = "the first of a list")]
    [TestCase("{port},{other}", Description = "the first of a list, with a comma")]
    public async Task TheHealthCheckAsksThePortTheApiListensOn_AndPassesOnA200(string ports)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var answer = AnswerOnceAsync(listener, "HTTP/1.0 200 OK");

        var exitCode = await RunHealthCheckAsync(ports.Replace("{port}", port.ToString()).Replace("{other}", "1"));
        var requestLine = await answer;

        Assert.Multiple(() =>
        {
            Assert.That(exitCode, Is.EqualTo(0));
            Assert.That(requestLine, Is.EqualTo("GET /health HTTP/1.0"));
        });
    }

    [Test]
    public async Task TheHealthCheckFails_WhenTheApiIsNotReady()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = AnswerOnceAsync(listener, "HTTP/1.0 503 Service Unavailable");

        Assert.That(await RunHealthCheckAsync(port.ToString()), Is.Not.EqualTo(0));
    }

    [Test]
    public void TheHealthCheckLooksAtPort8080_WhenNoPortIsSet()
    {
        Assert.That(HealthCheckScript(), Does.Contain("${ASPNETCORE_HTTP_PORTS:-8080}"));
    }

    /// <summary>Takes one connection, remembers the request line and answers with the status line.</summary>
    private static async Task<string> AnswerOnceAsync(TcpListener listener, string statusLine)
    {
        using var client = await listener.AcceptTcpClientAsync();
        var stream = client.GetStream();
        var request = new StringBuilder();
        var buffer = new byte[256];
        while (!request.ToString().Contains("\r\n\r\n"))
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
            {
                break;
            }

            request.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes($"{statusLine}\r\n\r\n"));
        return request.ToString().Split("\r\n")[0];
    }

    /// <summary>The script of <c>HEALTHCHECK CMD ["bash", "-c", "…"]</c> of the Dockerfile, as bash receives it.</summary>
    private static string HealthCheckScript()
    {
        var match = Regex.Match(Read("Dockerfile"), @"(?m)^HEALTHCHECK[^\n]*\\\r?\n\s+CMD (?<cmd>\[.*\])\s*$");
        Assert.That(match.Success, Is.True, "the Dockerfile has a HEALTHCHECK with the exec form of CMD");
        var cmd = JsonSerializer.Deserialize<string[]>(match.Groups["cmd"].Value)!;
        Assert.That(cmd[..2], Is.EqualTo(new[] { "bash", "-c" }));
        return cmd[2];
    }

    private static async Task<int> RunHealthCheckAsync(string httpPorts)
    {
        var start = new ProcessStartInfo(ShellTools.Bash) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(HealthCheckScript());
        start.Environment["ASPNETCORE_HTTP_PORTS"] = httpPorts;
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(timeout.Token);
        return process.ExitCode;
    }
}
