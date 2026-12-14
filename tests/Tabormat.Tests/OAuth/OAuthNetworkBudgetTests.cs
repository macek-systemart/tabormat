using System.Net;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The counters per client network that the rate limiter of ASP.NET cannot hold (D-112): new clients per hour, open authorization requests, failing tokens per
/// minute. A fixed window per network, a higher limit for the networks of a vendor, and a memory that does not grow with the number of addresses that call.
/// </summary>
[TestFixture]
public class OAuthNetworkBudgetTests
{
    private static readonly IPAddress A = IPAddress.Parse("198.51.100.7");
    private static readonly IPAddress B = IPAddress.Parse("203.0.113.9");
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private FakeTimeProvider _time = null!;

    [SetUp]
    public void SetUp() => _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));

    private OAuthNetworkBudget Budget(params string[] trusted) => Budget(trusted, factor: 10);

    private OAuthNetworkBudget Budget(string[] trusted, int factor) =>
        new(_time, new McpTrustedNetworks(Options.Create(new McpSettings { TrustedNetworks = trusted, TrustedNetworkFactor = factor })));

    private static bool Charge(OAuthNetworkBudget budget, IPAddress? network, int limit = 3, string name = "test") => budget.TryCharge(name, network, limit, Minute, out _);

    [Test]
    public void TheNetwork_GetsItsLimitInAWindow_ThenIsRefused()
    {
        var budget = Budget();

        Assert.That(Enumerable.Range(0, 3).Select(_ => Charge(budget, A)), Is.All.True);
        Assert.That(Charge(budget, A), Is.False);
        Assert.That(Charge(budget, A), Is.False, "and stays refused for the rest of the window");
    }

    [Test]
    public void ARefusal_SaysWhenTheWindowEnds()
    {
        var budget = Budget();
        for (var i = 0; i < 3; i++)
        {
            Charge(budget, A);
        }

        _time.Advance(TimeSpan.FromSeconds(20));
        var allowed = budget.TryCharge("test", A, 3, Minute, out var retryAfter);

        Assert.That(allowed, Is.False);
        Assert.That(retryAfter, Is.EqualTo(TimeSpan.FromSeconds(40)));
    }

    [Test]
    public void TheWindow_StartsAgainWhenItEnds()
    {
        var budget = Budget();
        for (var i = 0; i < 3; i++)
        {
            Charge(budget, A);
        }

        _time.Advance(Minute - TimeSpan.FromMilliseconds(1));
        Assert.That(Charge(budget, A), Is.False, "a millisecond before the end");
        _time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.That(Charge(budget, A), Is.True, "the window has ended");
        Assert.That(Enumerable.Range(0, 2).Select(_ => Charge(budget, A)), Is.All.True);
        Assert.That(Charge(budget, A), Is.False, "and the new one has its own limit of three");
    }

    [Test]
    public void ANetworkAndABudget_AreCountedApart()
    {
        var budget = Budget();
        for (var i = 0; i < 3; i++)
        {
            Charge(budget, A);
        }

        Assert.That(Charge(budget, B), Is.True, "another network");
        Assert.That(Charge(budget, A, name: "other-budget"), Is.True, "another budget of the same network");
        Assert.That(Charge(budget, A), Is.False);
    }

    [Test]
    public void AnIpv6Network_IsCountedByItsSlash64_NotByTheAddress()
    {
        var budget = Budget();
        Assert.That(Charge(budget, IPAddress.Parse("2001:db8:1:2::1")), Is.True);
        Assert.That(Charge(budget, IPAddress.Parse("2001:db8:1:2::ffff")), Is.True);
        Assert.That(Charge(budget, IPAddress.Parse("2001:db8:1:2:aaaa:bbbb:cccc:dddd")), Is.True);

        Assert.That(Charge(budget, IPAddress.Parse("2001:db8:1:2:1::1")), Is.False, "the same /64: rotating the host part does not buy a new budget");
        Assert.That(Charge(budget, IPAddress.Parse("2001:db8:1:3::1")), Is.True, "another /64");
    }

    [Test]
    public void AClientWithoutAnAddress_ShareOneBudget()
    {
        var budget = Budget();

        Assert.That(Enumerable.Range(0, 3).Select(_ => Charge(budget, null)), Is.All.True);
        Assert.That(Charge(budget, null), Is.False);
    }

    [Test]
    public void ANetworkOfAVendor_GetsTheFactorTimesTheLimit()
    {
        var budget = Budget(["198.51.100.0/24"], factor: 5);

        Assert.That(Enumerable.Range(0, 15).Select(_ => Charge(budget, A)), Is.All.True, "five times three");
        Assert.That(Charge(budget, A), Is.False);
        Assert.That(Charge(budget, IPAddress.Parse("198.51.100.200")), Is.True, "the same range, but another address is another network with a counter of its own");
    }

    [Test]
    public void AnAddressOutsideTheTrustedNetworks_GetsThePlainLimit()
    {
        var budget = Budget(["198.51.100.0/24"], factor: 5);

        Assert.That(Enumerable.Range(0, 3).Select(_ => Charge(budget, B)), Is.All.True);
        Assert.That(Charge(budget, B), Is.False);
    }

    [Test]
    public void ATrustedIpv6Network_AndAnIpv4MappedAddress_AreRecognized()
    {
        var budget = Budget(["2001:db8::/32", "198.51.100.0/24"], factor: 4);

        Assert.That(Enumerable.Range(0, 12).Select(_ => Charge(budget, IPAddress.Parse("2001:db8:5::1"))), Is.All.True);
        Assert.That(Charge(budget, IPAddress.Parse("2001:db8:5::1")), Is.False);
        Assert.That(Enumerable.Range(0, 12).Select(_ => Charge(budget, A.MapToIPv6())), Is.All.True, "an IPv4 client seen by a dual-stack socket is the IPv4 client");
    }

    [Test]
    public void NoTrustedNetworks_MeansEveryoneIsOrdinary()
    {
        var trusted = new McpTrustedNetworks(Options.Create(new McpSettings()));

        Assert.That(trusted.FactorFor(A), Is.EqualTo(1));
        Assert.That(trusted.FactorFor(null), Is.EqualTo(1));
    }

    [Test]
    public void Counters_AreForgottenWhenTheirWindowEnds_SoTheMemoryDoesNotGrowWithTheNumberOfAddresses()
    {
        var budget = Budget();
        for (var i = 0; i < 500; i++)
        {
            Charge(budget, IPAddress.Parse($"10.1.{i / 250}.{i % 250 + 1}"));
        }

        Assert.That(budget.CounterCount, Is.EqualTo(500));

        _time.Advance(TimeSpan.FromMinutes(2));
        Charge(budget, A);

        Assert.That(budget.CounterCount, Is.EqualTo(1), "the 500 expired ones were removed by the next charge");
    }

    [Test]
    public void AFullTable_RefusesANetworkItHasNoCounterFor_ButKeepsServingTheOnesItHas()
    {
        var budget = Budget();
        Charge(budget, A);
        // Fill the table with the counters of other networks (a single process holds up to MaxCounters of them).
        for (var i = 0; i < OAuthNetworkBudget.MaxCounters - 1; i++)
        {
            budget.TryCharge("fill", IPAddress.Parse($"10.{(i >> 16) & 255}.{(i >> 8) & 255}.{i & 255}"), 1, TimeSpan.FromHours(1), out _);
        }

        Assert.That(budget.CounterCount, Is.EqualTo(OAuthNetworkBudget.MaxCounters));
        Assert.That(Charge(budget, B), Is.False, "no room for a new network: it is refused, the memory does not grow");
        Assert.That(budget.CounterCount, Is.EqualTo(OAuthNetworkBudget.MaxCounters));
        Assert.That(Charge(budget, A), Is.True, "a network that has a counter still has it");
    }
}
