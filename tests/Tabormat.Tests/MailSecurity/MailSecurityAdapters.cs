using System.Net;
using Microsoft.Extensions.Options;
using App = Tabormat.Application;

namespace Tabormat.Tests.MailSecurity;

// SecretProtector and ExternalMailHostPolicy (D-095) are one copy, in Application: the API encrypts, decrypts and sends with it. The tests
// reach it through these adapters, which keep the tests free of the constructors and the options.

/// <summary>The SecretProtector: its operations and the failure kind of its exceptions.</summary>
public sealed record Protector(
    bool IsConfigured, Func<string, string> Encrypt, Func<string, string> Decrypt)
{
    /// <summary>The <c>SecretProtectionFailure</c> name of the exception, or null when it is not a SecretProtectionException.</summary>
    public static string? FailureOf(Exception ex) => ex switch
    {
        App.Security.SecretProtectionException a => a.Failure.ToString(),
        _ => null
    };

    public string? DecryptFailure(string ciphertext)
    {
        try
        {
            Decrypt(ciphertext);
            return null;
        }
        catch (Exception ex)
        {
            return FailureOf(ex) ?? throw new AssertionException($"Unexpected exception {ex.GetType()}: {ex.Message}");
        }
    }
}

public interface ISecretProtectorAdapter
{
    string Name { get; }

    /// <summary>Builds the protector; throws SecretProtectionException for an invalid key.</summary>
    Protector Create(string key, params string[] previousKeys);

    /// <summary>The validator's failures (null = valid) in a deployed environment (Staging).</summary>
    IReadOnlyList<string>? Validate(string key, params string[] previousKeys);

    /// <summary>The validator's failures (null = valid) in the named environment.</summary>
    IReadOnlyList<string>? ValidateIn(string environment, string key, params string[] previousKeys);
}

public sealed class ApplicationProtectorAdapter : ISecretProtectorAdapter
{
    public string Name => "Application";

    public Protector Create(string key, params string[] previousKeys)
    {
        var protector = new App.Security.SecretProtector(Options.Create(new App.Settings.MailSecretsSettings { Key = key, PreviousKeys = previousKeys }));
        return new Protector(protector.IsConfigured, protector.Encrypt, protector.Decrypt);
    }

    public IReadOnlyList<string>? Validate(string key, params string[] previousKeys) => ValidateIn("Staging", key, previousKeys);

    public IReadOnlyList<string>? ValidateIn(string environment, string key, params string[] previousKeys)
    {
        var result = new App.Settings.MailSecretsSettingsValidator(environment)
            .Validate(null, new App.Settings.MailSecretsSettings { Key = key, PreviousKeys = previousKeys });
        return result.Succeeded ? null : result.Failures!.ToList();
    }

    public override string ToString() => Name;
}

/// <summary>The outcome of <c>ExternalMailHostPolicy.ValidateAsync</c>.</summary>
public sealed record PolicyOutcome(string? Rejection, string? Host = null, int? Port = null, IReadOnlyList<IPAddress>? Addresses = null)
{
    public bool Allowed => Rejection is null;
}

public interface IMailHostPolicyAdapter
{
    string Name { get; }

    bool IsPublicAddress(IPAddress address);

    /// <param name="protocol">Smtp, Imap or Pop3.</param>
    Task<PolicyOutcome> ValidateAsync(FakeMailHostResolver resolver, bool allowPrivateHosts, string host, int port, string protocol);

    /// <summary>Connects with MailSocketConnector to the given addresses and returns the remote end the socket reached.</summary>
    Task<IPEndPoint> ConnectAsync(string host, int port, IReadOnlyList<IPAddress> addresses);
}

public sealed class ApplicationPolicyAdapter : IMailHostPolicyAdapter
{
    public string Name => "Application";

    public bool IsPublicAddress(IPAddress address) => App.Security.ExternalMailHostPolicy.IsPublicAddress(address);

    public async Task<PolicyOutcome> ValidateAsync(FakeMailHostResolver resolver, bool allowPrivateHosts, string host, int port, string protocol)
    {
        var policy = new App.Security.ExternalMailHostPolicy(resolver,
            Options.Create(new App.Settings.MailSecuritySettings { AllowPrivateHosts = allowPrivateHosts }));
        try
        {
            var endpoint = await policy.ValidateAsync(host, port, Enum.Parse<App.Security.MailProtocol>(protocol));
            return new PolicyOutcome(null, endpoint.Host, endpoint.Port, endpoint.Addresses);
        }
        catch (App.Security.MailHostNotAllowedException ex)
        {
            return new PolicyOutcome(ex.Reason.ToString());
        }
    }

    public async Task<IPEndPoint> ConnectAsync(string host, int port, IReadOnlyList<IPAddress> addresses)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var socket = await App.Security.MailSocketConnector.ConnectAsync(new App.Security.ValidatedMailEndpoint(host, port, addresses), cts.Token);
        return (IPEndPoint)socket.RemoteEndPoint!;
    }

    public override string ToString() => Name;
}

/// <summary>A resolver with a script: the answers per host (a queue per host, the last answer repeats) and the count of questions.</summary>
public sealed class FakeMailHostResolver : App.Security.IMailHostResolver
{
    private readonly Dictionary<string, Queue<IPAddress[]>> _answers = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Asked { get; } = [];

    public FakeMailHostResolver Answer(string host, params string[] addresses)
    {
        if (!_answers.TryGetValue(host, out var queue))
        {
            _answers[host] = queue = new Queue<IPAddress[]>();
        }

        queue.Enqueue([.. addresses.Select(IPAddress.Parse)]);
        return this;
    }

    public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        Asked.Add(host);
        if (!_answers.TryGetValue(host, out var queue))
        {
            return Task.FromResult<IReadOnlyList<IPAddress>>([]);
        }

        var answer = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        return Task.FromResult<IReadOnlyList<IPAddress>>(answer);
    }
}
