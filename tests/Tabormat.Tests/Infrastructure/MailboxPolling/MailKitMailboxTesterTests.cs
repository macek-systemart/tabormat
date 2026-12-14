using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>The budget of the test of an organizer's own mailbox (E5, D-100): the test is a request, and the reverse proxy in front of the API ends a request after 60 s.</summary>
[TestFixture]
public class MailKitMailboxTesterTests
{
    // nginx proxy_read_timeout is 60 s unless set: a test that ran into it would answer 504 and say nothing about what was wrong with the mailbox.
    [Test]
    public void TheWholeTest_EndsBeforeTheReverseProxyGivesUp()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MailKitMailboxTester.TotalTimeout, Is.LessThan(TimeSpan.FromSeconds(60)));
            Assert.That(MailKitMailboxTester.TotalTimeout, Is.EqualTo(MailKitOwnSmtpTester.TotalTimeout), "the same budget as the test of the own SMTP, and the same words in the page");
        });
    }
}
