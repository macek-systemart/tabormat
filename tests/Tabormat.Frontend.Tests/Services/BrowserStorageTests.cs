using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// BrowserStorage must call <c>localStorage.*</c> directly with raw string values: the exact format
/// the previous localStorage library used for plain strings, so tokens/theme written by older builds stay readable.
/// </summary>
[TestFixture]
public class BrowserStorageTests
{
    private BunitContext _ctx = null!;
    private BrowserStorage _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _sut = new BrowserStorage(_ctx.Services.GetRequiredService<IJSRuntime>());
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    // === GetAsync ===

    [Test]
    public async Task GetAsync_CallsGetItemOnceWithTheKey_AndReturnsTheRawValue()
    {
        _ctx.JSInterop.Setup<string?>("localStorage.getItem", "authToken").SetResult("header.payload.signature");

        var value = await _sut.GetAsync("authToken");

        var invocation = _ctx.JSInterop.VerifyInvoke("localStorage.getItem", calledTimes: 1).Single();
        Assert.Multiple(() =>
        {
            Assert.That(value, Is.EqualTo("header.payload.signature"));
            Assert.That(invocation.Arguments, Is.EqualTo(new object?[] { "authToken" }));
        });
    }

    [Test]
    public async Task GetAsync_MissingKey_ReturnsNull()
    {
        _ctx.JSInterop.Setup<string?>("localStorage.getItem", "refreshToken").SetResult(null);

        var value = await _sut.GetAsync("refreshToken");

        Assert.That(value, Is.Null);
    }

    [Test]
    public async Task GetAsync_JsFailure_IsNotSwallowed()
    {
        _ctx.JSInterop.Setup<string?>("localStorage.getItem", "authToken").SetException(new JSException("storage blocked"));

        await Assert.ThrowsAsync<JSException>(async () => await _sut.GetAsync("authToken"));
    }

    // === SetAsync ===

    [Test]
    public async Task SetAsync_CallsSetItemWithTheKeyAndTheRawUnquotedValue()
    {
        _ctx.JSInterop.SetupVoid("localStorage.setItem", "tm-theme", "Dark").SetVoidResult();

        await _sut.SetAsync("tm-theme", "Dark");

        var invocation = _ctx.JSInterop.VerifyInvoke("localStorage.setItem", calledTimes: 1).Single();
        Assert.That(invocation.Arguments, Is.EqualTo(new object?[] { "tm-theme", "Dark" }));
    }

    [Test]
    public async Task SetAsync_EmptyValue_IsStoredAsEmptyString()
    {
        _ctx.JSInterop.SetupVoid("localStorage.setItem", "authToken", "").SetVoidResult();

        await _sut.SetAsync("authToken", "");

        var invocation = _ctx.JSInterop.VerifyInvoke("localStorage.setItem");
        Assert.That(invocation.Arguments, Is.EqualTo(new object?[] { "authToken", "" }));
    }

    // === RemoveAsync ===

    [Test]
    public async Task RemoveAsync_InvokesLocalStorageRemoveItemWithKey()
    {
        _ctx.JSInterop.SetupVoid("localStorage.removeItem", "refreshToken").SetVoidResult();

        await _sut.RemoveAsync("refreshToken");

        var invocation = _ctx.JSInterop.VerifyInvoke("localStorage.removeItem", calledTimes: 1).Single();
        Assert.That(invocation.Arguments, Is.EqualTo(new object?[] { "refreshToken" }));
    }
}
