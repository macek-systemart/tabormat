using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>The PDF "Kdo jak přijede" (D-145): the event, each direction with its options and the children in them; nothing a leader's sheet must not carry (D-146).</summary>
[TestFixture]
public class QuestPdfGeneratorTransportOverviewTests
{
    private QuestPdfGeneratorService _service = null!;

    [SetUp]
    public void SetUp() => _service = new QuestPdfGeneratorService(Mock.Of<ISpdQrCodeService>());

    private static TransportOverviewResponse Overview() => new()
    {
        CampName = "Letní tábor U Jezera 2026",
        StartDate = new DateTime(2026, 7, 1),
        EndDate = new DateTime(2026, 7, 14),
        ApplicationCount = 3,
        Groups =
        [
            new TransportOverviewGroup
            {
                Direction = TransportDirection.Outbound, Kind = TransportOverviewGroupKind.Option, Name = "Autobus z Prahy", Place = "Praha, Florenc", Time = new TimeOnly(7, 30),
                Children = [new TransportOverviewChild { LastName = "Novák", FirstName = "Jan", Age = 11, ParentPhone = "+420123456789" }],
            },
            new TransportOverviewGroup
            {
                Direction = TransportDirection.Return, Kind = TransportOverviewGroupKind.Own, Name = TransportLabels.Own,
                Children = [new TransportOverviewChild { LastName = "Nová", FirstName = "Eva", Age = 9 }],
            },
            new TransportOverviewGroup
            {
                Direction = TransportDirection.Return, Kind = TransportOverviewGroupKind.NotChosen, Name = TransportLabels.NotChosen,
                Children = [new TransportOverviewChild { LastName = "Starý", FirstName = "Petr" }],
            },
        ],
    };

    [Test]
    public void TheSheet_NamesTheEvent_TheDirections_TheOptions_AndTheChildren()
    {
        var text = PdfText.Of(_service.GenerateTransportOverviewPdf(Overview()));

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith("Kdo jak přijede"));
            Assert.That(text, Does.Contain("Letní tábor U Jezera 2026"));
            Assert.That(text, Does.Contain("Termín: 01.07.2026 – 14.07.2026, přihlášek: 3"));
            Assert.That(text, Does.Contain("Doprava na akci").And.Contain("Doprava z akce domů"));
            Assert.That(text, Does.Contain("Autobus z Prahy, 07:30 (1)"));
            Assert.That(text, Does.Contain("Místo: Praha, Florenc"));
            Assert.That(text, Does.Contain("Novák Jan, 11 let, tel. rodiče +420123456789"));
            Assert.That(text, Does.Contain($"{TransportLabels.Own} (1)").And.Contain($"{TransportLabels.NotChosen} (1)"));
            Assert.That(text, Does.Contain("Starý Petr"));
        });
    }

    [Test]
    public void ADirectionWithoutGroups_HasNoHeading()
    {
        var overview = Overview();
        overview.Groups.RemoveAll(g => g.Direction == TransportDirection.Outbound);

        var text = PdfText.Of(_service.GenerateTransportOverviewPdf(overview));

        Assert.That(text, Does.Not.Contain("Doprava na akci"));
    }
}
