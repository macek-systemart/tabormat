using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;
using Moq;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Plakát tábora (text z PDF): termín, místo, cena, kapacita, věk, popis, QR na přihlášku a pořadatel.</summary>
[TestFixture]
public class QuestPdfGeneratorPosterTests
{
    private static readonly byte[] FakePhotoPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVQI12NgAAIABQABNl7BcQAAAABJRU5ErkJggg==");

    private QuestPdfGeneratorService _service = null!;

    [SetUp]
    public void SetUp() => _service = new QuestPdfGeneratorService(Mock.Of<ISpdQrCodeService>());

    private static CampPosterPdfData FullPoster() => new()
    {
        CampName = "Letní tábor U Jezera 2026",
        StartDate = new DateTime(2026, 7, 1),
        EndDate = new DateTime(2026, 7, 14),
        Location = "Máchovo jezero, Doksy",
        Price = 8500m,
        Currency = "CZK",
        Capacity = 40,
        Description = "Dva týdny plné dobrodružství u Máchova jezera.",
        MinAge = 7,
        MaxAge = 15,
        PhotoBytes = FakePhotoPng,
        PublicUrl = "https://app.tabormat.cz/parent/camps/12345",
        OrganizerName = "Tábory s.r.o."
    };

    [Test]
    public void FullPoster_ShowsEveryDetailAndTheSignUpQrCode()
    {
        var text = PdfText.Of(_service.GenerateCampPosterPdf(FullPoster()));

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith("Letní tábor U Jezera 2026"));
            Assert.That(text, Does.Contain("Termín: 01.07.2026 – 14.07.2026"));
            Assert.That(text, Does.Contain("Místo: Máchovo jezero, Doksy"));
            // Tři políčka vedle sebe: popisky v jednom řádku, hodnoty pod nimi.
            Assert.That(text, Does.Contain("Cena Kapacita Věk 8 500 Kč 40 míst 7–15 let"));
            Assert.That(text, Does.Contain("O táboře Dva týdny plné dobrodružství u Máchova jezera."));
            Assert.That(text, Does.Contain("Naskenujte QR kód pro více informací a přihlášení"));
            Assert.That(text, Does.Contain("Pořádá: Tábory s.r.o."));
            Assert.That(text, Does.Not.Contain("CZK"));
        });
    }

    // Věkové rozmezí: obě meze, jen jedna, nebo žádná (pak se políčko Věk nezobrazí).
    [TestCase(6, 12, "Věk 8 500 Kč 40 míst 6–12 let")]
    [TestCase(10, null, "Věk 8 500 Kč 40 míst od 10 let")]
    [TestCase(null, 8, "Věk 8 500 Kč 40 míst do 8 let")]
    // The noun agrees like in the app (PluralForms, D-070): „3–4 let“ and „od 1 let“ before.
    [TestCase(3, 4, "Věk 8 500 Kč 40 míst 3–4 roky")]
    [TestCase(1, null, "Věk 8 500 Kč 40 míst od 1 roku")]
    [TestCase(null, 1, "Věk 8 500 Kč 40 míst do 1 roku")]
    public void AgeRange_IsShownAsWritten(int? minAge, int? maxAge, string expected)
    {
        var data = FullPoster();
        data.MinAge = minAge;
        data.MaxAge = maxAge;

        Assert.That(PdfText.Of(_service.GenerateCampPosterPdf(data)), Does.Contain(expected));
    }

    // Volitelné údaje chybí: plakát se vykreslí bez jejich řádků (bez fotky, místa, popisu, věku, QR a pořadatele).
    [Test]
    public void MinimalPoster_OmitsTheMissingSections()
    {
        var data = new CampPosterPdfData
        {
            CampName = "Příměstský tábor",
            StartDate = new DateTime(2026, 8, 1),
            EndDate = new DateTime(2026, 8, 7),
            Price = 1234567m,
            Capacity = 20
        };

        var text = PdfText.Of(_service.GenerateCampPosterPdf(data));

        Assert.That(text, Does.Contain("Termín: 01.08.2026 – 07.08.2026"));
        Assert.That(text, Does.Contain("Cena Kapacita 1 234 567 Kč 20 míst"));
        Assert.That(text, Does.Not.Contain("Místo:").And.Not.Contain("Věk").And.Not.Contain("O táboře")
            .And.Not.Contain("Naskenujte").And.Not.Contain("Pořádá"));
    }

    // A price with haléře reads like in the app („4 500,50 Kč“, CzechFormat.Price), it was rounded to „4 501 CZK“.
    [Test]
    public void PriceWithHalere_KeepsThem()
    {
        var data = FullPoster();
        data.Price = 4500.50m;

        Assert.That(PdfText.Of(_service.GenerateCampPosterPdf(data)), Does.Contain("Cena Kapacita Věk 4 500,50 Kč 40 míst"));
    }

    // D-051: a one-day event shows its day once, not "01.07.2026 – 01.07.2026".
    [Test]
    public void OneDayEvent_ShowsTheSingleDate()
    {
        var data = FullPoster();
        data.StartDate = new DateTime(2026, 7, 1);
        data.EndDate = new DateTime(2026, 7, 1);

        var text = PdfText.Of(_service.GenerateCampPosterPdf(data));

        Assert.That(text, Does.Contain("Termín: 01.07.2026 Místo: Máchovo jezero, Doksy"));
        Assert.That(text, Does.Not.Contain("01.07.2026 – 01.07.2026"));
    }

    // D-045: a free event says „Zdarma“ like the app, not „0 Kč“.
    [Test]
    public void FreeEvent_ShowsZdarma()
    {
        var data = FullPoster();
        data.Price = 0;

        var text = PdfText.Of(_service.GenerateCampPosterPdf(data));

        Assert.That(text, Does.Contain("Cena Kapacita Věk Zdarma 40 míst 7–15 let"));
        Assert.That(text, Does.Not.Contain("0 Kč"));
    }

    // The description is about the event of its type: a one-day "Jiná akce" is not a camp.
    [TestCase(EventType.Camp, "O táboře")]
    [TestCase(EventType.Training, "O soustředění")]
    [TestCase(EventType.Other, "O akci")]
    public void DescriptionHeading_NamesTheTypeOfTheEvent(EventType eventType, string heading)
    {
        var data = FullPoster();
        data.EventType = eventType;

        Assert.That(PdfText.Of(_service.GenerateCampPosterPdf(data)), Does.Contain($"{heading} Dva týdny plné dobrodružství"));
    }

    [Test]
    public void EmptyPhoto_IsSkipped()
    {
        var data = FullPoster();
        data.PhotoBytes = [];

        Assert.That(PdfText.Of(_service.GenerateCampPosterPdf(data)), Does.StartWith("Letní tábor U Jezera 2026"));
    }
}
