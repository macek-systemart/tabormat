using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Tabormat.Infrastructure.Updates;

namespace Tabormat.Tests.Infrastructure.Updates;

/// <summary>
/// The real client of the updates on the wire (a local socket that records the request): it follows no redirect, sends no cookie and no trace header of
/// the instance even inside a trace (a request of the owner, the telemetry of the host), so the request to latest.json or to Render tells nothing more.
/// </summary>
[TestFixture]
public class UpdatesHttpClientTests
{
    [Test]
    public async Task TheRequest_CarriesNoTraceHeader_AndFollowsNoRedirect()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = AnswerOnceAsync(listener, $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{port}/elsewhere\r\nSet-Cookie: a=b\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

        using var activity = new Activity("a request of the owner").SetIdFormat(ActivityIdFormat.W3C).Start();
        var client = UpdatesHttpClient.Create().Client;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/latest.json");
        request.Headers.UserAgent.ParseAdd(UpdateStatusStore.UserAgent);
        using var response = await client.SendAsync(request);
        var head = await received;

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Found), "the redirect is not followed");
            Assert.That(head, Does.StartWith("GET /latest.json HTTP/1.1"));
            Assert.That(head, Does.Not.Contain("traceparent").IgnoreCase.And.Not.Contain("tracestate").IgnoreCase.And.Not.Contain("Request-Id").IgnoreCase);
            Assert.That(head, Does.Not.Contain(activity.TraceId.ToHexString()));
            Assert.That(head, Does.Not.Contain("Cookie").IgnoreCase);
            Assert.That(client.Timeout, Is.EqualTo(TimeSpan.FromSeconds(10)));
        });

        // The cookie of the first answer never goes back with the next request.
        var second = AnswerOnceAsync(listener, "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        using var again = await client.GetAsync($"http://127.0.0.1:{port}/latest.json");
        Assert.That(await second, Does.Not.Contain("Cookie").IgnoreCase);
    }

    // Reads the head of one request and answers it with the given raw response.
    private static async Task<string> AnswerOnceAsync(TcpListener listener, string answer)
    {
        using var socket = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var stream = socket.GetStream();
        var buffer = new byte[8192];
        var head = new StringBuilder();
        while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            if (read == 0)
            {
                break;
            }

            head.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
        await stream.FlushAsync();
        return head.ToString();
    }
}
