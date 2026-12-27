using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Auth;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Pages.Auth;

[TestFixture]
public class RegistrationNoticeTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private NoticeClient _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _api = new NoticeClient();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void NotRequired_DoesNotLoadPolicyOrSendConfirmation()
    {
        var cut = _ctx.Render<RegistrationNotice>();
        Assert.That(cut.InvokeAsync(() => cut.Instance.Validate()).GetAwaiter().GetResult(), Is.True);
        Assert.That(cut.Instance.Confirmation, Is.Null);
        Assert.That(_api.Calls, Is.Zero);
    }

    [Test]
    public void Required_MustBeChecked_AndSendsExactlyDisplayedVersions()
    {
        _features.RegistrationNoticeRequired = true;
        var cut = _ctx.Render<RegistrationNotice>();
        Assert.That(cut.InvokeAsync(() => cut.Instance.Validate()).GetAwaiter().GetResult(), Is.False);
        Assert.That(cut.Instance.Confirmation, Is.Null);
        cut.Find("[data-registration-notice] button").Click();
        Assert.That(cut.Find("[role=dialog]").TextContent, Does.Contain("Celé zásady"));
        cut.Find("[data-registration-notice] input").Change(true);
        Assert.That(cut.InvokeAsync(() => cut.Instance.Validate()).GetAwaiter().GetResult(), Is.True);
        Assert.That(cut.Instance.Confirmation!.NoticeVersion, Is.EqualTo(7));
        Assert.That(cut.Instance.Confirmation!.PolicyVersion, Is.EqualTo(3));
    }

    [Test]
    public void LoadError_BlocksRegistrationUntilRetry()
    {
        _features.RegistrationNoticeRequired = true;
        _api.Fail = true;
        var cut = _ctx.Render<RegistrationNotice>();
        Assert.That(cut.InvokeAsync(() => cut.Instance.Validate()).GetAwaiter().GetResult(), Is.False);
        _api.Fail = false;
        cut.Find("[data-registration-notice-error] button").Click();
        Assert.That(cut.InvokeAsync(() => cut.Instance.Validate()).GetAwaiter().GetResult(), Is.False);
        cut.Find("[data-registration-notice] input").Change(true);
        Assert.That(cut.InvokeAsync(() => cut.Instance.Validate()).GetAwaiter().GetResult(), Is.True);
    }

    private sealed class NoticeClient : FakeTabormatApiClientBase
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public override Task<InstancePrivacyPolicyResponse> GetInstancePrivacyPolicyAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Fail) throw new HttpRequestException();
            return Task.FromResult(new InstancePrivacyPolicyResponse
            {
                Content = "Celé zásady", Version = 3,
                RegistrationNotice = "Seznámil/a jsem se se zásadami.", RegistrationNoticeVersion = 7
            });
        }
    }
}
