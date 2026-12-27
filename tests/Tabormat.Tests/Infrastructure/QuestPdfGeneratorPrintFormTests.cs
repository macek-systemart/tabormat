using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;
using Moq;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Tisková přihláška (text z PDF): údaje dítěte a zástupců, rodné číslo jen když je předané, souhlasy.</summary>
[TestFixture]
public class QuestPdfGeneratorPrintFormTests
{
    private QuestPdfGeneratorService _service = null!;

    [SetUp]
    public void SetUp() => _service = new QuestPdfGeneratorService(Mock.Of<ISpdQrCodeService>());

    private string Text(PrintFormPdfData data) => PdfText.Of(_service.GeneratePrintFormPdf(data));

    [Test]
    public void SubmittedConsentSectionsReplaceTheFixedListAndIncludeEveryRevision()
    {
        var data = FullForm();
        data.ConsentSections =
        [
            new("Souhlasy – první podání", [new("Storno", "Ne, verze 1"), new("Znění", "Ukázka první verze.")]),
            new("Souhlasy – doplnění", [new("Storno", "Ano, povinné, verze 2"), new("Znění", "Ukázka druhé verze.")]),
        ];
        var text = Text(data);
        Assert.That(text, Does.Contain("Storno: Ne, verze 1").And.Contain("Ukázka první verze."));
        Assert.That(text, Does.Contain("Storno: Ano, povinné, verze 2").And.Contain("Ukázka druhé verze."));
        Assert.That(text, Does.Not.Contain("Souhlas s podmínkami"));
    }

    [Test]
    public void ParentForm_PrintsTheCurrentValuesAndPragueSubmissionTime_WithoutASignatureLine()
    {
        var data = FullForm();
        var pdf = _service.GenerateParentApplicationFormPdf(new(data.CampName, data.OrganizerName, data.CampStartDate, data.CampEndDate, data.SubmittedAt,
            [new("Dítě", [new("Jméno a příjmení", "Jan Novák")]), new("Doprava a předání dítěte", [new("Cesta tam", "Vlak, 08:15")])]));

        var text = PdfText.Of(pdf);
        Assert.That(text, Does.Contain("Vyplněná přihláška").And.Contain("Aktuálně uložené údaje").And.Contain(data.CampName));
        Assert.That(text, Does.Contain("Jan Novák").And.Contain("Vlak, 08:15").And.Contain("01.05.2026 10:32").And.Not.Contain("Podpis"));
    }

    [Test]
    public void EveryConsentToSign_HasItsOwnLastPageWithTheChildTheWordingAndASignature()
    {
        var data = FullForm();
        var pages = PdfText.Pages(_service.GeneratePrintFormPdf(data)).Count;
        data.ConsentsToSign =
        [
            new("a", ApplicationFieldMode.Optional, "Fotografie", "Ukázkový souhlas s focením.", "Ukázkový souhlas s focením.", 1),
            new("b", ApplicationFieldMode.Optional, "Koupání", "Ukázkový souhlas s koupáním.", "Ukázkové celé znění o koupání.", 1),
        ];

        var signed = PdfText.Pages(_service.GeneratePrintFormPdf(data)).Skip(pages).ToList();

        Assert.That(signed, Has.Count.EqualTo(2));
        Assert.That(signed, Has.All.Contains("Letní tábor Sluníčko 2026").And.All.Contains("Dítě: Jan Novák, datum narození 15.06.2015")
            .And.All.Contains("Podpis zákonného zástupce Datum"));
        Assert.That(signed[0], Does.Contain("Fotografie Dítě:").And.Contain("Ukázkový souhlas s focením. Podpis"), "the same wording is printed once");
        Assert.That(signed[1], Does.Contain("Ukázkový souhlas s koupáním. Ukázkové celé znění o koupání."));
    }

    [Test]
    public void ConsentToSign_WithTheLongestWording_KeepsTheChildAndTheConsentOnThePageWithTheSignature()
    {
        var data = FullForm();
        var pages = PdfText.Pages(_service.GeneratePrintFormPdf(data)).Count;
        var text = string.Concat(Enumerable.Repeat("Ukázkové dlouhé znění souhlasu. ", 320))[..10_000];
        data.ConsentsToSign = [new("a", ApplicationFieldMode.Optional, "Fotografie", "Ukázkový popisek.", text, 1)];

        var signed = PdfText.Pages(_service.GeneratePrintFormPdf(data)).Skip(pages).ToList();

        Assert.That(signed, Has.Count.GreaterThan(1));
        Assert.That(signed, Has.All.Contains("Fotografie Dítě: Jan Novák"));
        Assert.That(signed[^1], Does.Contain("Podpis zákonného zástupce Datum"));
    }

    private static PrintFormPdfData FullForm() => new()
    {
        CampName = "Letní tábor Sluníčko 2026",
        CampStartDate = new DateTime(2026, 7, 1),
        CampEndDate = new DateTime(2026, 7, 14),
        CampLocation = "Lipno nad Vltavou",
        OrganizerName = "Tábory s.r.o.",
        OrganizerContactEmail = "info@tabory.cz",
        OrganizerContactPhone = "+420 123 456 789",
        ChildFirstName = "Jan",
        ChildLastName = "Novák",
        ChildDateOfBirth = new DateTime(2015, 6, 15),
        ChildGender = "Chlapec",
        ChildNationality = "CZ",
        ChildBirthNumber = "150615/1234",
        ChildHealthInsuranceCompanyName = "VZP ČR",
        ChildHealthRestrictions = "Alergie na ořechy",
        PrimaryGuardianFirstName = "Marie",
        PrimaryGuardianLastName = "Nováková",
        PrimaryGuardianRelationship = "Matka",
        PrimaryGuardianEmail = "marie@novak.cz",
        PrimaryGuardianPhone = "+420 987 654 321",
        PrimaryGuardianAddress = "Hlavní 123, Praha 1, 110 00",
        HasSecondaryGuardian = true,
        SecondaryGuardianFirstName = "Petr",
        SecondaryGuardianLastName = "Novák",
        SecondaryGuardianRelationship = "Otec",
        SecondaryGuardianEmail = "petr@novak.cz",
        SecondaryGuardianPhone = "+420 111 222 333",
        DataProcessingConsent = true,
        DataProcessingConsentAt = new DateTime(2026, 5, 1, 8, 30, 0, DateTimeKind.Utc),
        CampTermsConsent = true,
        CampTermsConsentAt = new DateTime(2026, 5, 1, 8, 31, 0, DateTimeKind.Utc),
        OrganizerPrivacyPolicyConsent = true,
        OrganizerPrivacyPolicyConsentAt = new DateTime(2026, 5, 1, 8, 31, 0, DateTimeKind.Utc),
        OrganizerPrivacyPolicyVersion = 3,
        ParentNote = "Prosím o vegetariánskou stravu.",
        CustomFields = [new() { Label = "Plavec", Value = "Ano" }, new() { Label = "Velikost trička", Value = "M" }],
        SubmittedAt = new DateTime(2026, 5, 1, 8, 32, 0, DateTimeKind.Utc)
    };

    private static PrintFormPdfData MinimalForm() => new()
    {
        CampName = "Příměstský tábor",
        CampStartDate = new DateTime(2026, 8, 3),
        CampEndDate = new DateTime(2026, 8, 7),
        OrganizerName = "Spolek Jiskra",
        ChildFirstName = "Eliška",
        ChildLastName = "Malá",
        ChildDateOfBirth = new DateTime(2016, 1, 1),
        PrimaryGuardianFirstName = "Jana",
        PrimaryGuardianLastName = "Malá",
        PrimaryGuardianEmail = "jana@example.com",
        PrimaryGuardianPhone = "777123456"
    };

    [Test]
    public void FullForm_ShowsChildGuardiansConsentsCustomFieldsAndSubmission()
    {
        var text = Text(FullForm());

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith("Tisková přihláška Letní tábor Sluníčko 2026 Termín: 01.07.2026 – 14.07.2026 Místo: Lipno nad Vltavou"));
            Assert.That(text, Does.Contain("Pořadatel: Tábory s.r.o. E-mail: info@tabory.cz Telefon: +420 123 456 789"));
            Assert.That(text, Does.Contain("Dítě Jan Novák Datum narození: 15.06.2015 Pohlaví: Chlapec Rodné číslo: 150615/1234"));
            Assert.That(text, Does.Contain("Zdravotní pojišťovna: VZP ČR Zdravotní omezení: Alergie na ořechy"));
            Assert.That(text, Does.Contain("Zákonný zástupce Marie Nováková Vztah: Matka E-mail: marie@novak.cz"));
            Assert.That(text, Does.Contain("Druhý zákonný zástupce Petr Novák Vztah: Otec"));
            Assert.That(text, Does.Contain("Souhlas se zpracováním osobních údajů: Ano (01.05.2026 10:30)"));
            Assert.That(text, Does.Contain("Souhlas se zásadami ochrany osobních údajů pořadatele (verze 3): Ano (01.05.2026 10:31)"));
            Assert.That(text, Does.Not.Contain("platformou"), "the parent consents to the policy of the organizer only");
            Assert.That(text, Does.Contain("Poznámka rodiče: Prosím o vegetariánskou stravu."));
            Assert.That(text, Does.Contain("Vlastní pole Plavec: Ano Velikost trička: M"));
            Assert.That(text, Does.Contain("Přihláška odeslána: 01.05.2026 10:32"));
        });
    }

    // D-051: the print form of a one-day event shows its day once.
    [Test]
    public void OneDayEvent_ShowsTheSingleDate()
    {
        var data = FullForm();
        data.CampStartDate = new DateTime(2026, 7, 1);
        data.CampEndDate = new DateTime(2026, 7, 1);

        Assert.That(Text(data), Does.StartWith("Tisková přihláška Letní tábor Sluníčko 2026 Termín: 01.07.2026 Místo: Lipno nad Vltavou"));
    }

    // GDPR: rodné číslo plní aplikační vrstva jen adminovi nebo když ho tábor vyžaduje; PDF ho tiskne, jen když je
    // předané — jinak se v dokumentu neobjeví ani popisek.
    [TestCase("150615/1234", true)]
    [TestCase(null, false)]
    [TestCase("", false)]
    public void BirthNumber_IsPrintedOnlyWhenProvided(string? birthNumber, bool printed)
    {
        var data = FullForm();
        data.ChildBirthNumber = birthNumber;

        var text = Text(data);

        Assert.That(text.Contains("Rodné číslo"), Is.EqualTo(printed));
        Assert.That(text.Contains("150615/1234"), Is.EqualTo(printed));
    }

    // Odmítnutý nebo neudělený souhlas je „Ne“ bez data.
    [Test]
    public void ConsentsNotGiven_AreShownAsNoWithoutDate()
    {
        var text = Text(MinimalForm());

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Souhlas se zpracováním osobních údajů: Ne Souhlas s podmínkami tábora: Ne"));
            Assert.That(text, Does.Contain("Souhlas se zásadami ochrany osobních údajů pořadatele: Ne"));
            Assert.That(text, Does.Not.Contain("platformou"));
        });
    }

    // B-233, D-092: the consent line names the type of the event in the genitive after „s podmínkami“.
    [TestCase(EventType.Camp, "Souhlas s podmínkami tábora: Ano")]
    [TestCase(EventType.Training, "Souhlas s podmínkami soustředění: Ano")]
    [TestCase(EventType.Other, "Souhlas s podmínkami akce: Ano")]
    public void TermsConsentLine_NamesTheEventByItsType(EventType eventType, string expected)
    {
        var data = FullForm();
        data.EventType = eventType;

        Assert.That(Text(data), Does.Contain(expected));
    }

    // D-055: „Státní občanství“ is the country's Czech name; a stored code outside the ISO list stays as the code.
    [TestCase("UA", "Státní občanství: Ukrajina")]
    [TestCase("XK", "Státní občanství: XK")]
    public void Citizenship_IsTheCountrysCzechName(string code, string expected)
    {
        var data = MinimalForm();
        data.ChildNationality = code;

        Assert.That(Text(data), Does.Contain(expected));
    }

    // Volitelné části chybí: bez druhého zástupce, vlastních polí, data odeslání, místa a kontaktů pořadatele.
    [Test]
    public void MinimalForm_OmitsTheMissingSections()
    {
        var text = Text(MinimalForm());

        Assert.That(text, Does.Contain("Dítě Eliška Malá Datum narození: 01.01.2016 Státní občanství: Česká republika"));
        Assert.That(text, Does.Not.Contain("Druhý zákonný zástupce").And.Not.Contain("Vlastní pole")
            .And.Not.Contain("Přihláška odeslána").And.Not.Contain("Místo:").And.Not.Contain("Pohlaví")
            .And.Not.Contain("Poznámka rodiče"));
    }

    // Akce, která se neptá na nic navíc: jméno dítěte a e-mail účtu, bez prázdných řádků a popisků.
    [Test]
    public void FormOfAnEventThatAsksForNothing_HasTheChildAndTheContact_AndNoEmptyLabels()
    {
        var data = MinimalForm();
        (data.ChildDateOfBirth, data.ChildNationality) = (null, null);
        (data.PrimaryGuardianFirstName, data.PrimaryGuardianLastName, data.PrimaryGuardianPhone) = ("", "", "");

        var text = Text(data);

        Assert.That(text, Does.Contain("Dítě Eliška Malá Kontakt E-mail: jana@example.com"));
        Assert.That(text, Does.Not.Contain("Datum narození").And.Not.Contain("Státní občanství").And.Not.Contain("ákonný zástupce").And.Not.Contain("ákonného zástupce")
            .And.Not.Contain("Telefon").And.Not.Contain("0001").And.Not.Contain("—").And.Not.Contain(": :"));
    }

    [Test]
    public void SecondaryGuardian_HasHisAddress()
    {
        var data = FullForm();
        data.SecondaryGuardianAddress = "Lipová 2, Tábor";

        Assert.That(Text(data), Does.Contain("Lipová 2, Tábor"));
    }

    // Regrese: časy souhlasů a odeslání (v DB v UTC) se tiskly v UTC, tedy o 1–2 hodiny jinak, než je rodič
    // viděl a odeslal. Tiskne se pražský čas (zimní i letní offset).
    [Test]
    public void GeneratePrintFormPdf_Timestamps_ArePrintedInPragueTime()
    {
        var data = FullForm();
        data.DataProcessingConsentAt = new DateTime(2026, 1, 15, 8, 30, 0, DateTimeKind.Utc);
        data.CampTermsConsentAt = new DateTime(2026, 7, 1, 8, 30, 0, DateTimeKind.Utc);
        data.SubmittedAt = new DateTime(2026, 7, 1, 22, 15, 0, DateTimeKind.Utc);

        var text = Text(data);

        Assert.That(text, Does.Contain("Souhlas se zpracováním osobních údajů: Ano (15.01.2026 09:30)"));
        Assert.That(text, Does.Contain("Souhlas s podmínkami tábora: Ano (01.07.2026 10:30)"));
        Assert.That(text, Does.Contain("Přihláška odeslána: 02.07.2026 00:15"));
    }
}
