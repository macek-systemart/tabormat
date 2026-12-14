using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// A TLS server whose certificate names, in its AIA extension, the address of a plain HTTP listener of the test that serves the issuer's certificate, for what
/// a client does with the names in a certificate. The chain is root, intermediate, leaf, and the root is nobody's, so the check fails in the end whatever
/// the client does. The server sends only the leaf: a client that wants a chain longer than that has to fetch the intermediate from the address in the
/// certificate, which the listener serves only once the server has sent its flight of the handshake. (The platform's own TLS server side goes to the address
/// too, to build the chain it sends; that request is refused, or the server would send the intermediate itself and the client's fetch would not show.)
/// What the client fetched is in <see cref="RequestedByTheClient"/>. The TLS runs over a pipe or a socket, never a mail protocol on top of it.
/// The root and the intermediate have names of their own probe: Windows keeps what the stock client of the control fetched in its URL cache on disk
/// (CryptnetUrlCache, across runs), and a client with downloads off still reads that cache; when a later probe's listener gets a port the cache knows,
/// an issuer of another probe with the same name would make a chain of two without any request (gate step 2026-12-03). A name of its own never matches.
/// </summary>
public sealed class TlsAiaProbe : IAsyncDisposable
{
    private const string IntermediatePath = "/intermediate.cer";

    private readonly TcpListener _http = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly X509Certificate2 _leaf;
    private readonly byte[] _intermediateDer;
    private readonly SslStreamCertificateContext _context;
    private readonly List<Task> _serving = [];
    private readonly ConcurrentQueue<string> _requestedByTheClient = new();
    private volatile bool _serverSpoke;

    /// <summary>The paths the HTTP listener was asked for after the server sent its first flight of the handshake: the ones the client made.</summary>
    public IReadOnlyList<string> RequestedByTheClient => _requestedByTheClient.ToList();

    public TlsAiaProbe(string dnsName)
    {
        _http.Start();
        _ = Task.Run(AcceptHttpAsync);
        var aia = $"http://127.0.0.1:{((IPEndPoint)_http.LocalEndpoint).Port}{IntermediatePath}";

        var probeId = Guid.NewGuid().ToString("N");
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var rootRequest = new CertificateRequest($"CN=Probe Root {probeId}", rootKey, HashAlgorithmName.SHA256);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using var root = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        using var intermediateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var intermediateRequest = new CertificateRequest($"CN=Probe Intermediate {probeId}", intermediateKey, HashAlgorithmName.SHA256);
        intermediateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        intermediateRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using var intermediate = intermediateRequest.Create(root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(29), RandomNumberGenerator.GetBytes(16));
        using var intermediateWithKey = intermediate.CopyWithPrivateKey(intermediateKey);
        _intermediateDer = intermediate.RawData;

        using var leafKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var leafRequest = new CertificateRequest($"CN={dnsName}", leafKey, HashAlgorithmName.SHA256);
        leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        leafRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        leafRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(dnsName);
        leafRequest.CertificateExtensions.Add(names.Build());
        leafRequest.CertificateExtensions.Add(new X509AuthorityInformationAccessExtension(ocspUris: null, caIssuersUris: [aia]));
        using var signed = leafRequest.Create(intermediateWithKey, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(28), RandomNumberGenerator.GetBytes(16));
        using var withKey = signed.CopyWithPrivateKey(leafKey);

        // Through PKCS#12: Windows wants a key that is stored, not an ephemeral one, to use it on the server side.
        _leaf = X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pfx, "probe"), "probe");
        _context = SslStreamCertificateContext.Create(_leaf, additionalCertificates: null, offline: true);
    }

    // The issuer's certificate, as a real CA's server would answer the address in the AIA extension; before the server has spoken it is not found.
    private async Task AcceptHttpAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _http.AcceptTcpClientAsync(_stop.Token);
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        var stream = client.GetStream();
                        var buffer = new byte[2048];
                        var read = await stream.ReadAsync(buffer, _stop.Token);
                        // "GET /intermediate.cer HTTP/1.1": the path is the second word of the request line.
                        var requestLine = Encoding.ASCII.GetString(buffer, 0, read).Split("\r\n")[0].Split(' ');
                        var path = requestLine.Length > 1 ? requestLine[1] : "";

                        var fromTheClient = _serverSpoke;
                        if (fromTheClient)
                            _requestedByTheClient.Enqueue(path);

                        var body = fromTheClient && path == IntermediatePath ? _intermediateDer : [];
                        var status = body.Length > 0 ? "200 OK" : "404 Not Found";
                        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(head, _stop.Token);
                        await stream.WriteAsync(body, _stop.Token);
                    }
                });
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or SocketException)
        {
            // The test is over.
        }
    }

    private SslServerAuthenticationOptions ServerOptions() => new() { ServerCertificateContext = _context };

    /// <summary>The client end of a TLS connection over a pipe; the server end does the handshake in the background.</summary>
    public async Task<Stream> ConnectPipeAsync()
    {
        var name = "tabormat-tls-" + Guid.NewGuid().ToString("N");
        // Buffers: with none, both ends of the handshake write a flight the other is not reading yet, and a failed handshake (a synchronous write of the
        // alert) never ends.
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65_536, 65_536);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var waiting = server.WaitForConnectionAsync(_stop.Token);
        await client.ConnectAsync(10_000);
        await waiting;
        _serving.Add(Task.Run(() => ServeAsync(server)));
        return client;
    }

    /// <summary>A connected socket to a loopback listener whose connection is served with the certificate (for what needs a socket).</summary>
    public async Task<Socket> ConnectSocketAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accepting = listener.AcceptTcpClientAsync(_stop.Token).AsTask();
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(listener.LocalEndpoint);
        var tcp = await accepting;
        listener.Stop();
        _serving.Add(Task.Run(() => ServeAsync(tcp.GetStream())));
        return socket;
    }

    private async Task ServeAsync(Stream stream)
    {
        try
        {
            using (stream)
            await using (var ssl = new SslStream(new FirstWriteWatchingStream(stream, () => _serverSpoke = true)))
            {
                await ssl.AuthenticateAsServerAsync(ServerOptions(), _stop.Token);
                // The client has no reason to go on: it ends the connection when it does not trust what it saw.
                _ = await ssl.ReadAsync(new byte[1], _stop.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or System.Security.Authentication.AuthenticationException)
        {
            // The client gave up the handshake (it does not trust the root): that is the case.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _http.Stop();
        await Task.WhenAny(Task.WhenAll(_serving), Task.Delay(TimeSpan.FromSeconds(5)));
        _leaf.Dispose();
        _stop.Dispose();
    }

    /// <summary>A stream that says when something was first written to it; everything else is the inner stream's.</summary>
    private sealed class FirstWriteWatchingStream(Stream inner, Action onFirstWrite) : Stream
    {
        private int _written;

        private void Watch()
        {
            if (Interlocked.Exchange(ref _written, 1) == 0)
                onFirstWrite();
        }

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { Watch(); inner.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Watch(); inner.Write(buffer); }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) { Watch(); return inner.WriteAsync(buffer, offset, count, cancellationToken); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) { Watch(); return inner.WriteAsync(buffer, cancellationToken); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
