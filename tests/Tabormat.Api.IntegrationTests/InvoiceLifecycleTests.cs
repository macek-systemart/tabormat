using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>Faktury rodičům přes skutečné API nad PostgreSQL: vystavení, nahrazení, platby a refundy.</summary>
public class InvoiceLifecycleTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // Regrese (domain#5): po nahrazení faktury měla přihláška dvě faktury a „Moje přihlášky“ rodiče padaly na 500.
    [Test]
    public async Task ParentApplications_AfterInvoiceReplaced_Returns200WithCurrentInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        var replacement = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId, new GenerateInvoiceRequest { Replace = true });

        var response = await s.Parent.Client.GetAsync("/api/parents/me/applications");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var list = await response.Content.ReadFromJsonAsync<PaginatedResponse<ParentApplicationListItemResponse>>();
        var item = list!.Items.Single(i => i.ApplicationId == s.ApplicationId);
        Assert.That(item.InvoiceStatus, Is.EqualTo(replacement.Status));
        Assert.That(item.IsPaid, Is.False);
    }

    /// <summary>
    /// Stav v databázi po nahrazení: původní faktura je stornovaná s důvodem nahrazení a přihláška má právě jednu
    /// nestornovanou fakturu (tu novou). API by to neukázalo — vybírá nejnovější nestornovanou fakturu.
    /// </summary>
    private async Task AssertReplacedInDatabaseAsync(Guid applicationId, Guid originalId, Guid replacementId)
    {
        var invoices = await _factory.WithDbAsync(db =>
            db.Invoices.AsNoTracking().Where(i => i.ApplicationId == applicationId).ToListAsync());
        var original = invoices.Single(i => i.Id == originalId);
        Assert.That(original.Status, Is.EqualTo(InvoiceStatus.Cancelled));
        Assert.That(original.CancelReason, Is.EqualTo("Nahrazena novou fakturou"));
        Assert.That(original.CancelledAt, Is.Not.Null);
        Assert.That(invoices.Where(i => i.Status != InvoiceStatus.Cancelled).Select(i => i.Id), Is.EqualTo(new[] { replacementId }));
    }

    // Regrese (domain#7): nahrazení stojí na sdíleném DbContextu (storno jen v paměti, uloží ho SaveChanges generátoru);
    // kdyby se storno neuložilo, měla by přihláška dvě aktivní faktury.
    [Test]
    public async Task GenerateWithReplace_CancelsOriginalInDatabase_AndLeavesOneActiveInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var original = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        var replacement = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId, new GenerateInvoiceRequest { Replace = true });

        await AssertReplacedInDatabaseAsync(s.ApplicationId, original.InvoiceId, replacement.InvoiceId);
    }

    // Regrese (domain#7, I2-invoicing#5): nahrazení je atomické. Storno původní faktury a vložení nové ukládá jediný
    // SaveChanges (jedna transakce); když vložení nové faktury v databázi selže, storno se neuloží a přihláška nezůstane
    // bez platné faktury. Selhání vyvolá trigger, který odmítne vložení faktury této přihlášky (dřív unikátní index čísla
    // s opožděným čítačem; obsazené číslo teď alokátor přeskočí a souběh zkusí znovu, D-054).
    [Test]
    public async Task GenerateWithReplace_WhenSavingNewInvoiceFails_OriginalStaysTheOnlyActiveInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var original = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        // Names built from a GUID, no user input; raw SQL because DDL takes no parameters.
        var trigger = $"it_refuse_{Guid.NewGuid():N}"[..30];
        var createTrigger = $$"""
            CREATE FUNCTION {{trigger}}() RETURNS trigger LANGUAGE plpgsql AS $f$
            BEGIN RAISE EXCEPTION 'IT: insert of the invoice refused'; END $f$;
            CREATE TRIGGER {{trigger}} BEFORE INSERT ON "Invoices"
            FOR EACH ROW WHEN (NEW."ApplicationId" = '{{s.ApplicationId}}') EXECUTE FUNCTION {{trigger}}();
            """;
        var dropTrigger = $"DROP TRIGGER {trigger} ON \"Invoices\"; DROP FUNCTION {trigger}();";
        await _factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(createTrigger));

        HttpResponseMessage replace;
        try
        {
            replace = await s.Organizer.Client.PostAsJsonAsync($"/api/applications/{s.ApplicationId}/invoices/generate",
                new GenerateInvoiceRequest { Replace = true });
        }
        finally
        {
            await _factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(dropTrigger));
        }

        Assert.That(replace.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError), await replace.Content.ReadAsStringAsync());
        Assert.That(await replace.ErrorAsync(), Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
        var invoices = await _factory.WithDbAsync(db =>
            db.Invoices.AsNoTracking().Where(i => i.ApplicationId == s.ApplicationId).ToListAsync());
        var stored = invoices.Single();
        Assert.That(stored.Id, Is.EqualTo(original.InvoiceId));
        Assert.That(stored.Status, Is.EqualTo(InvoiceStatus.Issued));
        Assert.That(stored.CancelReason, Is.Null);
        Assert.That(stored.CancelledAt, Is.Null);
    }

    // Regrese (domain#7): totéž pro nahrání vlastní faktury s replace=true.
    [Test]
    public async Task UploadWithReplace_CancelsOriginalInDatabase_AndLeavesOneActiveInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var original = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        var upload = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500, replace: true);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var uploaded = (await upload.Content.ReadFromJsonAsync<UploadExternalInvoiceResponse>())!;
        await AssertReplacedInDatabaseAsync(s.ApplicationId, original.InvoiceId, uploaded.InvoiceId);
    }

    // Regrese (domain#6, payments#5): „nahradit“ stornovalo i uhrazenou fakturu a rodič dostal novou k úhradě.
    [Test]
    public async Task ReplacePaidInvoice_Returns409_AndInvoiceStaysPaid()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        Assert.That((await s.Organizer.RecordPaymentAsync(invoice.InvoiceId, invoice.Amount)).StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var replace = await s.Organizer.Client.PostAsJsonAsync(
            $"/api/applications/{s.ApplicationId}/invoices/generate", new GenerateInvoiceRequest { Replace = true });

        Assert.That(replace.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await replace.Content.ReadAsStringAsync());
        var detail = await s.Organizer.Client.GetFromJsonAsync<InvoiceDetailResponse>($"/api/invoices/{invoice.InvoiceId}");
        Assert.That(detail!.Status, Is.EqualTo(InvoiceStatus.Paid));
    }

    // Regrese (payments#16): vystavenou fakturu (předanou mimo systém) nešlo označit jako zaplacenou.
    [Test]
    public async Task RecordPayment_ForIssuedInvoice_Returns201()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        var payment = await s.Organizer.RecordPaymentAsync(invoice.InvoiceId, invoice.Amount);

        Assert.That(payment.StatusCode, Is.EqualTo(HttpStatusCode.Created), await payment.Content.ReadAsStringAsync());
    }

    // Regrese (payments#11): po zaplacení, refundu a druhém zaplacení refund vybral starší (vrácenou) platbu → 400.
    [Test]
    public async Task Refund_AfterSecondPayment_RefundsThePaidPayment()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        await s.Organizer.SendInvoiceAsync(invoice.InvoiceId);

        Assert.That((await s.Organizer.RecordPaymentAsync(invoice.InvoiceId, invoice.Amount)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await s.Organizer.RefundAsync(invoice.InvoiceId)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var secondPayment = await s.Organizer.RecordPaymentAsync(invoice.InvoiceId, invoice.Amount);
        Assert.That(secondPayment.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var secondPaymentId = (await secondPayment.Content.ReadFromJsonAsync<RecordPaymentResponse>())!.PaymentId;

        var refund = await s.Organizer.RefundAsync(invoice.InvoiceId);

        Assert.That(refund.StatusCode, Is.EqualTo(HttpStatusCode.OK), await refund.Content.ReadAsStringAsync());
        var refunded = await refund.Content.ReadFromJsonAsync<RefundPaymentResponse>();
        Assert.That(refunded!.PaymentId, Is.EqualTo(secondPaymentId));
    }
}
