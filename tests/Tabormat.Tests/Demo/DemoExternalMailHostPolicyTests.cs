using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.Demo;

namespace Tabormat.Tests.Demo;

// The guard of the mail servers on the public demo (phase 6): no host passes, a public one neither, for every protocol, and the services word the refusal
// in Czech from its own reason.
[TestFixture]
public class DemoExternalMailHostPolicyTests
{
    private readonly DemoExternalMailHostPolicy _policy = new();

    [TestCase("smtp.seznam.cz", 587, MailProtocol.Smtp)]
    [TestCase("imap.gmail.com", 993, MailProtocol.Imap)]
    [TestCase("pop3.seznam.cz", 995, MailProtocol.Pop3)]
    [TestCase("8.8.8.8", 25, MailProtocol.Smtp)]
    [TestCase("127.0.0.1", 25, MailProtocol.Smtp)]
    public async Task EveryHost_IsRefusedForTheDemo(string host, int port, MailProtocol protocol)
    {
        var refusal = (await Assert.ThrowsAsync<MailHostNotAllowedException>(() => _policy.ValidateAsync(host, port, protocol)))!;

        Assert.That(refusal.Reason, Is.EqualTo(MailHostRejection.Demo));
    }

    [Test]
    public void TheRefusal_IsWordedForTheDemo_AndNeverRelaxed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MailHostRejectionTexts.For(MailHostRejection.Demo), Is.EqualTo("V ukázce se Tabormat k cizím serverům nepřipojuje."));
            Assert.That(MailHostRejectionTexts.For(MailHostRejection.Demo, MailProtocol.Imap), Is.EqualTo("V ukázce se Tabormat k cizím serverům nepřipojuje."));
            Assert.That(_policy.IsRelaxed, Is.False);
        });
    }
}
