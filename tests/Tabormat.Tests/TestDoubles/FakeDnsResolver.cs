using MimeKit.Cryptography;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// MimeKit's DNS resolver on a dictionary of TXT records: no network in the tests. A name that was not set up does not exist
/// (NXDOMAIN), like a name nobody published in the real DNS.
/// </summary>
public sealed class FakeDnsResolver : IDnsResolver
{
    private readonly Dictionary<string, DnsTxtResponse> _answers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Replaces the answer: the test decides what a lookup does (hang, throw, ...); gets the name and the cancellation token.</summary>
    public Func<string, CancellationToken, Task<DnsTxtResponse>>? Handler { get; set; }

    /// <summary>Every name that was looked up, in order.</summary>
    public List<string> Queries { get; } = [];

    public FakeDnsResolver Txt(string name, params string[] records)
    {
        _answers[name] = new DnsTxtResponse(records);
        return this;
    }

    public FakeDnsResolver Failing(string name)
    {
        _answers[name] = new DnsTxtResponse(DnsQueryStatus.TemporaryFailure);
        return this;
    }

    public DnsTxtResponse QueryTxt(string domain, CancellationToken cancellationToken = default) =>
        QueryTxtAsync(domain, cancellationToken).GetAwaiter().GetResult();

    public Task<DnsTxtResponse> QueryTxtAsync(string domain, CancellationToken cancellationToken = default)
    {
        Queries.Add(domain);
        if (Handler is not null)
        {
            return Handler(domain, cancellationToken);
        }

        return Task.FromResult(_answers.TryGetValue(domain, out var answer) ? answer : new DnsTxtResponse(DnsQueryStatus.NonExistentDomain));
    }
}
