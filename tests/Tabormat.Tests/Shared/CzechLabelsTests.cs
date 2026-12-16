using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Shared;

/// <summary>
/// D-055: one Czech word per enum value for the UI (badges, selects, details), PDFs, e-mails, exports and API messages.
/// Moved from the frontend (audit A22) and the server's exports, whose words differed („Poručník“, „Čeká na dokončení“,
/// „Schválená“); every value has exactly one word now.
/// </summary>
[TestFixture]
public class CzechLabelsTests
{
    [TestCase(Gender.Male, "Chlapec")]
    [TestCase(Gender.Female, "Dívka")]
    [TestCase(Gender.Other, "Jiné")]
    public void ForGender_OfTheEnum_IsTheSameWord(Gender gender, string expected)
    {
        Assert.Multiple(() =>
        {
            Assert.That(CzechLabels.ForGender(gender), Is.EqualTo(expected));
            Assert.That(CzechLabels.ForGender((Gender?)null), Is.Null);
        });
    }

    [TestCase(Relationship.Mother, "Matka")]
    [TestCase(Relationship.Father, "Otec")]
    [TestCase(Relationship.Guardian, "Zákonný zástupce")]
    [TestCase(Relationship.Other, "Jiné")]
    public void ForRelationship_IsTheWordOfTheWizardTheDetailThePrintFormAndTheExports(Relationship relationship, string expected)
    {
        Assert.Multiple(() =>
        {
            Assert.That(CzechLabels.ForRelationship(relationship), Is.EqualTo(expected));
            Assert.That(CzechLabels.ForRelationship((Relationship?)null), Is.Null);
        });
    }

    // The organizer picks the type by this word and reads the same one in the list of the questions.
    [Test]
    public void ForCustomFieldType_HasItsOwnWordForEveryType()
    {
        var words = Enum.GetValues<CustomFieldType>().Select(type => CzechLabels.ForCustomFieldType(type)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(words, Has.None.Null);
            Assert.That(words, Is.Unique);
            Assert.That(CzechLabels.ForCustomFieldType(CustomFieldType.MultiSelect), Is.EqualTo("Výběr (více)"));
            Assert.That(CzechLabels.ForCustomFieldType(null), Is.Null);
        });
    }

    [TestCase(ApplicationStatus.New, "Nová")]
    [TestCase(ApplicationStatus.PendingCompletion, "Čeká na doplnění")]
    [TestCase(ApplicationStatus.Approved, "Schváleno")]
    [TestCase(ApplicationStatus.Rejected, "Zamítnuto")]
    [TestCase(ApplicationStatus.Cancelled, "Zrušeno")]
    [TestCase(ApplicationStatus.Waitlisted, "Náhradník")]
    public void ForApplicationStatus_IsTheBadgesWord(ApplicationStatus status, string expected)
    {
        Assert.That(CzechLabels.ForApplicationStatus(status), Is.EqualTo(expected));
    }

    // D-128: a substitute with the place in the line; without a known place just the status word.
    [TestCase(1, "Náhradník — pořadí 1")]
    [TestCase(27, "Náhradník — pořadí 27")]
    [TestCase(null, "Náhradník")]
    public void ForWaitlisted_SaysThePlaceInTheLine(int? position, string expected) =>
        Assert.That(CzechLabels.ForWaitlisted(position), Is.EqualTo(expected));

    [TestCase(WaitlistOfferStatus.Pending, "Čeká na odpověď")]
    [TestCase(WaitlistOfferStatus.Accepted, "Přijato")]
    [TestCase(WaitlistOfferStatus.Declined, "Odmítnuto")]
    [TestCase(WaitlistOfferStatus.Expired, "Vypršelo")]
    [TestCase(WaitlistOfferStatus.Cancelled, "Zrušeno")]
    public void ForWaitlistOfferStatus_IsOneWordPerState(WaitlistOfferStatus status, string expected)
    {
        Assert.Multiple(() =>
        {
            Assert.That(CzechLabels.ForWaitlistOfferStatus(status), Is.EqualTo(expected));
            Assert.That(CzechLabels.ForWaitlistOfferStatus(null), Is.Null);
        });
    }

    [Test]
    public void ForApplicationStatus_OfAValueOutsideTheEnum_IsNull()
    {
        Assert.That(CzechLabels.ForApplicationStatus((ApplicationStatus)99), Is.Null);
        Assert.That(CzechLabels.ForApplicationStatus((ApplicationStatus?)null), Is.Null);
    }

    [TestCase(InvoiceStatus.Draft, "Koncept")]
    [TestCase(InvoiceStatus.Issued, "Vystaveno")]
    [TestCase(InvoiceStatus.Sent, "Odesláno")]
    [TestCase(InvoiceStatus.Paid, "Uhrazeno")]
    [TestCase(InvoiceStatus.Overdue, "Po splatnosti")]
    [TestCase(InvoiceStatus.Cancelled, "Stornováno")]
    public void ForInvoiceStatus_IsTheBadgesAndTheExportsWord(InvoiceStatus status, string expected)
    {
        Assert.That(CzechLabels.ForInvoiceStatus(status), Is.EqualTo(expected));
    }

    [Test]
    public void EveryEnumValue_HasAWord()
    {
        Assert.Multiple(() =>
        {
            foreach (var value in Enum.GetValues<Gender>())
                Assert.That(CzechLabels.ForGender(value), Is.Not.Null, value.ToString());
            foreach (var value in Enum.GetValues<Relationship>())
                Assert.That(CzechLabels.ForRelationship(value), Is.Not.Null, value.ToString());
            foreach (var value in Enum.GetValues<ApplicationStatus>())
                Assert.That(CzechLabels.ForApplicationStatus(value), Is.Not.Null, value.ToString());
            foreach (var value in Enum.GetValues<InvoiceStatus>())
                Assert.That(CzechLabels.ForInvoiceStatus(value), Is.Not.Null, value.ToString());
        });
    }
}
