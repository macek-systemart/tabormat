using System.Net;
using DnsClient;
using Microsoft.Extensions.Caching.Memory;
using MimeKit.Cryptography;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Services.SenderVerification;

/// <summary>
/// MimeKit's <see cref="IDnsResolver"/> (DKIM keys, DMARC policies) on DnsClient, after the sample in the MimeKit repository
/// (samples/DkimVerifier). A non-existent name, an empty answer and a failure are three different answers: DKIM and DMARC treat a
/// missing record as "no key / no policy" and a failure as a temporary error. Definitive answers are cached for a few minutes (a
/// bounded cache: the names come from the message, so anybody can ask for any number of them); failures never are.
/// </summary>
internal sealed class DnsClientTxtResolver : IDnsResolver, IDisposable
{
    private const int MaxCachedAnswers = 1000;

    private readonly IDnsQuery _client;
    private readonly TimeSpan _cacheDuration;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = MaxCachedAnswers });

    public DnsClientTxtResolver(IDnsQuery client, TimeSpan cacheDuration)
    {
        _client = client;
        _cacheDuration = cacheDuration;
    }

    public static DnsClientTxtResolver Create(MailVerificationSettings settings)
    {
        var options = settings.DnsServers.Length > 0
            ? new LookupClientOptions([.. settings.DnsServers.Select(IPAddress.Parse)])
            : new LookupClientOptions();
        // DnsClient's own cache would keep a second copy under a second policy: this resolver caches itself.
        options.UseCache = false;
        options.Timeout = TimeSpan.FromSeconds(settings.DnsQueryTimeoutSeconds);
        options.Retries = 1;

        return new DnsClientTxtResolver(new LookupClient(options), TimeSpan.FromMinutes(settings.DnsCacheMinutes));
    }

    public DnsTxtResponse QueryTxt(string domain, CancellationToken cancellationToken = default)
    {
        var key = CacheKey(domain);
        if (_cache.TryGetValue(key, out DnsTxtResponse? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            return Remember(key, Map(_client.Query(domain, QueryType.TXT, QueryClass.IN)));
        }
        catch (ArgumentException)
        {
            return new DnsTxtResponse(DnsQueryStatus.NonExistentDomain);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new DnsTxtResponse(DnsQueryStatus.TemporaryFailure);
        }
    }

    public async Task<DnsTxtResponse> QueryTxtAsync(string domain, CancellationToken cancellationToken = default)
    {
        var key = CacheKey(domain);
        if (_cache.TryGetValue(key, out DnsTxtResponse? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var response = await _client.QueryAsync(domain, QueryType.TXT, QueryClass.IN, cancellationToken).ConfigureAwait(false);
            return Remember(key, Map(response));
        }
        catch (ArgumentException)
        {
            // A name DNS cannot carry (a label over 63 characters, an empty label) cannot have a record either.
            return new DnsTxtResponse(DnsQueryStatus.NonExistentDomain);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A timeout, an unreachable server, a malformed reply. A cancelled caller keeps its own exception.
            return new DnsTxtResponse(DnsQueryStatus.TemporaryFailure);
        }
    }

    public void Dispose() => _cache.Dispose();

    private static string CacheKey(string domain) => domain.TrimEnd('.').ToLowerInvariant();

    private static DnsTxtResponse Map(IDnsQueryResponse response)
    {
        if (response.HasError)
        {
            return new DnsTxtResponse(response.Header.ResponseCode == DnsHeaderResponseCode.NotExistentDomain
                ? DnsQueryStatus.NonExistentDomain
                : DnsQueryStatus.TemporaryFailure);
        }

        // One TXT record may be split into several character-strings that belong together; separate TXT records must not be joined.
        return new DnsTxtResponse(response.Answers.TxtRecords().Select(record => string.Concat(record.Text)).ToList());
    }

    private DnsTxtResponse Remember(string key, DnsTxtResponse response)
    {
        if (response.Status != DnsQueryStatus.TemporaryFailure)
        {
            _cache.Set(key, response, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = _cacheDuration });
        }

        return response;
    }
}
