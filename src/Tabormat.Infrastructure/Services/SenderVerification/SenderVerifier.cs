using MimeKit;
using MimeKit.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Services.SenderVerification;

/// <summary>
/// <see cref="ISenderVerifier"/> (D-094): SPF of the envelope (ARSoft) in parallel with every DKIM signature (MimeKit), then DMARC of
/// the From domain (MimeKit) on both, and <see cref="SenderVerificationRules"/> for the summary. Everything runs under one time limit
/// that holds even for a DNS client that ignores cancellation; any failure ends as an Unknown result, never as an exception. The DNS
/// clients are built at first use, inside that guard, so a disabled verification never touches the network configuration.
/// </summary>
internal sealed class SenderVerifier(
    IOptions<MailVerificationSettings> options,
    Lazy<ISpfChecker> spfChecker,
    Lazy<IDnsResolver> dnsResolver,
    TimeProvider timeProvider,
    ILogger<SenderVerifier> logger) : ISenderVerifier, IDisposable
{
    public async Task<SenderVerificationResult> VerifyAsync(
        MimeMessage message, SenderEnvelope? envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            return await VerifyWithinLimitAsync(message, envelope, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The caller gave up (shutdown): that is not ours to swallow. Whatever failed while it did is reported as its cancellation.
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Sender verification failed unexpectedly.");
            return SenderVerificationRules.Unknown(SenderVerificationCause.Error);
        }
    }

    public void Dispose()
    {
        if (spfChecker.IsValueCreated && spfChecker.Value is IDisposable spf)
        {
            spf.Dispose();
        }

        if (dnsResolver.IsValueCreated && dnsResolver.Value is IDisposable dns)
        {
            dns.Dispose();
        }
    }

    private async Task<SenderVerificationResult> VerifyWithinLimitAsync(
        MimeMessage message, SenderEnvelope? envelope, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return SenderVerificationRules.Unknown(SenderVerificationCause.Disabled);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(settings.TotalTimeoutSeconds), timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            // WaitAsync: the limit must hold even when a DNS client does not look at the token (its work is then abandoned).
            return await RunChecksAsync(message, envelope, settings, linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return SenderVerificationRules.Unknown(SenderVerificationCause.Timeout);
        }
    }

    private async Task<SenderVerificationResult> RunChecksAsync(
        MimeMessage message, SenderEnvelope? envelope, MailVerificationSettings settings, CancellationToken token)
    {
        // Defaults of DkimVerifier: at most 10 signatures, RSA-SHA1 off, keys of at least 1024 bits.
        var resolver = dnsResolver.Value;
        var dkimVerifier = new DkimVerifier(resolver);
        var spfTask = CheckSpfAsync(envelope, settings, token);
        var dkimTask = dkimVerifier.VerifyAsync(message, token);
        await Task.WhenAll(spfTask, dkimTask).ConfigureAwait(false);

        var spf = await spfTask.ConfigureAwait(false);
        var dkim = await dkimTask.ConfigureAwait(false);

        // MimeKit reports a signature it could not even read the message for as a permanent error of that signature: a message whose
        // stream is gone would pass for one that is merely not signed. That is our problem, not the sender's.
        if (dkim.FirstOrDefault(d => d.Exception is IOException or ObjectDisposedException or NotSupportedException)?.Exception is { } unreadable)
        {
            throw new IOException("The message could not be read while its DKIM signatures were verified.", unreadable);
        }

        var dmarc = await new DmarcVerifier(resolver, dkimVerifier).VerifyAsync(message, dkim, spf, token).ConfigureAwait(false);

        // MimeKit reports a failed lookup as a result, so a cancellation that hit in the middle of them must not pass for one.
        token.ThrowIfCancellationRequested();

        return SenderVerificationRules.Summarize(Map(spf), [.. dkim.Select(Map)], Map(dmarc));
    }

    /// <summary>
    /// The identity SPF is evaluated for (RFC 7208 §2.4): the domain of MAIL FROM, or the HELO name when the reverse path is empty
    /// (a bounce) or has no domain; null when there is no envelope, no client address or no identity at all.
    /// </summary>
    internal static (System.Net.IPAddress Ip, string? Helo, string Domain, string Sender)? SpfIdentityOf(SenderEnvelope? envelope)
    {
        if (envelope?.ClientIp is not { } ip)
        {
            return null;
        }

        // A dual-stack listener reports an IPv4 client as ::ffff:a.b.c.d; SPF has to match it against ip4 terms.
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        var helo = SenderVerificationRules.Clean(envelope.Helo);
        var mailFrom = (envelope.MailFrom ?? string.Empty).Trim().Trim('<', '>').Trim();
        var at = mailFrom.LastIndexOf('@');
        if (at >= 0 && at < mailFrom.Length - 1)
        {
            var domain = mailFrom[(at + 1)..];
            var local = at == 0 ? "postmaster" : mailFrom[..at];
            return (ip, helo, domain, $"{local}@{domain}");
        }

        return helo is null ? null : (ip, helo, helo, $"postmaster@{helo}");
    }

    private async Task<SpfCheckResult?> CheckSpfAsync(SenderEnvelope? envelope, MailVerificationSettings settings, CancellationToken total)
    {
        if (SpfIdentityOf(envelope) is not { } identity)
        {
            return null;
        }

        var (ip, helo, domain, sender) = identity;

        using var spfTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(settings.SpfTimeoutSeconds), timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(total, spfTimeout.Token);
        try
        {
            return await spfChecker.Value.CheckAsync(ip, helo, domain, sender, linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!total.IsCancellationRequested)
        {
            // Only SPF ran out of time or failed: it is a temporary error, and DKIM and DMARC still decide (an aligned DKIM
            // pass makes DMARC pass without SPF, and DMARC itself turns a temporary SPF error into a temporary error).
            if (!spfTimeout.IsCancellationRequested)
            {
                logger.LogWarning(ex, "SPF check failed unexpectedly.");
            }

            return new SpfCheckResult(SpfStatus.TempError, domain, spfTimeout.IsCancellationRequested ? "SPF check timed out." : "SPF check failed.");
        }
    }

    private static SpfCheck Map(SpfCheckResult? spf) => spf is null
        ? new SpfCheck(SpfOutcome.NotEvaluated, null)
        : new SpfCheck(
            spf.Status switch
            {
                SpfStatus.None => SpfOutcome.None,
                SpfStatus.Neutral => SpfOutcome.Neutral,
                SpfStatus.Pass => SpfOutcome.Pass,
                SpfStatus.Fail => SpfOutcome.Fail,
                SpfStatus.SoftFail => SpfOutcome.SoftFail,
                SpfStatus.TempError => SpfOutcome.TempError,
                _ => SpfOutcome.PermError,
            },
            SenderVerificationRules.Clean(spf.Domain));

    private static DkimCheck Map(DkimSignatureValidationResult dkim) => new(
        SenderVerificationRules.Clean(dkim.Domain),
        SenderVerificationRules.Clean(dkim.Selector),
        dkim.Status switch
        {
            DkimSignatureStatus.Pass => DkimOutcome.Pass,
            DkimSignatureStatus.Fail => DkimOutcome.Fail,
            DkimSignatureStatus.Policy => DkimOutcome.Policy,
            DkimSignatureStatus.TempError => DkimOutcome.TempError,
            _ => DkimOutcome.PermError,
        });

    private static DmarcCheck Map(DmarcValidationResult dmarc) => new(
        dmarc.Status switch
        {
            DmarcStatus.None => DmarcOutcome.None,
            DmarcStatus.Pass => DmarcOutcome.Pass,
            DmarcStatus.Fail => DmarcOutcome.Fail,
            DmarcStatus.TempError => DmarcOutcome.TempError,
            _ => DmarcOutcome.PermError,
        },
        dmarc.Record is null
            ? null
            : dmarc.RequestedPolicy switch
            {
                DmarcPolicy.Quarantine => DmarcPolicyKind.Quarantine,
                DmarcPolicy.Reject => DmarcPolicyKind.Reject,
                _ => DmarcPolicyKind.None,
            },
        SenderVerificationRules.Clean(dmarc.AuthorDomain),
        dmarc.DkimAligned,
        dmarc.SpfAligned);
}
