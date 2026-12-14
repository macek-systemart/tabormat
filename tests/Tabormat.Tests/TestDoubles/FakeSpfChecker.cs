using System.Net;
using MimeKit.Cryptography;
using Tabormat.Infrastructure.Services.SenderVerification;

namespace Tabormat.Tests.TestDoubles;

/// <summary>An SPF checker that answers what the test says and remembers what it was asked.</summary>
internal sealed class FakeSpfChecker : ISpfChecker
{
    public SpfStatus Status { get; set; } = SpfStatus.None;

    /// <summary>Replaces the answer: the test decides what the check does (hang, throw, ...).</summary>
    public Func<CancellationToken, Task<SpfCheckResult>>? Handler { get; set; }

    public List<(IPAddress Ip, string? Helo, string Domain, string Sender)> Calls { get; } = [];

    public Task<SpfCheckResult> CheckAsync(IPAddress clientIp, string? helo, string domain, string sender, CancellationToken cancellationToken)
    {
        Calls.Add((clientIp, helo, domain, sender));
        return Handler is not null
            ? Handler(cancellationToken)
            : Task.FromResult(new SpfCheckResult(Status, domain, "fake"));
    }
}
