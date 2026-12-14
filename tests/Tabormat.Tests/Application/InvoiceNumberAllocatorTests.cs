using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

// D-054 (and D-017, D-067): the allocator is the only place that creates the number and the VS of an invoice to a parent.
// The counters are mocked here; their atomicity and the unique index are covered on PostgreSQL (InvoiceNumberingTests).
[TestFixture]
public class InvoiceNumberAllocatorTests
{
    private static readonly DateTime IssueDate2026 = new(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);

    private Mock<IInvoiceRepository> _invoices = null!;
    private InvoiceNumberAllocator _allocator = null!;
    private Camp _camp = null!;
    private List<string> _storedNumbers = null!;
    private readonly List<(string Key, int Minimum)> _reservations = [];
    private int _counter;

    [SetUp]
    public void SetUp()
    {
        _invoices = new Mock<IInvoiceRepository>();
        _allocator = new InvoiceNumberAllocator(_invoices.Object);
        _camp = TestEntities.CampWithOrganizer(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _storedNumbers = [];
        _reservations.Clear();
        _counter = 0;

        // A counter that behaves like the database row: last + 1, at least the minimum.
        _invoices
            .Setup(r => r.ReserveCounterValueAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, Task<int>>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<CancellationToken, Task<int>> _, int minimum, CancellationToken _) =>
            {
                _reservations.Add((key, minimum));
                _counter = Math.Max(_counter + 1, minimum);
                return _counter;
            });
        _invoices
            .Setup(r => r.GetInvoiceNumbersOfOrganizerAsync(_camp.OrganizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _storedNumbers.ToList());
        _invoices
            .Setup(r => r.InvoiceNumberExistsAsync(_camp.OrganizerId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, string number, CancellationToken _) => _storedNumbers.Contains(number));
    }

    private string OrganizerKey(int? year) => year is null
        ? $"series:org:{_camp.OrganizerId:N}"
        : $"series:org:{_camp.OrganizerId:N}:{year}";

    [Test]
    public async Task AllocateGenerated_DefaultTemplate_NumbersFromTheOrganizersSeriesOfTheYear()
    {
        var (allocation, error, _) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(error, Is.Null);
        Assert.That(allocation, Is.EqualTo(new InvoiceNumberAllocation("20260001", "20260001")));
        Assert.That(_reservations.Single(), Is.EqualTo((OrganizerKey(2026), 1)));
    }

    // D-054 bod 4: a template with a year has a counter per year (it starts again from 1); without a year one counter
    // continues across years.
    [TestCase("{RRRR}{NNNN}", 2026, 2027, false)]
    [TestCase("FV{NNNNN}", 2026, 2027, true)]
    public async Task AllocateGenerated_CounterKey_IsPerYearOnlyWhenTheTemplateHasAYear(
        string template, int firstYear, int secondYear, bool sameCounter)
    {
        _camp.Organizer.InvoiceNumberTemplate = template;

        await _allocator.AllocateGeneratedAsync(_camp, new DateTime(firstYear, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        await _allocator.AllocateGeneratedAsync(_camp, new DateTime(secondYear, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        Assert.That(_reservations[0].Key == _reservations[1].Key, Is.EqualTo(sameCounter));
        Assert.That(_reservations[0].Key, Is.EqualTo(sameCounter ? OrganizerKey(null) : OrganizerKey(firstYear)));
    }

    // The counter of a series used for the first time continues after the highest stored number of exactly that series
    // (a legacy INV-… number or a number of another year does not count).
    [Test]
    public async Task AllocateGenerated_NewCounter_IsSeededFromTheHighestNumberOfTheSeries()
    {
        _storedNumbers.AddRange(["20260041", "INV-2026-00099", "20250077", "FV-20260100"]);
        Func<CancellationToken, Task<int>>? highestStored = null;
        _invoices
            .Setup(r => r.ReserveCounterValueAsync(OrganizerKey(2026), It.IsAny<Func<CancellationToken, Task<int>>>(), 1, It.IsAny<CancellationToken>()))
            .Callback((string _, Func<CancellationToken, Task<int>> seed, int _, CancellationToken _) => highestStored = seed)
            .ReturnsAsync(42);

        var (allocation, _, _) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(allocation!.InvoiceNumber, Is.EqualTo("20260042"));
        Assert.That(await highestStored!(CancellationToken.None), Is.EqualTo(41));
    }

    // D-054 bod 3: the organizer set the next number back; numbers already issued are skipped in one step, never repeated.
    [Test]
    public async Task AllocateGenerated_NumberAlreadyTaken_SkipsTheRunOfTakenNumbers()
    {
        _storedNumbers.AddRange(["20260001", "20260002", "20260003", "20260005"]);

        var (allocation, error, _) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(error, Is.Null);
        Assert.That(allocation!.InvoiceNumber, Is.EqualTo("20260004"));
        Assert.That(_reservations, Is.EqualTo(new[] { (OrganizerKey(2026), 1), (OrganizerKey(2026), 4) }));
    }

    [Test]
    public async Task AllocateGenerated_NoFreeNumberAfterManySkips_Returns409()
    {
        _invoices
            .Setup(r => r.InvoiceNumberExistsAsync(_camp.OrganizerId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var (allocation, error, statusCode) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(allocation, Is.Null);
        Assert.That(statusCode, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(InvoiceNumberAllocator.NoFreeNumberError));
        Assert.That(_reservations, Has.Count.EqualTo(InvoiceNumberAllocator.MaxSkips + 1));
    }

    [Test]
    public async Task AllocateGenerated_CampWithOwnSeries_UsesTheCampCounterTemplateAndCode()
    {
        _camp.InvoiceSeriesEnabled = true;
        _camp.InvoiceNumberTemplate = "{AKCE}{RR}{NNN}";
        _camp.InvoiceEventCode = "ZT";

        var (allocation, _, _) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(allocation, Is.EqualTo(new InvoiceNumberAllocation("ZT26001", "26001")));
        Assert.That(_reservations.Single().Key, Is.EqualTo($"series:camp:{_camp.Id:N}:2026"));
    }

    // {AKCE} may be in the organizer's template too: it renders the code of the invoiced camp.
    [Test]
    public async Task AllocateGenerated_OrganizerTemplateWithEventCode_RendersTheCampsCode()
    {
        _camp.Organizer.InvoiceNumberTemplate = "{AKCE}-{RRRR}{NNNN}";
        _camp.InvoiceEventCode = "LT";

        var (allocation, _, _) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(allocation!.InvoiceNumber, Is.EqualTo("LT-20260001"));
        Assert.That(_reservations.Single().Key, Is.EqualTo(OrganizerKey(2026)));
    }

    [Test]
    public async Task AllocateGenerated_TemplateWithEventCodeButCampWithout_Returns400WithoutReserving()
    {
        _camp.Organizer.InvoiceNumberTemplate = "{AKCE}-{RRRR}{NNNN}";

        var (allocation, error, statusCode) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(allocation, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InvoiceNumberTemplate.EventCodeMissingError));
        Assert.That(_reservations, Is.Empty);
    }

    // D-054 bod 5: more than 10 digits in the number → YY + 8 digits from the counter of the year.
    [Test]
    public async Task AllocateGenerated_NumberWithMoreThanTenDigits_GetsTheGeneratedVariableSymbol()
    {
        _camp.Organizer.InvoiceNumberTemplate = "{RRRR}{RRRR}{NNNNNN}";
        _invoices.Setup(r => r.ReserveVariableSymbolSequenceAsync(2026, It.IsAny<CancellationToken>())).ReturnsAsync(7);

        var (allocation, _, _) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(allocation, Is.EqualTo(new InvoiceNumberAllocation("20262026000001", "2600000007")));
    }

    // The VS must tell the organizer's payments apart: a generated symbol already used by an active invoice (e.g. an
    // uploaded one) is skipped (B-016).
    [Test]
    public async Task AllocateGenerated_VariableSymbolsTaken_SkipsToAFreeOne()
    {
        _invoices.Setup(r => r.FindActiveInvoiceNumberByVariableSymbolAsync(_camp.OrganizerId, "20260001", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync("LT-20260001");
        _invoices.Setup(r => r.FindActiveInvoiceNumberByVariableSymbolAsync(_camp.OrganizerId, "2600000005", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync("nahraná");
        _invoices.SetupSequence(r => r.ReserveVariableSymbolSequenceAsync(2026, It.IsAny<CancellationToken>()))
            .ReturnsAsync(5)
            .ReturnsAsync(6);

        var (allocation, _, _) = await _allocator.AllocateGeneratedAsync(_camp, IssueDate2026);

        Assert.That(allocation, Is.EqualTo(new InvoiceNumberAllocation("20260001", "2600000006")));
    }

    // An uploaded PDF carries its own number: the internal one comes from the organizer's series of uploads, apart from
    // the template series (no gap there) and per organizer (no platform-wide count).
    [Test]
    public async Task AllocateUploaded_UsesTheOrganizersUploadSeries()
    {
        _camp.Organizer.InvoiceNumberTemplate = "FV{NNN}";
        _storedNumbers.Add("INV-2026-00001");

        var (invoiceNumber, error, _) = await _allocator.AllocateUploadedAsync(_camp, IssueDate2026);

        Assert.That(error, Is.Null);
        Assert.That(invoiceNumber, Is.EqualTo("INV-2026-00002"));
        Assert.That(_reservations[0].Key, Is.EqualTo($"upload:{_camp.OrganizerId:N}:2026"));
    }
}
