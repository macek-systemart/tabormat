using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

// Security review 2026-11-25 (zip slip): the child's name is free text from the parent and used to be copied verbatim
// into the name of the PDF inside the print forms ZIP, so "../../x" could make an archive tool write outside the target
// folder on the organizer's computer.
[TestFixture]
public class PrintFormEntryNameTests
{
    private static readonly Guid ApplicationId = new("11111111-2222-3333-4444-555555555555");

    [Test]
    public void OrdinaryName_KeepsLettersWithDiacritics()
    {
        Assert.That(ParticipantExportService.PrintFormEntryName("Tomáš", "Novák", ApplicationId),
            Is.EqualTo("prihlaska_Tomáš_Novák_11111111222233334444555555555555.pdf"));
    }

    [Test]
    public void SpacesAndHyphens_BecomeOneHyphen()
    {
        Assert.That(ParticipantExportService.PrintFormEntryName(" Anna  Marie ", "Nová - Svobodová", ApplicationId),
            Is.EqualTo("prihlaska_Anna-Marie_Nová-Svobodová_11111111222233334444555555555555.pdf"));
    }

    [TestCase("../../../etc", "passwd")]
    [TestCase("..\\..\\Windows", "System32")]
    [TestCase("C:", "/tmp/x")]
    [TestCase(".", "..")]
    public void PathLikeName_CannotLeaveTheArchiveFolder(string firstName, string lastName)
    {
        var name = ParticipantExportService.PrintFormEntryName(firstName, lastName, ApplicationId);

        Assert.Multiple(() =>
        {
            Assert.That(name, Does.Not.Contain("/").And.Not.Contain("\\").And.Not.Contain(":"));
            Assert.That(name, Does.Not.Contain(".."));
            Assert.That(name, Does.StartWith("prihlaska_").And.EndWith("_11111111222233334444555555555555.pdf"));
            Assert.That(name.Count(c => c == '.'), Is.EqualTo(1), "jediná tečka je přípona .pdf");
        });
    }

    [Test]
    public void EmptyOrSymbolOnlyName_FallsBackToAPlaceholder()
    {
        Assert.That(ParticipantExportService.PrintFormEntryName(null, "***", ApplicationId),
            Is.EqualTo("prihlaska_dite_dite_11111111222233334444555555555555.pdf"));
    }

    [Test]
    public void VeryLongName_IsCappedPerPart()
    {
        var name = ParticipantExportService.PrintFormEntryName(new string('a', 300), "Novák", ApplicationId);

        Assert.That(name, Is.EqualTo($"prihlaska_{new string('a', 50)}_Novák_11111111222233334444555555555555.pdf"));
    }
}
