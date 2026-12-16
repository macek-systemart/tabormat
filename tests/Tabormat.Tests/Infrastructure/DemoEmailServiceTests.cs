using Tabormat.Application.Demo;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Demo;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// „Odeslaná pošta (ukázka)“: who reads which e-mail the public demo kept. An organizer the e-mails of his organization (the sample one also the system
/// e-mails of nobody's organization), any other account (a parent, an administrator) only the e-mails to its own address; an e-mail it may not read is a 404 like one that does not exist, and outside a demo every call is a 404.
/// </summary>
[TestFixture]
public class DemoEmailServiceTests
{
    private sealed class Demo(bool enabled) : IDemoMode
    {
        public bool IsEnabled => enabled;
    }

    private InMemoryDb _db = null!;
    private User _organizer = null!;
    private User _trialOrganizer = null!;
    private Guid _sampleId;
    private Guid _trialId;
    private User _parent = null!;
    private User _otherParent = null!;
    private User _admin = null!;
    private DemoEmail _toParent = null!;
    private DemoEmail _toOtherParent = null!;
    private DemoEmail _toBoth = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _organizer = TestData.User(UserRole.Organizer);
        _parent = TestData.User();
        _parent.Email = "jana@tabormat.test";
        _otherParent = TestData.User();
        // An address that ends like the first one: a search for a part of an address would find the e-mails of both.
        _otherParent.Email = "bjana@tabormat.test";
        _admin = TestData.User(UserRole.Admin);
        _trialOrganizer = TestData.User(UserRole.Organizer);
        _trialOrganizer.Email = DemoTrial.OrganizerEmail("ab12cd34");
        var sample = OrganizationOf(_organizer, new DateTime(2026, 6, 30, 0, 0, 0, DateTimeKind.Utc));
        var trial = OrganizationOf(_trialOrganizer, new DateTime(2026, 6, 30, 1, 0, 0, DateTimeKind.Utc));
        (_sampleId, _trialId) = (sample.Id, trial.Id);
        _toParent = Email(";jana@tabormat.test;", "Přihláška schválena", new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc));
        _toOtherParent = Email(";bjana@tabormat.test;", "Faktura", new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc));
        _toBoth = Email(";jana@tabormat.test;bjana@tabormat.test;", "Pro oba", new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc));
        await _db.SeedAsync(_organizer, _trialOrganizer, sample, trial, _parent, _otherParent, _admin, _toParent, _toOtherParent, _toBoth);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private DemoEmailService Create(bool demo = true) => new(_db.NewContext(), new OrganizerRepository(_db.NewContext()), new Demo(demo));

    private static Organizer OrganizationOf(User user, DateTime createdAt) => new()
    {
        Id = Guid.NewGuid(),
        UserId = user.Id,
        OrganizationName = "Organizace",
        ContactEmail = user.Email,
        CreatedAt = createdAt,
        UpdatedAt = createdAt,
    };

    private static DemoEmail Email(string recipientsNormalized, string subject, DateTime createdAt, string html = "<p>Dobrý den</p>", string? attachments = null, Guid? organizerId = null) => new()
    {
        Id = Guid.NewGuid(),
        OrganizerId = organizerId,
        MessageId = Guid.NewGuid(),
        Recipients = recipientsNormalized.Trim(';'),
        RecipientsNormalized = recipientsNormalized,
        Subject = subject,
        HtmlBody = html,
        TextBody = "Dobrý den",
        AttachmentNames = attachments,
        CreatedAt = createdAt,
    };

    // The mail of the trial organizations stays theirs: the sample organizer, whose sign-in is public, reads his own and the system e-mails of nobody's
    // organization, but not one to an account of a trial organization, even when nothing says whose it is.
    [Test]
    public async Task AnOrganizer_ReadsTheEmailsOfHisOrganization_AndOnlyTheSampleOneTheSystemEmails()
    {
        var sampleOwn = Email(";rodic1@tabormat.test;", "Ukázková", DateTime.UtcNow, organizerId: _sampleId);
        var trialOwn = Email(";zkouska-ab12cd34-rodic1@tabormat.test;", "Zkušební", DateTime.UtcNow, organizerId: _trialId);
        var otherTrial = Email(";zkouska-zz99zz99-rodic1@tabormat.test;", "Jiná zkušební", DateTime.UtcNow, organizerId: Guid.NewGuid());
        var unattributed = Email(";zkouska-ab12cd34@tabormat.test;", "Bez pořadatele", DateTime.UtcNow);
        await _db.SeedAsync(sampleOwn, trialOwn, otherTrial, unattributed);

        var (ofSample, _, _) = await Create().ListAsync(_organizer.Id, 1, 20, CancellationToken.None);
        var (ofTrial, _, _) = await Create().ListAsync(_trialOrganizer.Id, 1, 20, CancellationToken.None);
        var (_, _, foreignToSample) = await Create().GetAsync(_organizer.Id, trialOwn.Id, CancellationToken.None);
        var (_, _, systemToTrial) = await Create().GetAsync(_trialOrganizer.Id, _toParent.Id, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(ofSample!.Items.Select(e => e.Id), Is.EquivalentTo(new[] { sampleOwn.Id, _toParent.Id, _toOtherParent.Id, _toBoth.Id }));
            Assert.That(ofTrial!.Items.Select(e => e.Id), Is.EqualTo(new[] { trialOwn.Id }));
            Assert.That(foreignToSample, Is.EqualTo(404));
            Assert.That(systemToTrial, Is.EqualTo(404));
        });
    }

    [Test]
    public async Task TheSampleOrganizer_ReadsTheSystemEmails_NewestFirst()
    {
        var (page, _, status) = await Create().ListAsync(_organizer.Id, 1, 20, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(page!.Items.Select(e => e.Subject), Is.EqualTo(new[] { "Pro oba", "Faktura", "Přihláška schválena" }));
            Assert.That(page.TotalCount, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task AParent_ReadsOnlyTheEmailsToTheWholeAddressOfTheAccount()
    {
        var (page, _, _) = await Create().ListAsync(_parent.Id, 1, 20, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(page!.Items.Select(e => e.Id), Is.EqualTo(new[] { _toBoth.Id, _toParent.Id }));
            Assert.That(page.TotalCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task TheAddressOfTheAccount_IsFound_WithoutRegardToCase()
    {
        await _db.ReadAsync(async db =>
        {
            var parent = await db.Users.FindAsync(_parent.Id);
            parent!.Email = "Jana@Tabormat.TEST";
            return await db.SaveChangesAsync();
        });

        var (page, _, _) = await Create().ListAsync(_parent.Id, 1, 20, CancellationToken.None);

        Assert.That(page!.Items.Select(e => e.Id), Is.EquivalentTo(new[] { _toBoth.Id, _toParent.Id }));
    }

    [Test]
    public async Task AParent_GetsA404_ForTheEmailOfAnotherAddress()
    {
        var (detail, error, status) = await Create().GetAsync(_parent.Id, _toOtherParent.Id, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(detail, Is.Null);
            Assert.That(status, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo(DemoEmailService.NotFoundError));
        });
    }

    // An administrator acts for nobody (D-050): on the demo he reads what came to his own address, not the mail of the parents.
    [Test]
    public async Task AnAdministrator_ReadsOnlyTheEmailsToHisOwnAddress()
    {
        var (page, _, _) = await Create().ListAsync(_admin.Id, 1, 20, CancellationToken.None);
        var (_, _, detailStatus) = await Create().GetAsync(_admin.Id, _toParent.Id, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(page!.Items, Is.Empty);
            Assert.That(detailStatus, Is.EqualTo(404));
        });
    }

    [Test]
    public async Task AnAccountThatIsGone_ReadsNothing()
    {
        var (page, _, _) = await Create().ListAsync(Guid.NewGuid(), 1, 20, CancellationToken.None);

        Assert.That(page!.Items, Is.Empty);
    }

    [Test]
    public async Task OutsideADemo_EveryCallIsA404_EvenForTheOrganizer()
    {
        var (page, listError, listStatus) = await Create(demo: false).ListAsync(_organizer.Id, 1, 20, CancellationToken.None);
        var (detail, detailError, detailStatus) = await Create(demo: false).GetAsync(_organizer.Id, _toParent.Id, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(page, Is.Null);
            Assert.That(listStatus, Is.EqualTo(404));
            Assert.That(listError, Is.EqualTo(DemoEmailService.NotADemoError));
            Assert.That(detail, Is.Null);
            Assert.That(detailStatus, Is.EqualTo(404));
            Assert.That(detailError, Is.EqualTo(DemoEmailService.NotADemoError));
        });
    }

    // The HTML is kept as the template made it and sanitized when it is read, like the preview of a template.
    [Test]
    public async Task TheDetail_GivesTheHtmlSanitized_AndTheNamesOfTheAttachments()
    {
        var risky = Email(";jana@tabormat.test;", "Skript", DateTime.UtcNow,
            html: "<p onclick=\"steal()\">Ahoj</p><script>alert(1)</script><a href=\"javascript:alert(2)\">odkaz</a>", attachments: "faktura.pdf\npokyny.pdf");
        await _db.SeedAsync(risky);

        var (detail, _, status) = await Create().GetAsync(_parent.Id, risky.Id, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(detail!.Html, Does.Contain("Ahoj"));
            Assert.That(detail.Html, Does.Not.Contain("<script").And.Not.Contain("onclick").And.Not.Contain("javascript:"));
            Assert.That(detail.AttachmentNames, Is.EqualTo(new[] { "faktura.pdf", "pokyny.pdf" }));
            Assert.That(detail.Text, Is.EqualTo("Dobrý den"));
        });
    }

    [Test]
    public async Task TheList_CountsTheAttachments_AndPages()
    {
        await _db.SeedAsync(Email(";jana@tabormat.test;", "S přílohami", new DateTime(2026, 7, 2, 0, 0, 0, DateTimeKind.Utc), attachments: "a.pdf\nb.pdf\nc.pdf"));

        var (first, _, _) = await Create().ListAsync(_organizer.Id, 1, 1, CancellationToken.None);
        var (second, _, _) = await Create().ListAsync(_organizer.Id, 2, 1, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first!.Items.Single().Subject, Is.EqualTo("S přílohami"));
            Assert.That(first.Items.Single().AttachmentCount, Is.EqualTo(3));
            Assert.That(first.TotalCount, Is.EqualTo(4));
            Assert.That(second!.Items.Single().Subject, Is.EqualTo("Pro oba"));
            Assert.That(second.Items.Single().AttachmentCount, Is.Zero);
        });
    }

    [TestCase(0, 0, 1, 1)]
    [TestCase(-3, 1000, 1, DemoEmailService.MaxPageSize)]
    [TestCase(int.MaxValue, 20, DemoEmailService.MaxPage, 20)]
    public async Task APageOutsideTheLimits_IsClamped(int page, int pageSize, int expectedPage, int expectedPageSize)
    {
        var (response, _, status) = await Create().ListAsync(_organizer.Id, page, pageSize, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Page, Is.EqualTo(expectedPage));
            Assert.That(response.PageSize, Is.EqualTo(expectedPageSize));
        });
    }
}
