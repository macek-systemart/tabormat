using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Číslování faktur a variabilní symboly nad skutečným PostgreSQL (D-054: řada pořadatele a akce se šablonou; souběh,
/// unikátní index pořadatel + číslo, nastavení příštího čísla).
/// </summary>
public class InvoiceNumberingTests
{
    // The settings work with the current year (in Prague); generated invoices are issued in it too, so the expected
    // numbers do not depend on the day the tests run.
    private static readonly int Year = DateTime.UtcNow.Year;
    private static readonly DateTime IssueDate = new(Year, 6, 1);

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static GenerateInvoiceRequest InYear() => new() { IssueDate = IssueDate };

    private static string N(string sequence) => $"{Year}{sequence}";

    private async Task<Guid> NewApprovedApplicationAsync(Guid campId) =>
        await _factory.SeedApprovedApplicationAsync(campId, await _factory.RegisterParentAsync());

    private Task SeedInvoiceAsync(Guid applicationId, Guid organizerId, string invoiceNumber, string? variableSymbol = null,
        InvoiceStatus status = InvoiceStatus.Cancelled) =>
        _factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            db.Invoices.Add(new Domain.Entities.Invoice
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                OrganizerId = organizerId,
                InvoiceNumber = invoiceNumber,
                VariableSymbol = variableSymbol,
                Amount = 2500m,
                DueDate = now.AddDays(14),
                Status = status,
                CreatedAt = now,
                UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        });

    // D-054: every organizer has its own series; the default template {RRRR}{NNNN} starts at 1 for each of them and the
    // VS is the digits of the number. The global series (INV-2026-NNNNN for everybody) showed gaps after other organizers.
    [Test]
    public async Task Generate_EachOrganizerHasItsOwnSeries_StartingAtOne()
    {
        var first = await _factory.SeedInvoiceScenarioAsync();
        var second = await _factory.SeedInvoiceScenarioAsync();

        var a1 = await first.Organizer.GenerateInvoiceAsync(first.ApplicationId, InYear());
        var b1 = await second.Organizer.GenerateInvoiceAsync(second.ApplicationId, InYear());
        var a2 = await first.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(first.CampId), InYear());

        Assert.Multiple(() =>
        {
            Assert.That(a1.InvoiceNumber, Is.EqualTo(N("0001")));
            Assert.That(a1.VariableSymbol, Is.EqualTo(N("0001")));
            Assert.That(b1.InvoiceNumber, Is.EqualTo(N("0001")), "another organizer's series is independent");
            Assert.That(a2.InvoiceNumber, Is.EqualTo(N("0002")));
        });
        var organizers = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking()
            .Where(i => i.Id == a1.InvoiceId || i.Id == b1.InvoiceId).Select(i => i.OrganizerId).ToListAsync());
        Assert.That(organizers, Is.EquivalentTo(new[] { first.Organizer.OrganizerId!.Value, second.Organizer.OrganizerId!.Value }));
    }

    // The counter of a series used for the first time continues after the highest stored number of exactly that series
    // (a legacy INV-… number of the former global series does not count).
    [Test]
    public async Task FirstUseOfSeries_ContinuesAfterHighestStoredNumberOfThatSeries()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var organizerId = s.Organizer.OrganizerId!.Value;
        await SeedInvoiceAsync(s.ApplicationId, organizerId, N("0041"));
        await SeedInvoiceAsync(s.ApplicationId, organizerId, $"INV-{Year}-00099");

        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId, InYear());

        Assert.That(invoice.InvoiceNumber, Is.EqualTo(N("0042")));
    }

    // Regrese (domain#20): číslo faktury vznikalo jako MAX+1 bez zámku, souběžné generování dostalo stejné číslo a request
    // spadl na unikátním indexu. Čísla jsou jednoznačná v rámci pořadatele (D-054), mezi pořadateli se opakovat smí.
    [Test]
    public async Task ConcurrentGeneration_AcrossOrganizers_AllSucceedWithNumbersAndSymbolsUniquePerOrganizer()
    {
        var first = await _factory.SeedInvoiceScenarioAsync();
        var second = await _factory.SeedInvoiceScenarioAsync();
        var jobs = new List<(ApiSession Organizer, Guid ApplicationId)>
        {
            (first.Organizer, first.ApplicationId),
            (second.Organizer, second.ApplicationId),
        };
        for (var i = 0; i < 4; i++)
        {
            jobs.Add((first.Organizer, await NewApprovedApplicationAsync(first.CampId)));
            jobs.Add((second.Organizer, await NewApprovedApplicationAsync(second.CampId)));
        }

        var responses = await Task.WhenAll(jobs.Select(j => j.Organizer.Client.PostAsJsonAsync(
            $"/api/applications/{j.ApplicationId}/invoices/generate", InYear())));

        foreach (var response in responses)
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        }
        var invoices = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<GenerateInvoiceResponse>()));
        var byOrganizer = jobs.Zip(invoices, (job, invoice) => (job.Organizer.OrganizerId, Invoice: invoice!))
            .GroupBy(x => x.OrganizerId)
            .ToList();
        Assert.That(byOrganizer, Has.Count.EqualTo(2));
        foreach (var group in byOrganizer)
        {
            Assert.That(group.Select(x => x.Invoice.InvoiceNumber).OrderBy(n => n),
                Is.EqualTo(new[] { N("0001"), N("0002"), N("0003"), N("0004"), N("0005") }), "no gap, no duplicate");
            Assert.That(group.Select(x => x.Invoice.VariableSymbol).Distinct().Count(), Is.EqualTo(5));
        }
    }

    // D-054 bod 3: the organizer set the next number back to numbers already issued; the allocator skips them, never a
    // duplicate (and a bulk generation is not stopped half way).
    [Test]
    public async Task NextNumberSetBack_AllocatorSkipsNumbersAlreadyIssued()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var organizerId = s.Organizer.OrganizerId!.Value;
        await s.Organizer.GenerateInvoiceAsync(s.ApplicationId, InYear());
        await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId), InYear());
        await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId), InYear());
        await _factory.WithDbAsync(async db =>
        {
            // As if the next number had been set back to 2 (the settings endpoint refuses that; see below).
            var counter = await db.InvoiceNumberCounters.SingleAsync(c => c.SeriesKey == $"series:org:{organizerId:N}:{Year}");
            counter.LastValue = 1;
            await db.SaveChangesAsync();
        });

        var next = await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId), InYear());

        Assert.That(next.InvoiceNumber, Is.EqualTo(N("0004")));
    }

    // ---- Settings of the organizer's series ------------------------------------------------------------------------

    [Test]
    public async Task OrganizerNumbering_NewOrganizer_HasTheDefaultTemplateAndStartsAtOne()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var numbering = await s.Organizer.Client.GetFromJsonAsync<InvoiceNumberingResponse>(
            $"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering");

        Assert.That(numbering!.Template, Is.EqualTo(InvoiceNumberTemplate.Default));
        Assert.That(numbering.NextNumber, Is.EqualTo(1));
        Assert.That(numbering.Year, Is.EqualTo(Year));
    }

    // D-054 bod 2–4: template with a text prefix and a starting number; the template applies from the next invoice and
    // issued invoices keep their numbers.
    [Test]
    public async Task OrganizerNumbering_TemplateAndNextNumber_ApplyFromTheNextInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var issued = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering",
            new UpdateInvoiceNumberingRequest { Template = "FV-{RR}-{NNN}", NextNumber = 120 });
        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK), await update.Content.ReadAsStringAsync());
        var saved = (await update.Content.ReadFromJsonAsync<InvoiceNumberingResponse>())!;

        var next = await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId));

        Assert.Multiple(() =>
        {
            Assert.That(saved.Template, Is.EqualTo("FV-{RR}-{NNN}"));
            Assert.That(saved.NextNumber, Is.EqualTo(120));
            Assert.That(next.InvoiceNumber, Is.EqualTo($"FV-{Year % 100:D2}-120"));
            Assert.That(next.VariableSymbol, Is.EqualTo($"{Year % 100:D2}120"));
        });
        var stored = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == issued.InvoiceId));
        Assert.That(stored.InvoiceNumber, Is.EqualTo(issued.InvoiceNumber), "issued invoices keep their numbers");
    }

    // D-054 bod 4: the counter continues across a template change, also when the year token goes (and the counter key
    // with it).
    [Test]
    public async Task OrganizerNumbering_TemplateWithoutYear_ContinuesTheCounter()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId));

        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering",
            new UpdateInvoiceNumberingRequest { Template = "F{NNNNN}" });
        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK), await update.Content.ReadAsStringAsync());

        var next = await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId));

        Assert.That(next.InvoiceNumber, Is.EqualTo("F00003"));
    }

    // D-054 bod 3: the next number must not repeat an issued invoice (409 with the Czech reason, nothing changed).
    [Test]
    public async Task OrganizerNumbering_NextNumberOfAnIssuedInvoice_Returns409AndChangesNothing()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var issued = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering",
            new UpdateInvoiceNumberingRequest { Template = InvoiceNumberTemplate.Default, NextNumber = 1 });

        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await update.Content.ReadAsStringAsync());
        Assert.That(await update.ErrorAsync(),
            Is.EqualTo($"Pořadové číslo 1 už v této řadě má faktura {issued.InvoiceNumber}. Nastavte vyšší příští číslo."));
        var numbering = await s.Organizer.Client.GetFromJsonAsync<InvoiceNumberingResponse>(
            $"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering");
        Assert.That(numbering!.NextNumber, Is.EqualTo(2));
    }

    [TestCase("FV-{RRRR}", "Šablona musí obsahovat pořadové číslo: značku {N} až {NNNNNN}.")]
    [TestCase("FV/{NNN}", "Znak „/“ v čísle faktury nejde použít. Mimo značky smí šablona obsahovat jen písmena bez diakritiky, číslice, pomlčku, podtržítko a tečku.")]
    [TestCase("FAKTURA-ZA-LETNI-TABOR-PRO-DETI-A-MLADEZ-{RRRR}-{NNN}", "Šablona čísla faktury smí mít nejvýše 50 znaků.")]
    public async Task OrganizerNumbering_InvalidTemplate_Returns400(string template, string expectedError)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering",
            new UpdateInvoiceNumberingRequest { Template = template });

        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await update.ErrorAsync(), Is.EqualTo(expectedError));
    }

    [TestCase(0)]
    [TestCase(100_000_000)]
    public async Task OrganizerNumbering_NextNumberOutOfRange_Returns400(int nextNumber)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering",
            new UpdateInvoiceNumberingRequest { Template = InvoiceNumberTemplate.Default, NextNumber = nextNumber });

        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await update.ErrorAsync(), Is.EqualTo("Příští číslo musí být mezi 1 a 99 999 999."));
    }

    // ---- Own series of a camp ---------------------------------------------------------------------------------------

    // D-054 bod 1: a camp with its own series numbers by its template and counter; the organizer's series goes on apart.
    [Test]
    public async Task CampNumbering_OwnSeries_NumbersTheCampApartFromTheOrganizer()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var otherCamp = await _factory.SeedCampAsync(s.Organizer);

        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/invoice-numbering",
            new UpdateCampInvoiceNumberingRequest { OwnSeriesEnabled = true, Template = "{AKCE}-{RRRR}-{NN}", EventCode = " LT ", NextNumber = 7 });
        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK), await update.Content.ReadAsStringAsync());
        var saved = (await update.Content.ReadFromJsonAsync<CampInvoiceNumberingResponse>())!;

        var campInvoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId, InYear());
        var organizerInvoice = await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(otherCamp), InYear());
        var preview = await s.Organizer.Client.GetFromJsonAsync<CampInvoiceNumberingResponse>(
            $"/api/camps/{s.CampId}/invoice-numbering?year={Year}");

        Assert.Multiple(() =>
        {
            Assert.That(saved.OwnSeriesEnabled, Is.True);
            Assert.That(saved.EventCode, Is.EqualTo("LT"));
            Assert.That(campInvoice.InvoiceNumber, Is.EqualTo($"LT-{Year}-07"));
            Assert.That(campInvoice.VariableSymbol, Is.EqualTo($"{Year}07"));
            Assert.That(organizerInvoice.InvoiceNumber, Is.EqualTo(N("0001")));
            Assert.That(preview!.NextInvoiceNumber, Is.EqualTo($"LT-{Year}-08"));
            Assert.That(preview.OwnNextNumber, Is.EqualTo(8));
        });
    }

    // A camp without an own template yet offers the suggested {AKCE}-{RRRR}-{NNN} and its next number 1, not the next number
    // of the organizer's series: the dialog sends back what the GET gave, and the first invoice of the new series is 001.
    [Test]
    public async Task CampNumbering_FirstOwnSeries_StartsAtOneWithTheSuggestedTemplate()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var otherCamp = await _factory.SeedCampAsync(s.Organizer);
        await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(otherCamp), InYear());
        await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(otherCamp), InYear());

        var offered = (await s.Organizer.Client.GetFromJsonAsync<CampInvoiceNumberingResponse>($"/api/camps/{s.CampId}/invoice-numbering"))!;
        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/invoice-numbering",
            new UpdateCampInvoiceNumberingRequest
            {
                OwnSeriesEnabled = true,
                Template = InvoiceNumberTemplate.DefaultCamp,
                NextNumber = offered.OwnNextNumber,
                EventCode = "LT",
            });
        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK), await update.Content.ReadAsStringAsync());

        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId, InYear());

        Assert.Multiple(() =>
        {
            Assert.That(offered.OwnTemplate, Is.Null);
            Assert.That(offered.OwnNextNumber, Is.EqualTo(1));
            Assert.That(offered.NextInvoiceNumber, Is.EqualTo(N("0003")), "until switched on, the organizer's series numbers the camp");
            Assert.That(invoice.InvoiceNumber, Is.EqualTo($"LT-{Year}-001"));
        });
    }

    // {AKCE} in a template needs the camp's event code: refused when saving the camp and when generating (400), the
    // preview says why.
    [Test]
    public async Task CampNumbering_TemplateWithEventCodeWithoutCode_IsRefused()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var ownSeries = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/invoice-numbering",
            new UpdateCampInvoiceNumberingRequest { OwnSeriesEnabled = true, Template = "{AKCE}{NNN}" });
        var organizerTemplate = await s.Organizer.Client.PutAsJsonAsync($"/api/organizers/{s.Organizer.OrganizerId}/invoice-numbering",
            new UpdateInvoiceNumberingRequest { Template = "{AKCE}{RRRR}{NNN}" });
        var generate = await s.Organizer.Client.PostAsJsonAsync($"/api/applications/{s.ApplicationId}/invoices/generate", InYear());
        var preview = await s.Organizer.Client.GetFromJsonAsync<CampInvoiceNumberingResponse>($"/api/camps/{s.CampId}/invoice-numbering");
        var ownSeriesError = await ownSeries.ErrorAsync();
        var generateError = await generate.ErrorAsync();

        Assert.Multiple(() =>
        {
            Assert.That(ownSeries.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(ownSeriesError, Is.EqualTo("Šablona čísel faktur této akce obsahuje {AKCE}: vyplňte zkratku akce."));
            Assert.That(organizerTemplate.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the organizer's template may use {AKCE}");
            Assert.That(generate.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(generateError, Is.EqualTo(InvoiceNumberTemplate.EventCodeMissingError));
            Assert.That(preview!.NextInvoiceNumber, Is.Null);
            Assert.That(preview.NextInvoiceNumberError, Is.EqualTo(InvoiceNumberTemplate.EventCodeMissingError));
        });
        Assert.That(await _factory.WithDbAsync(db => db.Invoices.CountAsync(i => i.ApplicationId == s.ApplicationId)), Is.Zero);
    }

    [TestCase("LÉTO")]
    [TestCase("A-VERY-LONG-EVENT-CODE")]
    public async Task CampNumbering_InvalidEventCode_Returns400(string eventCode)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var update = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/invoice-numbering",
            new UpdateCampInvoiceNumberingRequest { EventCode = eventCode });

        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await update.ErrorAsync(), Is.EqualTo(
            "Zkratka akce smí mít nejvýše 20 znaků: písmena bez diakritiky, číslice, pomlčku a podtržítko."));
    }

    // Two series of one organizer that render the same text (the camp's own series with the organizer's template), with
    // invoices generated in parallel: never a duplicate number and never a 500 (skip of taken numbers, retry on the unique
    // index, at worst a Czech 409).
    [Test]
    public async Task ConcurrentGeneration_TwoSeriesWithTheSameTemplate_NeverDuplicateANumber()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var otherCamp = await _factory.SeedCampAsync(s.Organizer);
        var ownSeries = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/invoice-numbering",
            new UpdateCampInvoiceNumberingRequest { OwnSeriesEnabled = true, Template = InvoiceNumberTemplate.Default });
        Assert.That(ownSeries.StatusCode, Is.EqualTo(HttpStatusCode.OK), await ownSeries.Content.ReadAsStringAsync());
        var applications = new List<Guid> { s.ApplicationId };
        for (var i = 0; i < 5; i++)
        {
            applications.Add(await NewApprovedApplicationAsync(s.CampId));
            applications.Add(await NewApprovedApplicationAsync(otherCamp));
        }

        var responses = await Task.WhenAll(applications.Select(id => s.Organizer.Client.PostAsJsonAsync(
            $"/api/applications/{id}/invoices/generate", InYear())));

        foreach (var response in responses)
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created).Or.EqualTo(HttpStatusCode.Conflict),
                await response.Content.ReadAsStringAsync());
        }
        var numbers = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking()
            .Where(i => i.OrganizerId == s.Organizer.OrganizerId).Select(i => i.InvoiceNumber).ToListAsync());
        Assert.That(numbers, Is.Unique);
        Assert.That(numbers, Has.Count.EqualTo(responses.Count(r => r.StatusCode == HttpStatusCode.Created)));
    }

    // ---- Variable symbols -------------------------------------------------------------------------------------------

    // D-054 bod 5 + B-016: the digits of the number would repeat the VS of an uploaded invoice of the organizer, so the
    // generated invoice gets the YY + 8 digits symbol instead; leading zeros do not tell symbols apart.
    [Test]
    public async Task Generate_DigitsOfNumberAreTheVsOfAnUploadedInvoice_GetsAnotherVs()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var uploaded = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500, variableSymbol: "00" + N("0001"));
        Assert.That(uploaded.StatusCode, Is.EqualTo(HttpStatusCode.Created), await uploaded.Content.ReadAsStringAsync());

        var generated = await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId), InYear());

        Assert.That(generated.InvoiceNumber, Is.EqualTo(N("0001")));
        Assert.That(generated.VariableSymbol, Does.Match($@"^{Year % 100:D2}\d{{8}}$"));
    }

    // Regrese (I2-invoicing#1, review domain#8): nahraná faktura převzala VS, který už má jiná faktura pořadatele
    // (např. vygenerovaná), a platby od rodičů pak nešlo rozlišit.
    [Test]
    public async Task Upload_VariableSymbolOfAnotherActiveInvoiceOfOrganizer_Returns409AndCreatesNothing()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var generated = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        var otherApplication = await NewApprovedApplicationAsync(s.CampId);

        var upload = await s.Organizer.UploadInvoiceAsync(otherApplication, 2500, variableSymbol: generated.VariableSymbol);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await upload.Content.ReadAsStringAsync());
        Assert.That(await upload.ErrorAsync(), Is.EqualTo(
            $"Variabilní symbol {generated.VariableSymbol} už používá faktura {generated.InvoiceNumber}. " +
            "Zadejte jiný, aby šlo platby od rodičů rozlišit."));
        var invoicesOfOther = await _factory.WithDbAsync(db => db.Invoices.CountAsync(i => i.ApplicationId == otherApplication));
        Assert.That(invoicesOfOther, Is.Zero);
    }

    // B-016: "0020260001" and "20260001" are one payment reference for a bank.
    [Test]
    public async Task Upload_VariableSymbolWithLeadingZeros_IsTheSameSymbol_Returns409()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var generated = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId, InYear());
        var otherApplication = await NewApprovedApplicationAsync(s.CampId);

        var upload = await s.Organizer.UploadInvoiceAsync(otherApplication, 2500, variableSymbol: "00" + generated.VariableSymbol);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await upload.Content.ReadAsStringAsync());
    }

    // VS je jednoznačný jen v rámci pořadatele (platby jdou na jeho účet); stejný VS u jiného pořadatele nevadí.
    [Test]
    public async Task Upload_VariableSymbolUsedByAnotherOrganizer_Returns201()
    {
        var first = await _factory.SeedInvoiceScenarioAsync();
        var generated = await first.Organizer.GenerateInvoiceAsync(first.ApplicationId);
        var second = await _factory.SeedInvoiceScenarioAsync();

        var upload = await second.Organizer.UploadInvoiceAsync(second.ApplicationId, 2500, variableSymbol: generated.VariableSymbol);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
    }

    // VS stornované faktury je volný.
    [Test]
    public async Task Upload_VariableSymbolOfCancelledInvoice_Returns201()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var generated = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        var cancel = await s.Organizer.Client.PostAsJsonAsync($"/api/invoices/{generated.InvoiceId}/cancel",
            new CancelInvoiceRequest { CancelReason = "IT storno" });
        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancel.Content.ReadAsStringAsync());
        var otherApplication = await NewApprovedApplicationAsync(s.CampId);

        var upload = await s.Organizer.UploadInvoiceAsync(otherApplication, 2500, variableSymbol: generated.VariableSymbol);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
    }

    // Nahrazovaná faktura je při kontrole ještě aktivní; opravené PDF se stejným VS ji musí jít nahradit.
    [Test]
    public async Task UploadWithReplace_KeepingVariableSymbolOfReplacedInvoice_Returns201()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var generated = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        var upload = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500, replace: true, variableSymbol: generated.VariableSymbol);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var statuses = await _factory.WithDbAsync(db => db.Invoices
            .Where(i => i.ApplicationId == s.ApplicationId).Select(i => i.Status).ToListAsync());
        Assert.That(statuses, Is.EquivalentTo(new[] { InvoiceStatus.Cancelled, InvoiceStatus.Issued }));
    }

    // An uploaded PDF has its own number; its internal number comes from the organizer's series of uploads, per organizer
    // and apart from the template series (no gap there).
    [Test]
    public async Task Upload_GetsAnInternalNumberOfTheOrganizersUploadSeries()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var upload = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500);
        var generated = await s.Organizer.GenerateInvoiceAsync(await NewApprovedApplicationAsync(s.CampId));

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var uploaded = (await upload.Content.ReadFromJsonAsync<UploadExternalInvoiceResponse>())!;
        Assert.That(uploaded.InvoiceNumber, Does.Match(@"^INV-\d{4}-00001$"));
        Assert.That(generated.InvoiceNumber, Does.Match(@"^\d{4}0001$"), "the upload took no number of the template series");
    }

    // Regrese (domain#8, payments#4): VS faktury byl hex z GUID přihlášky (písmena a–f), banka ani QR platba ho nepřijme.
    [Test]
    public async Task GeneratedInvoice_HasNumericVariableSymbol_AndPayableQrCode()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        Assert.That(invoice.VariableSymbol, Does.Match(@"^\d{1,10}$"));
        Assert.That(invoice.VariableSymbol, Is.EqualTo(invoice.InvoiceNumber), "the default template is numeric: VS = number");
        var qr = await s.Parent.Client.GetAsync($"/api/invoices/{invoice.InvoiceId}/qr");
        Assert.That(qr.StatusCode, Is.EqualTo(HttpStatusCode.OK), await qr.Content.ReadAsStringAsync());
        Assert.That(qr.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
    }
}
