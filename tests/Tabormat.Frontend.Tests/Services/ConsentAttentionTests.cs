using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Services;

// The bridge to js/consent-boot.js that tells the consent page when it has the attention of the user (D-119): the delay is half a second, the script gets the
// .NET object to call back, and a script that is gone does not keep the page from closing.
[TestFixture]
public class ConsentAttentionTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public async Task Watch_AsksTheScriptToWatchWithAHalfSecondDelay()
    {
        var watch = _ctx.JSInterop.SetupVoid("TabormatConsentAttention.watch", _ => true);
        watch.SetVoidResult();
        _ctx.JSInterop.SetupVoid("TabormatConsentAttention.stop").SetVoidResult();
        var sut = new ConsentAttention(_ctx.JSInterop.JSRuntime);

        await sut.WatchAsync(_ => { });

        var call = watch.Invocations.Single();
        Assert.Multiple(() =>
        {
            Assert.That(ConsentAttention.DelayMilliseconds, Is.EqualTo(500));
            Assert.That(call.Arguments[1], Is.EqualTo(500));
        });
        await sut.StopAsync();
    }

    [Test]
    public async Task TheCallbackOfTheScript_ReachesThePageUntilItStops()
    {
        _ctx.JSInterop.SetupVoid("TabormatConsentAttention.watch", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("TabormatConsentAttention.stop").SetVoidResult();
        var sut = new ConsentAttention(_ctx.JSInterop.JSRuntime);
        var seen = new List<bool>();
        await sut.WatchAsync(seen.Add);

        sut.OnAttention(true);
        sut.OnAttention(false);
        await sut.StopAsync();
        sut.OnAttention(true);

        Assert.That(seen, Is.EqualTo(new[] { true, false }), "after Stop the page is not called any more");
    }

    [Test]
    public async Task Stop_WhenTheScriptIsGone_StillEnds()
    {
        _ctx.JSInterop.SetupVoid("TabormatConsentAttention.watch", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("TabormatConsentAttention.stop").SetException(new Microsoft.JSInterop.JSException("gone"));
        var sut = new ConsentAttention(_ctx.JSInterop.JSRuntime);
        await sut.WatchAsync(_ => { });

        await sut.StopAsync();

        Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "TabormatConsentAttention.stop"), Is.EqualTo(1), "it asked the script to stop and went on when that failed");
    }

    [Test]
    public async Task Stop_WithoutAWatch_CallsNothing()
    {
        var sut = new ConsentAttention(_ctx.JSInterop.JSRuntime);

        await sut.StopAsync();

        Assert.That(_ctx.JSInterop.Invocations, Is.Empty);
    }
}
