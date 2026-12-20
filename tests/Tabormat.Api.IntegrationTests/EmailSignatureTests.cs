using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The signature of the e-mails of an organizer (D-107) through the real API on PostgreSQL: the endpoints and what they store, and the signature in the
/// e-mails of the real flows - every seeded e-mail to a parent, the custom template of a camp, the bulk e-mail - with the block of the event once and the
/// old footer nowhere.
/// </summary>
public class EmailSignatureTests
{
    private const string OrganizationName = "IT Tábory z.s.";

    private static readonly string[] OrganizerTemplateCodes =
    [
        "application_confirmed", "application_approved", "application_rejected", "application_pending_completion", "invoice_sent", "invoice_reminder",
        "payment_confirmed", "document_received", "document_approved", "document_rejected", "document_missing_reminder", "application_cancelled", "invoice_cancelled", "payment_refunded", "bulk_email",
        "application_waitlisted", "waitlist_offer",
    ];

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["PublicUrls:Api"] = "https://api.tabormat.test",
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string SignatureUrl(ApiSession organizer, string suffix = "") =>
        $"/api/organizers/{organizer.OrganizerId}/mail-settings/signature{suffix}";

    private static async Task<EmailSignatureResponse> GetAsync(ApiSession organizer)
    {
        var response = await organizer.Client.GetAsync(SignatureUrl(organizer));
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "get signature");
        return (await response.Content.ReadFromJsonAsync<EmailSignatureResponse>())!;
    }

    private static Task<HttpResponseMessage> PutAsync(ApiSession organizer, string html, bool includeEventBlock = true) =>
        organizer.Client.PutAsJsonAsync(SignatureUrl(organizer), new EmailSignatureRequest { Html = html, IncludeEventBlock = includeEventBlock });

    // === The endpoints ===

    [Test]
    public async Task Get_ANewOrganizer_HasTheDefaultSignatureBuiltFromTheProfile()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var signature = await GetAsync(organizer);

        Assert.Multiple(() =>
        {
            Assert.That(signature.IsDefault, Is.True);
            Assert.That(signature.IncludeEventBlock, Is.True);
            Assert.That(signature.Html, Does.Contain($">{OrganizationName}</strong>"));
            Assert.That(signature.Html, Does.Contain("Testovací 1, 110 00 Praha"), "the address is from the billing details");
            Assert.That(signature.Html, Does.Contain($"E: <a href=\"mailto:{organizer.Email}\""));
            Assert.That(signature.LogoUrl, Is.Null);
        });
    }

    [Test]
    public async Task Put_SavesTheSignatureSanitized_AndGetReturnsIt()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await PutAsync(organizer, "<p onclick=\"x()\">Mějte se <strong>krásně</strong></p><script>alert(1)</script>", includeEventBlock: false);

        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "put signature");
        var saved = (await response.Content.ReadFromJsonAsync<EmailSignatureResponse>())!;
        var read = await GetAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(saved.Html, Is.EqualTo("<p>Mějte se <strong>krásně</strong></p>"));
            Assert.That(saved.IsDefault, Is.False);
            Assert.That(saved.IncludeEventBlock, Is.False);
            Assert.That(read.Html, Is.EqualTo(saved.Html));
            Assert.That(read.IsDefault, Is.False);
            Assert.That(read.IncludeEventBlock, Is.False);
        });
    }

    [Test]
    public async Task Put_TheDefaultAsItStands_StaysTheDefault()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await CampFlow.EnsureAsync(await PutAsync(organizer, "<p>Vlastní</p>"), HttpStatusCode.OK, "own signature");
        var defaultHtml = (await organizer.Client.GetFromJsonAsync<EmailSignatureHtmlResponse>(SignatureUrl(organizer, "/default")))!.Html;

        await CampFlow.EnsureAsync(await PutAsync(organizer, defaultHtml), HttpStatusCode.OK, "restore default");

        var read = await GetAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(read.IsDefault, Is.True);
            Assert.That(read.Html, Is.EqualTo(defaultHtml));
        });
    }

    [Test]
    public async Task Put_AnEmptySignature_IsKeptAsASignatureOfNothing()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        await CampFlow.EnsureAsync(await PutAsync(organizer, string.Empty), HttpStatusCode.OK, "empty signature");

        var read = await GetAsync(organizer);
        Assert.Multiple(() =>
        {
            Assert.That(read.IsDefault, Is.False);
            Assert.That(read.Html, Is.Empty);
        });
    }

    [Test]
    public async Task Put_TooLong_Is400WithTheCzechReason_AndNothingIsSaved()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await CampFlow.EnsureAsync(await PutAsync(organizer, "<p>Starý</p>"), HttpStatusCode.OK, "own signature");

        var response = await PutAsync(organizer, new string('a', EmailSignatureLimits.MaxLength + 1));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.ErrorAsync(), Does.StartWith("Podpis je příliš dlouhý"));
            Assert.That((await GetAsync(organizer)).Html, Is.EqualTo("<p>Starý</p>"));
        });
    }

    [Test]
    public async Task Put_TheAnswerOfAnotherOrganizer_IsNeverReadByTheFirst()
    {
        var first = await _factory.RegisterOrganizerAsync();
        var second = await _factory.RegisterOrganizerAsync();
        await CampFlow.EnsureAsync(await PutAsync(first, "<p>Podpis prvního</p>"), HttpStatusCode.OK, "first signature");

        var response = await second.Client.GetAsync(SignatureUrl(first));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await GetAsync(second)).Html, Does.Not.Contain("Podpis prvního"));
    }

    [Test]
    public async Task Preview_ShowsTheSignatureWithASampleEvent_AndSavesNothing()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsJsonAsync(SignatureUrl(organizer, "/preview"),
            new EmailSignatureRequest { Html = "<p onclick=\"x()\">Náhled</p>", IncludeEventBlock = true });

        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "preview");
        var html = (await response.Content.ReadFromJsonAsync<EmailSignatureHtmlResponse>())!.Html;
        Assert.Multiple(async () =>
        {
            Assert.That(html, Does.Contain("Náhled").And.Contain("Název vaší akce").And.Contain("Termín:"));
            Assert.That(html, Does.Not.Contain("mailto:"), "the block of the event names no address: the replies go where the Reply-To says");
            Assert.That(html, Does.Not.Contain("onclick"));
            Assert.That((await GetAsync(organizer)).IsDefault, Is.True, "a preview saves nothing");
        });
    }

    [Test]
    public async Task Get_AnOrganizerWithALogo_HasItsPublicAddress_WhichServesTheImageToAnyone()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var file = new ByteArrayContent(Tabormat.Tests.TestDoubles.TestImages.Png(2, 2));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        await CampFlow.EnsureAsync(
            await organizer.Client.PostAsync($"/api/organizers/{organizer.OrganizerId}/logo", new MultipartFormDataContent { { file, "file", "logo.png" } }),
            HttpStatusCode.OK, "upload logo");

        var signature = await GetAsync(organizer);

        Assert.That(signature.LogoUrl, Is.EqualTo($"https://api.tabormat.test/api/organizers/{organizer.OrganizerId}/logo"));
        var anonymous = await _factory.CreateClient().GetAsync($"/api/organizers/{organizer.OrganizerId}/logo");
        Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.OK), "a mail client fetches it without signing in");
    }

    // === The e-mails of the real flows ===

    private static int Count(string text, string part) => Regex.Matches(text, Regex.Escape(part)).Count;

    private async Task<(ApiSession Organizer, ApiSession Parent, Guid CampId, string CampName, Guid ApplicationId)> SubmittedAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campName = $"Letní tábor {Guid.NewGuid():N}"[..24];
        var campId = await organizer.CreateOpenCampAsync(c => { c.Name = campName; c.Location = "Sázava"; });
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        return (organizer, parent, campId, campName, applicationId);
    }

    [Test]
    public async Task TheEmailsOfTheFlow_CarryTheDefaultSignatureAndTheBlockOfTheEventOnce_AndNoOldFooter()
    {
        var (organizer, parent, _, campName, applicationId) = await SubmittedAsync();
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");

        var emails = _factory.EmailQueue.EmailsTo(parent.Email).ToList();

        Assert.That(emails.Select(e => e.TemplateCode), Is.SupersetOf(new[] { "application_confirmed", "application_approved" }));
        foreach (var email in emails.Where(e => e.TemplateCode is "application_confirmed" or "application_approved"))
        {
            Assert.Multiple(() =>
            {
                Assert.That(email.Body, Does.Contain($">{OrganizationName}</strong>"), email.TemplateCode);
                Assert.That(email.Body, Does.Contain("Testovací 1, 110 00 Praha"), email.TemplateCode);
                Assert.That(Count(email.Body, "Termín:"), Is.EqualTo(1), $"{email.TemplateCode}: the block of the event once");
                Assert.That(email.Body, Does.Contain("Místo: Sázava"), email.TemplateCode);
                Assert.That(email.Body, Does.Not.Contain("Telefon:"), $"{email.TemplateCode}: the old footer is gone");
                Assert.That(email.Body, Does.Not.Contain("{{"), email.TemplateCode);
                Assert.That(Count(email.Body, $">{OrganizationName}</strong>"), Is.EqualTo(1), $"{email.TemplateCode}: the signature once");
            });
        }
        Assert.That(emails.First(e => e.TemplateCode == "application_confirmed").Body, Does.Contain(campName));
    }

    [Test]
    public async Task TheEmails_CarryTheSavedSignature_NotTheDefault_AndNoBlockWhenSwitchedOff()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        await CampFlow.EnsureAsync(
            await PutAsync(organizer, "<p>Mějte se <strong>krásně</strong>, Pepa</p>", includeEventBlock: false), HttpStatusCode.OK, "signature");
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();

        await parent.SubmitNewApplicationAsync(campId);

        var confirmed = _factory.EmailQueue.EmailsTo(parent.Email).Single(e => e.TemplateCode == "application_confirmed");
        Assert.Multiple(() =>
        {
            Assert.That(confirmed.Body, Does.Contain("<p>Mějte se <strong>krásně</strong>, Pepa</p>"));
            Assert.That(confirmed.Body, Does.Not.Contain("Testovací 1"), "the default is not added to the signature of the organizer");
            Assert.That(confirmed.Body, Does.Not.Contain("Termín:"), "the block of the event is switched off");
        });
    }

    [Test]
    public async Task TheEmails_WithAnEmptySignatureAndNoBlock_EndWithoutOne()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        await CampFlow.EnsureAsync(await PutAsync(organizer, string.Empty, includeEventBlock: false), HttpStatusCode.OK, "signature");
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();

        await parent.SubmitNewApplicationAsync(campId);

        var confirmed = _factory.EmailQueue.EmailsTo(parent.Email).Single(e => e.TemplateCode == "application_confirmed");
        Assert.That(confirmed.Body, Does.Contain("<h1").And.Not.Contain($">{OrganizationName}</strong>"), "the header with the name stays, the signature is gone");
        Assert.That(confirmed.Body, Does.Not.Contain("Testovací 1"));
        Assert.That(confirmed.Body, Does.Not.Contain("Termín:"));
    }

    [Test]
    public async Task ACustomTemplateWithoutThePlaceholder_GetsTheSignatureOnce_NotTwoContactBlocks()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        await CampFlow.EnsureAsync(
            await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/email-templates/application_confirmed",
                new UpsertCampEmailTemplateRequest { Subject = "Přijato: {{campName}}", Body = "Dobrý den,\nvaši přihlášku jsme přijali.", IsHtmlMode = false }),
            HttpStatusCode.OK, "custom template");
        var parent = await _factory.RegisterParentAsync();

        await parent.SubmitNewApplicationAsync(campId);

        var confirmed = _factory.EmailQueue.EmailsTo(parent.Email).Single(e => e.TemplateCode == "application_confirmed");
        Assert.Multiple(() =>
        {
            Assert.That(confirmed.Body, Does.StartWith("Dobrý den,<br>\nvaši přihlášku jsme přijali."));
            Assert.That(Count(confirmed.Body, $">{OrganizationName}</strong>"), Is.EqualTo(1));
            Assert.That(Count(confirmed.Body, "Termín:"), Is.EqualTo(1));
            Assert.That(confirmed.Body, Does.Not.Contain("Telefon:"));
        });
    }

    [Test]
    public async Task ACustomTemplateThatPlacesThePlaceholder_GetsTheSignatureWhereItWas()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        await CampFlow.EnsureAsync(
            await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/email-templates/application_confirmed",
                new UpsertCampEmailTemplateRequest { Subject = "Přijato", Body = "<p>Ahoj</p><div id=\"podpis\">{{signature}}</div><p>PS: děkujeme</p>", IsHtmlMode = true }),
            HttpStatusCode.OK, "custom template");
        var parent = await _factory.RegisterParentAsync();

        await parent.SubmitNewApplicationAsync(campId);

        var body = _factory.EmailQueue.EmailsTo(parent.Email).Single(e => e.TemplateCode == "application_confirmed").Body;
        Assert.Multiple(() =>
        {
            Assert.That(Count(body, $">{OrganizationName}</strong>"), Is.EqualTo(1));
            Assert.That(body.IndexOf("Ahoj", StringComparison.Ordinal), Is.LessThan(body.IndexOf(OrganizationName, StringComparison.Ordinal)));
            Assert.That(body.IndexOf(OrganizationName, StringComparison.Ordinal), Is.LessThan(body.IndexOf("PS: děkujeme", StringComparison.Ordinal)));
        });
    }

    [Test]
    public async Task TheBulkEmail_CarriesTheSignatureOfTheOrganizer()
    {
        var (organizer, parent, campId, _, applicationId) = await SubmittedAsync();

        using var form = new MultipartFormDataContent
        {
            { new StringContent(applicationId.ToString()), "ApplicationIds" },
            { new StringContent("Pokyny k táboru"), "Subject" },
            { new StringContent("Sraz je v 8:00 na nádraží."), "Body" },
        };
        await CampFlow.EnsureAsync(await organizer.Client.PostAsync($"/api/camps/{campId}/participants/bulk-email", form), HttpStatusCode.Accepted, "bulk e-mail");

        var bulk = _factory.EmailQueue.EmailsTo(parent.Email).Single(e => e.TemplateCode == "bulk_email");
        Assert.Multiple(() =>
        {
            Assert.That(bulk.Body, Does.Contain("Sraz je v 8:00 na nádraží."));
            Assert.That(Count(bulk.Body, $">{OrganizationName}</strong>"), Is.EqualTo(1));
            Assert.That(Count(bulk.Body, "Termín:"), Is.EqualTo(1));
            Assert.That(bulk.Body, Does.Not.Contain("Telefon:"));
        });
    }

    // Every seeded template of the organizer's e-mails (the 14 e-mails to a parent and the bulk e-mail) is built on the layout whose footer is the signature.
    [Test]
    public async Task EverySeededEmailOfTheOrganizer_EndsWithTheSignatureAndHasNoOldFooter()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var templates = await _factory.WithDbAsync(db => db.EmailTemplates.AsNoTracking()
            .Where(t => OrganizerTemplateCodes.Contains(t.Code)).Select(t => new { t.Code, t.Subject, t.Body, t.TextBody, t.AvailableVariables }).ToListAsync());
        using var scope = _factory.Services.CreateScope();
        var renderer = scope.ServiceProvider.GetRequiredService<IEmailTemplateRenderer>();

        Assert.That(templates, Has.Count.EqualTo(17), "the 16 e-mails to a parent (two of them about the waitlist, D-128, two about a document, D-139 and D-142) and the bulk e-mail");
        foreach (var template in templates)
        {
            var variables = template.AvailableVariables
                .Where(name => name != "signature")
                .ToDictionary(name => name, name => name == "organizerName" ? OrganizationName : "x");
            // The layout names the event in its <title>, which the bulk e-mail does not list among its variables; its caller passes it.
            variables.TryAdd("campName", "x");
            var (response, error, status) = await renderer.RenderAsync(template.Code, campId, variables);

            Assert.That(status, Is.EqualTo(200), $"{template.Code}: {error}");
            Assert.Multiple(() =>
            {
                Assert.That(template.AvailableVariables, Does.Contain("signature"), template.Code);
                Assert.That(template.Body, Does.Contain("{{signature}}"), template.Code);
                Assert.That(template.Body, Does.Not.Contain("Telefon:"), $"{template.Code}: the old footer");
                Assert.That(template.TextBody, Does.Contain("{{signature}}").And.Not.Contain("Telefon:"), $"{template.Code}: the text body");
                Assert.That(Count(response!.Body, $">{OrganizationName}</strong>"), Is.EqualTo(1), $"{template.Code}: the signature once");
                Assert.That(Count(response.Body, "Termín:"), Is.EqualTo(1), $"{template.Code}: the block of the event once");
                Assert.That(response.Body, Does.Not.Contain("{{signature}}"), template.Code);
            });
        }
    }

    [Test]
    public async Task TheSystemEmails_AreNotSigned()
    {
        // The e-mails of the platform (the verification code, the reset of the password, the notices to the organizer) have a layout of their own: no
        // organizer's signature belongs in them.
        var templates = await _factory.WithDbAsync(db => db.EmailTemplates.AsNoTracking()
            .Where(t => !OrganizerTemplateCodes.Contains(t.Code)).Select(t => new { t.Code, t.Body, t.TextBody, t.AvailableVariables }).ToListAsync());

        Assert.That(templates.Select(t => t.Code), Is.EquivalentTo(new[]
        {
            "password-reset", "team-invitation", "email-verification", "registration-existing-account", "inbox_new_mail_organizer", "mailbox_download_disabled_organizer",
            "mcp_connection_created", "mcp_proposal_created", "ai_auto_apply_enabled", "api_key_created",
        }));
        foreach (var template in templates)
        {
            Assert.That(template.Body + template.TextBody + string.Join(' ', template.AvailableVariables), Does.Not.Contain("signature"), template.Code);
        }
    }

    // === Review of the first stage (D-110) ===

    private static async Task<string> DefaultHtmlAsync(ApiSession organizer) =>
        (await organizer.Client.GetFromJsonAsync<EmailSignatureHtmlResponse>(SignatureUrl(organizer, "/default")))!.Html;

    // The first save of an organizer who has no row of the mail settings inserts one; a false in that insert must not be swallowed by the default of
    // the column (true), which would switch the block of the event back on.
    [Test]
    public async Task Put_TheDefaultWithTheBlockSwitchedOff_OnAnOrganizerWithoutARow_IsStoredSwitchedOff()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var defaultHtml = await DefaultHtmlAsync(organizer);

        await CampFlow.EnsureAsync(await PutAsync(organizer, defaultHtml, includeEventBlock: false), HttpStatusCode.OK, "default, block off");

        var read = await GetAsync(organizer);
        var stored = await _factory.WithDbAsync(db => db.OrganizerMailSettings.AsNoTracking().SingleAsync(s => s.OrganizerId == organizer.OrganizerId!.Value));
        Assert.Multiple(() =>
        {
            Assert.That(read.IsDefault, Is.True);
            Assert.That(read.IncludeEventBlock, Is.False);
            Assert.That(stored.SignatureHtml, Is.Null, "the default is not stored as a text of its own");
            Assert.That(stored.IncludeEventBlock, Is.False, "the column holds what was saved, not its default");
        });
    }

    [Test]
    public async Task Get_AValueThatIsUnsafeInTheDatabase_IsSanitizedOnTheWayOut()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await _factory.WithDbAsync(async db =>
        {
            db.OrganizerMailSettings.Add(new OrganizerMailSettings
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.OrganizerId!.Value,
                SignatureHtml = "<p onclick=\"x()\">Starý podpis</p><script>alert(1)</script>",
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });

        var signature = await GetAsync(organizer);

        Assert.That(signature.Html, Is.EqualTo("<p>Starý podpis</p>"), "what was stored by another way than the API is cleaned again when read");
    }

    [Test]
    public async Task ALogoInTheSignature_IsSaved_AndTheEmailCarriesItsAddress()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var file = new ByteArrayContent(Tabormat.Tests.TestDoubles.TestImages.Png(2, 2));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        await CampFlow.EnsureAsync(
            await organizer.Client.PostAsync($"/api/organizers/{organizer.OrganizerId}/logo", new MultipartFormDataContent { { file, "file", "logo.png" } }),
            HttpStatusCode.OK, "upload logo");
        var logoUrl = (await GetAsync(organizer)).LogoUrl!;
        var image = $"<img src=\"{logoUrl}\" alt=\"Logo\" style=\"max-width:200px;height:auto;\">";

        await CampFlow.EnsureAsync(await PutAsync(organizer, $"<p>{image}</p><p>Pepa</p>"), HttpStatusCode.OK, "signature with the logo");

        var saved = await GetAsync(organizer);
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        await parent.SubmitNewApplicationAsync(campId);
        var confirmed = _factory.EmailQueue.EmailsTo(parent.Email).Single(e => e.TemplateCode == "application_confirmed");
        Assert.Multiple(() =>
        {
            Assert.That(saved.Html, Does.Contain($"<img src=\"{logoUrl}\""), "the sanitizer lets the logo of the organizer through");
            Assert.That(saved.Html, Does.Contain("alt=\"Logo\""));
            Assert.That(Count(confirmed.Body, $"<img src=\"{logoUrl}\""), Is.EqualTo(1), "the e-mail carries the logo once, by its public address");
        });
    }

    [Test]
    public async Task ThePreviewOfACampTemplate_CarriesTheSignatureAndTheBlockOnce_SeededOrCustomWithoutThePlaceholder()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var seeded = (await organizer.Client.GetFromJsonAsync<RenderedEmailResponse>($"/api/camps/{campId}/email-templates/application_confirmed/preview"))!;
        await CampFlow.EnsureAsync(
            await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/email-templates/application_approved",
                new UpsertCampEmailTemplateRequest { Subject = "Schváleno", Body = "Dobrý den,\nschválili jsme přihlášku.", IsHtmlMode = false }),
            HttpStatusCode.OK, "custom template");

        var custom = (await organizer.Client.GetFromJsonAsync<RenderedEmailResponse>($"/api/camps/{campId}/email-templates/application_approved/preview"))!;

        foreach (var (label, preview) in new[] { ("seeded", seeded), ("custom", custom) })
        {
            Assert.Multiple(() =>
            {
                Assert.That(Count(preview.Body, $">{OrganizationName}</strong>"), Is.EqualTo(1), $"{label}: the signature once");
                Assert.That(Count(preview.Body, "Termín:"), Is.EqualTo(1), $"{label}: the block of the event once");
                Assert.That(preview.Body, Does.Not.Contain("{{"), label);
            });
        }
    }
}
