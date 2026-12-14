using System.Text.RegularExpressions;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// Every e-mail an organizer sends to a parent takes its sender side from <c>IOrganizerMailIdentityService</c> (D-088, D-097): From, Reply-To and the
/// organizer, whose own SMTP server the dispatcher uses. A place that copies the Reply-To but forgets the organizer would silently send through the
/// SMTP server of the instance whatever the organizer set, so the places are held together here: where an e-mail takes <c>ReplyToName</c> from an
/// identity it takes <c>OrganizerId</c> from the same one, on the next line.
/// </summary>
[TestFixture]
public partial class OrganizerMailIdentityUsageTests
{
    private static readonly string[] Services =
    [
        "ApplicationLifecycleService", "ApplicationDocumentService", "BulkEmailService", "InvoiceDeliveryService", "InvoicePaymentService", "InboxReplyService", "ParentNoticeMailer", "WaitlistService"
    ];

    [GeneratedRegex(@"^\s*ReplyToName = (?<identity>\w+)\.ReplyToName,\s*\r?\n\s*OrganizerId = \k<identity>\.OrganizerId,\s*$", RegexOptions.Multiline)]
    private static partial Regex WithTransport();

    [GeneratedRegex(@"ReplyToName = \w+\.ReplyToName,")]
    private static partial Regex WithoutTransport();

    [TestCaseSource(nameof(Services))]
    public void EveryEmailThatTakesTheReplyToOfAnIdentity_AlsoTakesItsOrganizer(string service)
    {
        var source = File.ReadAllText(RepositoryFiles.Find($"src/Tabormat.Application/Services/{service}.cs"));

        Assert.That(WithoutTransport().Matches(source), Is.Not.Empty, "the service still takes an identity");
        Assert.That(WithTransport().Matches(source), Has.Count.EqualTo(WithoutTransport().Matches(source).Count));
    }

    [Test]
    public void TheFifteenPlacesOfTheOrganizersEmails_AreAllCovered()
    {
        var total = Services.Sum(s => WithTransport().Matches(File.ReadAllText(RepositoryFiles.Find($"src/Tabormat.Application/Services/{s}.cs"))).Count);

        // A new e-mail of the organizer to a parent is a new place: it takes the identity, and this number and the list above are updated with it.
        Assert.That(total, Is.EqualTo(15));
    }

    [Test]
    public void NoOtherServiceBuildsAnEmailFromAnIdentity()
    {
        var others = Directory.GetFiles(Path.GetDirectoryName(RepositoryFiles.Find("src/Tabormat.Application/Services/BulkEmailService.cs"))!, "*.cs")
            .Where(f => !Services.Contains(Path.GetFileNameWithoutExtension(f)) && Path.GetFileNameWithoutExtension(f) != "OrganizerMailIdentityService")
            .Where(f => WithoutTransport().IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName);

        Assert.That(others, Is.Empty, "a service that sends the organizer's e-mail is added to the list of this test");
    }
}
